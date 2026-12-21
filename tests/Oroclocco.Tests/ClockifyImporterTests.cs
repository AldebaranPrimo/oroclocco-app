// Prove dell'importatore da Clockify: un finto server risponde come l'API reale e i dati finiscono in un SQLite vero.

using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using Oroclocco.Domain;
using Oroclocco.Import;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

/// <summary>Finto server Clockify: una raccolta per percorso, restituita alla prima pagina e vuota alle successive.</summary>
internal sealed class FakeClockifyServer : HttpMessageHandler
{
    public const string Root = "/api/v1/workspaces/w1";

    public Dictionary<string, List<object>> Collections { get; } = new()
    {
        [$"{Root}/clients"] = [new { id = "c1", name = "ACM", archived = false, currencyCode = "EUR" }],
        [$"{Root}/projects"] = [new { id = "p1", name = "ACM_WEB", clientId = "c1", color = "#ff0000", archived = false, billable = true }],
        [$"{Root}/projects/p1/tasks"] = [new { id = "t1", name = "DEV", projectId = "p1", status = "ACTIVE", billable = true }],
        [$"{Root}/tags"] = [new { id = "g1", name = "CALL", archived = false }],
        [$"{Root}/user/u1/time-entries"] = [Entry("e1", "prima voce")],
    };

    public HttpStatusCode Failure { get; set; } = HttpStatusCode.OK;

    public static object Entry(string id, string description, string? projectId = "p1", string? end = "2026-11-03T09:30:00Z", long rate = 5000) => new
    {
        id,
        description,
        billable = true,
        type = "REGULAR",
        projectId,
        taskId = projectId == "p1" ? "t1" : null,
        tagIds = new[] { "g1" },
        hourlyRate = new { amount = rate, currency = "€" },
        timeInterval = new { start = "2026-11-03T08:00:00Z", end },
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Failure != HttpStatusCode.OK)
        {
            return Task.FromResult(new HttpResponseMessage(Failure) { Content = new StringContent("{\"message\":\"chiave non valida\"}") });
        }

        var uri = request.RequestUri!;
        object body = uri.AbsolutePath switch
        {
            "/api/v1/user" => new { id = "u1", activeWorkspace = "w1" },
            Root => new { id = "w1", name = "Prova" },
            var path => uri.Query.Contains("page=1&", StringComparison.Ordinal) && Collections.TryGetValue(path, out var items) ? items : [],
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        });
    }
}

public sealed class ClockifyImporterTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();
    private readonly FakeClockifyServer server = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private Task<ImportReport> ImportAsync() =>
        new ClockifyImporter(env.Database, new ClockifyClient(new HttpClient(server), "chiave", TestEnvironment.Localizer<DomainTexts>()), env.Clock).ImportAsync(env.Token);

    private async Task<TimeEntryView> OnlyEntryAsync() =>
        Assert.Single((await env.Entries.ListAsync(new TimeEntryFilter(), 10, 0, env.Token)).Entries);

    [Fact]
    public async Task Import_copies_everything_with_references()
    {
        var report = await ImportAsync();
        var entry = await OnlyEntryAsync();
        var project = Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token));

        Assert.Equal(new ImportCounts(1, 1, 0), report.Entries);
        Assert.Equal("Prova", report.WorkspaceName);
        Assert.Equal("e1", entry.ClockifyId);
        Assert.Equal("2026-11-03T09:00:00+01:00", entry.Start);
        Assert.Equal(5400, entry.DurationSeconds);
        Assert.Equal("ACM_WEB", entry.ProjectName);
        Assert.Equal("ACM", entry.ClientName);
        Assert.Equal("DEV", entry.TaskName);
        Assert.Equal("CALL", Assert.Single(entry.Tags).Name);
        Assert.True(entry.Billable);
        Assert.Equal(5000, project.HourlyRateCents);

        // Il colore di Clockify non si copia: il progetto parte dalla sfumatura del cliente, che parte dal colore automatico.
        Assert.Equal("", project.Color);
        Assert.Equal("", Assert.Single(await env.Catalog.ListClientsAsync(true, env.Token)).Color);
    }

    [Fact]
    public async Task Original_json_is_preserved()
    {
        await ImportAsync();
        await using var connection = await env.Database.OpenAsync(env.Token);

        var json = await connection.ExecuteScalarAsync<string>("SELECT json FROM clockify_raw WHERE entity = 'time_entry' AND clockify_id = 'e1'");

        Assert.Contains("\"amount\":5000", json);
        Assert.Equal(1, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM clockify_raw WHERE entity = 'workspace'"));
    }

    [Fact]
    public async Task Repeating_the_import_updates_without_duplicates()
    {
        await ImportAsync();
        server.Collections[$"{FakeClockifyServer.Root}/user/u1/time-entries"] = [FakeClockifyServer.Entry("e1", "corretta su Clockify")];

        var report = await ImportAsync();

        Assert.Equal(new ImportCounts(1, 0, 1), report.Entries);
        Assert.Equal(new ImportCounts(1, 0, 1), report.Projects);
        Assert.Equal("corretta su Clockify", (await OnlyEntryAsync()).Description);
    }

    [Fact]
    public async Task Invoiced_entries_are_left_alone()
    {
        await ImportAsync();
        var project = Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token));
        await env.InvoiceNovemberAsync(project.Id, reference: "12/2026");
        server.Collections[$"{FakeClockifyServer.Root}/user/u1/time-entries"] = [FakeClockifyServer.Entry("e1", "tentativo di modifica")];

        var report = await ImportAsync();
        var entry = await OnlyEntryAsync();

        Assert.Equal(1, report.SkippedInvoiced);
        Assert.Equal("prima voce", entry.Description);
        Assert.Equal("12/2026", entry.InvoiceReference);
        Assert.Equal("CALL", Assert.Single(entry.Tags).Name);
    }

    [Fact]
    public async Task Local_project_data_survives_a_new_import()
    {
        await ImportAsync();
        var project = Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token));
        await env.Catalog.UpdateProjectAsync(
            project.Id,
            new ProjectPatch(
                HourlyRateCents: 7000, ContactPerson: "Anna", FullName: "Negozio Aurora", BillingType: "FIXED", FixedAmountCents: 100000, FixedQuantity: 2,
                FixedDescription: "avvio", Color: "#123456", Phase: "DEVELOPMENT"),
            env.Token);
        var status = await env.Overview.RecordStatusAsync("slice 1 pronta", "prova manuale", null, project.Id, env.Token);

        await ImportAsync();
        var after = Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token));

        Assert.Equal(("DEVELOPMENT", "slice 1 pronta", "prova manuale", status.StatusUpdatedAt), (after.Phase, after.StatusText, after.NextStep, after.StatusUpdatedAt));
        Assert.Equal("#123456", after.Color);
        Assert.Equal("Anna", after.ContactPerson);
        Assert.Equal("Negozio Aurora", after.FullName);
        Assert.Equal(7000, after.HourlyRateCents);
        Assert.Equal(("FIXED", 100000L, 2d, "avvio"), (after.BillingType, after.FixedAmountCents, after.FixedQuantity, after.FixedDescription));
    }

    [Fact]
    public async Task New_import_keeps_projects_inheriting_the_client_rate()
    {
        await ImportAsync();
        var client = Assert.Single(await env.Catalog.ListClientsAsync(true, env.Token));
        var imported = Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token));
        Assert.Equal((null, 5000L), (client.HourlyRateCents, imported.HourlyRateCents));

        // Come dopo il passaggio alla versione 4: la tariffa sta sul cliente e il progetto la eredita.
        await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(HourlyRateCents: 5000), env.Token);
        await env.Catalog.UpdateProjectAsync(imported.Id, new ProjectPatch(RemoveHourlyRate: true), env.Token);

        // Due progetti nuovi dello stesso cliente: uno con la tariffa del cliente, l'altro con una diversa.
        server.Collections[$"{FakeClockifyServer.Root}/projects"] =
        [
            new { id = "p1", name = "ACM_WEB", clientId = "c1", color = "#ff0000", archived = false, billable = true },
            new { id = "p2", name = "ACM_SHOP", clientId = "c1", color = "#00ff00", archived = false, billable = true },
            new { id = "p3", name = "ACM_APP", clientId = "c1", color = "#0000ff", archived = false, billable = true },
        ];
        server.Collections[$"{FakeClockifyServer.Root}/user/u1/time-entries"] =
        [
            FakeClockifyServer.Entry("e1", "prima voce"),
            FakeClockifyServer.Entry("e2", "stessa tariffa", projectId: "p2"),
            FakeClockifyServer.Entry("e3", "tariffa diversa", projectId: "p3", rate: 6000),
        ];

        await ImportAsync();

        var projects = (await env.Catalog.ListProjectsAsync(null, true, env.Token)).ToDictionary(project => project.Name);
        Assert.Equal((null, 5000L), (projects["ACM_WEB"].HourlyRateCents, projects["ACM_WEB"].EffectiveHourlyRateCents));
        Assert.Equal((null, 5000L), (projects["ACM_SHOP"].HourlyRateCents, projects["ACM_SHOP"].EffectiveHourlyRateCents));
        Assert.Equal((6000L, 6000L), (projects["ACM_APP"].HourlyRateCents, projects["ACM_APP"].EffectiveHourlyRateCents));
        Assert.Equal(5000, Assert.Single(await env.Catalog.ListClientsAsync(true, env.Token)).HourlyRateCents);
    }

    [Fact]
    public async Task Local_client_data_survives_a_new_import()
    {
        await ImportAsync();
        var client = Assert.Single(await env.Catalog.ListClientsAsync(true, env.Token));
        await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(FullName: "Acme Servizi S.r.l.", Personal: true, Color: "#2F7FD8"), env.Token);
        server.Collections[$"{FakeClockifyServer.Root}/clients"] = [new { id = "c1", name = "ACM-NUOVO", archived = false, currencyCode = "EUR" }];

        await ImportAsync();
        var after = Assert.Single(await env.Catalog.ListClientsAsync(true, env.Token));

        Assert.Equal("ACM-NUOVO", after.Name);
        Assert.Equal("Acme Servizi S.r.l.", after.FullName);
        Assert.True(after.Personal);
        Assert.Equal("#2F7FD8", after.Color);
    }

    [Fact]
    public async Task Entry_with_unknown_project_is_kept_and_reported()
    {
        server.Collections[$"{FakeClockifyServer.Root}/user/u1/time-entries"] = [FakeClockifyServer.Entry("e1", "orfana", projectId: "sparito")];

        var report = await ImportAsync();

        Assert.Equal(1, report.MissingProjects);
        Assert.Null((await OnlyEntryAsync()).ProjectId);
    }

    [Fact]
    public async Task Running_timer_is_imported_as_entry_without_end()
    {
        server.Collections[$"{FakeClockifyServer.Root}/user/u1/time-entries"] = [FakeClockifyServer.Entry("e1", "in corso", end: null)];

        await ImportAsync();

        Assert.True((await OnlyEntryAsync()).Running);
    }

    [Fact]
    public async Task Entries_gone_from_clockify_are_counted_not_deleted()
    {
        await ImportAsync();
        server.Collections[$"{FakeClockifyServer.Root}/user/u1/time-entries"] = [];

        var report = await ImportAsync();

        Assert.Equal(1, report.EntriesGoneFromClockify);
        Assert.Equal("prima voce", (await OnlyEntryAsync()).Description);
    }

    [Fact]
    public async Task Http_error_stops_the_import_and_shows_the_body()
    {
        server.Failure = HttpStatusCode.Unauthorized;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(ImportAsync);

        Assert.Contains("401", error.Message);
        Assert.Contains("chiave non valida", error.Message);
    }
}
