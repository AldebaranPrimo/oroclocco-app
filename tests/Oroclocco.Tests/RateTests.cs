// Prove delle tariffe: tariffa del cliente ereditata dai progetti, tariffa propria che la sostituisce, progetto a forfait
// (controlli, dicitura in italiano e in inglese, anteprima, file Excel e fatture emesse) e passaggio dei dati esistenti alla
// versione 4 dello schema.

using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.Sqlite;
using Oroclocco.Data;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

public sealed class RateTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private Task<ExportPreview> PreviewAsync(ExportRequest request) => env.Exports.PreviewAsync(request, env.Token);

    private async Task AddEntryAsync(long projectId, string description, int startHour, int hours = 1) =>
        await env.Entries.AddAsync(
            new TimeEntryDraft(description, projectId), $"2026-11-03T{startHour:00}:00", $"2026-11-03T{startHour + hours:00}:00", env.Token);

    [Fact]
    public async Task Project_inherits_the_client_rate_until_it_has_its_own()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ALFA", HourlyRateCents: 5000), env.Token);
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_WEB", client.Id), env.Token);

        Assert.Equal(5000, client.HourlyRateCents);
        Assert.Equal((null, 5000L, 5000L), (project.HourlyRateCents, project.EffectiveHourlyRateCents, project.ClientHourlyRateCents));

        var detached = await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(HourlyRateCents: 7000), env.Token);
        Assert.Equal((7000L, 7000L, 5000L), (detached.HourlyRateCents, detached.EffectiveHourlyRateCents, detached.ClientHourlyRateCents));

        // Togliendo la tariffa propria il progetto torna a seguire il cliente, anche quando la tariffa del cliente cambia.
        await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(RemoveHourlyRate: true), env.Token);
        await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(HourlyRateCents: 6000), env.Token);
        var inheriting = Assert.Single(await env.Catalog.ListProjectsAsync(null, false, env.Token));
        Assert.Equal((null, 6000L), (inheriting.HourlyRateCents, inheriting.EffectiveHourlyRateCents));

        var renamed = await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(Name: "ALFAS"), env.Token);
        Assert.Equal(6000, renamed.HourlyRateCents);
        var cleared = await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(HourlyRateCents: 8000, RemoveHourlyRate: true), env.Token);
        Assert.Null(cleared.HourlyRateCents);
        Assert.Null(Assert.Single(await env.Catalog.ListProjectsAsync(null, false, env.Token)).EffectiveHourlyRateCents);
    }

    [Fact]
    public async Task Export_amounts_use_the_inherited_rate_or_the_own_one()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ALFA", HourlyRateCents: 5000), env.Token);
        var inheriting = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_A", client.Id), env.Token);
        var own = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_B", client.Id, HourlyRateCents: 7000), env.Token);
        await AddEntryAsync(inheriting.Id, "analisi", 9);
        await AddEntryAsync(own.Id, "analisi", 11);

        var preview = await PreviewAsync(new ExportRequest(client.Id));
        var projects = Assert.Single(preview.Clients).Projects;
        Assert.Equal([50m, 70m], projects.Select(project => project.Amount));
        Assert.Equal([5000L, 7000L], projects.Select(project => project.HourlyRateCents));
        Assert.Equal([true, false], projects.Select(project => project.RateInherited));
        Assert.All(projects, project => Assert.False(project.MissingRate));
        Assert.All(projects, project => Assert.Equal(("HOURLY", "", (decimal?)null), (project.BillingType, project.FixedLabel, project.FixedAmount)));
        Assert.DoesNotContain(preview.Warnings, warning => warning.Contains("tariffa"));

        await env.Catalog.UpdateProjectAsync(own.Id, new ProjectPatch(RemoveHourlyRate: true), env.Token);
        var file = await env.Exports.ExportAsync(new ExportRequest(client.Id), env.Token);
        Assert.Equal([50m, 50m], file.Projects.Select(project => project.Amount));
        Assert.Equal(100m, file.Amount);
    }

    [Fact]
    public async Task Fixed_project_needs_a_positive_amount_and_valid_values()
    {
        async Task<string> RefusedAsync(Func<Task> action) => (await Assert.ThrowsAsync<DomainRuleException>(action)).Message;

        Assert.Contains("importo del forfait", await RefusedAsync(() => env.Catalog.AddProjectAsync(new ProjectDraft("F", BillingType: "FIXED"), env.Token)));
        Assert.Contains("maggiore di zero", await RefusedAsync(() => env.Catalog.AddProjectAsync(new ProjectDraft("F", BillingType: "FIXED", FixedAmountCents: 0), env.Token)));
        Assert.Contains("quantità", await RefusedAsync(() => env.Catalog.AddProjectAsync(new ProjectDraft("F", BillingType: "FIXED", FixedAmountCents: 100, FixedQuantity: 0), env.Token)));
        Assert.Contains("Modo di fatturare", await RefusedAsync(() => env.Catalog.AddProjectAsync(new ProjectDraft("F", BillingType: "MENSILE"), env.Token)));
        Assert.Contains("Unità", await RefusedAsync(() => env.Catalog.AddProjectAsync(new ProjectDraft("F", FixedUnit: "WEEKS"), env.Token)));
        Assert.Empty(await env.Catalog.ListProjectsAsync(null, true, env.Token));

        var hourly = await env.AddProjectAsync("ALFA_SITO");
        Assert.Equal(("HOURLY", "DAYS", "", (long?)null, (double?)null), (hourly.BillingType, hourly.FixedUnit, hourly.FixedDescription, hourly.FixedAmountCents, hourly.FixedQuantity));
        Assert.Contains("importo del forfait", await RefusedAsync(() => env.Catalog.UpdateProjectAsync(hourly.Id, new ProjectPatch(BillingType: "FIXED"), env.Token)));

        var fixedFee = await env.Catalog.UpdateProjectAsync(
            hourly.Id, new ProjectPatch(BillingType: "FIXED", FixedAmountCents: 200000, FixedQuantity: 2.5, FixedUnit: "HOURS", FixedDescription: "sito"), env.Token);
        Assert.Equal(("FIXED", 200000L, 2.5, "HOURS", "sito"), (fixedFee.BillingType, fixedFee.FixedAmountCents, fixedFee.FixedQuantity, fixedFee.FixedUnit, fixedFee.FixedDescription));

        // Un campo assente resta com'è; la quantità si toglie solo con l'indicatore apposito.
        var renamed = await env.Catalog.UpdateProjectAsync(hourly.Id, new ProjectPatch(Name: "ALFA_VETRINA"), env.Token);
        Assert.Equal(("FIXED", 200000L, 2.5), (renamed.BillingType, renamed.FixedAmountCents, renamed.FixedQuantity));
        var withoutQuantity = await env.Catalog.UpdateProjectAsync(hourly.Id, new ProjectPatch(RemoveFixedQuantity: true), env.Token);
        Assert.Null(withoutQuantity.FixedQuantity);
        Assert.Equal("HOURLY", (await env.Catalog.UpdateProjectAsync(hourly.Id, new ProjectPatch(BillingType: "HOURLY"), env.Token)).BillingType);
    }

    [Theory]
    [InlineData(200000L, 5d, "DAYS", "", "forfait: 5 giornate, 2.000,00 €")]
    [InlineData(90000L, 12d, "HOURS", null, "forfait: 12 ore, 900,00 €")]
    [InlineData(200000L, null, "DAYS", "", "forfait: 2.000,00 €")]
    [InlineData(50000L, 1d, "DAYS", null, "forfait: 1 giornata, 500,00 €")]
    [InlineData(50000L, 1d, "HOURS", null, "forfait: 1 ora, 500,00 €")]
    [InlineData(150000L, 1.5d, "DAYS", " analisi ", "forfait: 1,5 giornate, 1.500,00 € — analisi")]
    [InlineData(123456789L, 2d, "DAYS", "", "forfait: 2 giornate, 1.234.567,89 €")]
    public void Fixed_fee_label_is_written_in_italian(long amountCents, double? quantity, string unit, string? description, string expected)
    {
        Assert.Equal(expected, FixedFee.Label(TestEnvironment.Localizer<ExportTexts>(), amountCents, quantity, unit, description));
    }

    // In inglese cambiano parole, posto dell'euro e separatori dei numeri; singolare solo per la quantità 1.
    [Theory]
    [InlineData(200000L, 5d, "DAYS", "", "fixed fee: 5 days, €2,000.00")]
    [InlineData(200000L, null, "DAYS", "", "fixed fee: €2,000.00")]
    [InlineData(50000L, 1d, "DAYS", null, "fixed fee: 1 day, €500.00")]
    [InlineData(50000L, 1d, "HOURS", null, "fixed fee: 1 hour, €500.00")]
    [InlineData(150000L, 1.5d, "HOURS", " analysis ", "fixed fee: 1.5 hours, €1,500.00 — analysis")]
    [InlineData(123456789L, 2d, "DAYS", "", "fixed fee: 2 days, €1,234,567.89")]
    public void Fixed_fee_label_is_written_in_english(long amountCents, double? quantity, string unit, string? description, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            Assert.Equal(expected, FixedFee.Label(TestEnvironment.Localizer<ExportTexts>(), amountCents, quantity, unit, description));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task Fixed_project_is_shown_but_left_out_of_every_total()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ALFA"), env.Token);
        var hourly = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_WEB", client.Id, HourlyRateCents: 5000, ContactPerson: "Anna"), env.Token);
        var fixedFee = await env.Catalog.AddProjectAsync(
            new ProjectDraft("ALFA_SITO", client.Id, ContactPerson: "Carlo", BillingType: "FIXED", FixedAmountCents: 200000, FixedQuantity: 5, FixedDescription: "sito vetrina"),
            env.Token);
        await AddEntryAsync(fixedFee.Id, "grafica", 9);
        await AddEntryAsync(fixedFee.Id, "sviluppo", 10);
        await AddEntryAsync(hourly.Id, "analisi", 14);
        const string Label = "forfait: 5 giornate, 2.000,00 € — sito vetrina";

        var preview = await PreviewAsync(new ExportRequest(client.Id));
        var group = Assert.Single(preview.Clients);
        var site = group.Projects[0];
        Assert.Equal(fixedFee.Id, site.ProjectId);
        Assert.Equal(("FIXED", Label, (decimal?)2000m, (long?)null, false), (site.BillingType, site.FixedLabel, site.FixedAmount, site.HourlyRateCents, site.RateInherited));
        Assert.Equal(0m, site.Amount);
        Assert.False(site.MissingRate);
        Assert.Equal(7200, site.Seconds);
        Assert.All(site.Lines, line => Assert.Equal(0m, line.Amount));
        Assert.Equal((50m, 50m), (group.Amount, preview.Amount));
        Assert.DoesNotContain(preview.Warnings, warning => warning.Contains("tariffa"));

        var file = await env.Exports.ExportAsync(new ExportRequest(client.Id), env.Token);
        Assert.Equal(50m, file.Amount);
        Assert.Equal([Label, ""], file.Projects.Select(project => project.FixedLabel));

        // Righe: 4 il forfait, 5 e 6 le sue descrizioni, 7 il progetto a ore, 8 la sua descrizione, 9 il totale.
        using (var workbook = new XLWorkbook(file.FilePath!))
        {
            var sheet = workbook.Worksheet(1);
            Assert.Equal("ALFA_SITO - ALFA", sheet.Cell(4, 1).GetString());
            Assert.Equal(Label, sheet.Cell(4, 2).GetString());
            Assert.Equal(2m, sheet.Cell(4, 5).GetValue<decimal>());
            Assert.All(new[] { 4, 5, 6 }, row => Assert.True(sheet.Cell(row, 6).Value.IsBlank));
            // Dalla più recente: «sviluppo» delle 10 prima di «grafica» delle 9.
            Assert.Equal(["sviluppo", "grafica"], new[] { 5, 6 }.Select(row => sheet.Cell(row, 2).GetString()));
            Assert.Equal(1m, sheet.Cell(5, 5).GetValue<decimal>());
            Assert.Equal("", sheet.Cell(7, 2).GetString());
            Assert.Equal(50m, sheet.Cell(7, 6).GetValue<decimal>());
            Assert.Equal(50m, sheet.Cell(8, 6).GetValue<decimal>());
            Assert.StartsWith("Totale", sheet.Cell(9, 1).GetString());
            Assert.Equal(3m, sheet.Cell(9, 5).GetValue<decimal>());
            Assert.Equal(50m, sheet.Cell(9, 6).GetValue<decimal>());
        }

        await env.Exports.ExportAsync(new ExportRequest(client.Id, ForInvoice: true, Confirm: true), env.Token);
        var invoice = Assert.Single(await env.Exports.ListInvoicesAsync(env.Token));
        Assert.Equal((3m, 50m), (invoice.Hours, invoice.Amount));
    }

    [Fact]
    public async Task Fixed_project_without_any_rate_is_not_reported_as_missing_a_rate()
    {
        var fixedFee = await env.Catalog.AddProjectAsync(new ProjectDraft("FORFAIT", BillingType: "FIXED", FixedAmountCents: 90000, FixedQuantity: 12, FixedUnit: "HOURS"), env.Token);
        await AddEntryAsync(fixedFee.Id, "lavoro", 9);

        var preview = await PreviewAsync(new ExportRequest());

        var project = Assert.Single(Assert.Single(preview.Clients).Projects);
        Assert.False(project.MissingRate);
        Assert.Equal("forfait: 12 ore, 900,00 €", project.FixedLabel);
        Assert.DoesNotContain(preview.Warnings, warning => warning.Contains("tariffa"));
    }

    [Fact]
    public async Task New_fields_are_serialized_for_the_page_and_the_mcp()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ALFA", HourlyRateCents: 5000), env.Token);
        var project = await env.Catalog.AddProjectAsync(
            new ProjectDraft("ALFA_SITO", client.Id, BillingType: "FIXED", FixedAmountCents: 200000, FixedQuantity: 5, FixedDescription: "sito"), env.Token);

        var clientJson = JsonSerializer.Serialize(client, JsonSerializerOptions.Web);
        var projectJson = JsonSerializer.Serialize(project, JsonSerializerOptions.Web);

        Assert.Contains("\"hourlyRateCents\":5000", clientJson);
        Assert.Contains("\"hourlyRateCents\":null", projectJson);
        Assert.Contains("\"effectiveHourlyRateCents\":5000", projectJson);
        Assert.Contains("\"clientHourlyRateCents\":5000", projectJson);
        Assert.Contains("\"billingType\":\"FIXED\"", projectJson);
        Assert.Contains("\"fixedAmountCents\":200000", projectJson);
        Assert.Contains("\"fixedQuantity\":5", projectJson);
        Assert.Contains("\"fixedUnit\":\"DAYS\"", projectJson);
        Assert.Contains("\"fixedDescription\":\"sito\"", projectJson);
    }

    [Fact]
    public async Task Version_4_moves_a_shared_project_rate_to_the_client_only_when_unambiguous()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oroclocco-v3-{Guid.NewGuid():N}.db");
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={path};Foreign Keys=True"))
            {
                await connection.OpenAsync(env.Token);
                await connection.ExecuteAsync(Schema.CreateVersion1 + Schema.MigrateToVersion2 + Schema.MigrateToVersion3 + "PRAGMA user_version = 3;");
                await connection.ExecuteAsync(
                    """
                    INSERT INTO clients (id, name) VALUES (1, 'UGUALI'), (2, 'DIVERSI'), (3, 'SENZA');
                    INSERT INTO projects (name, client_id, hourly_rate_cents) VALUES
                        ('U1', 1, 5000), ('U2', 1, 5000), ('U3', 1, NULL),
                        ('D1', 2, 5000), ('D2', 2, 6000),
                        ('S1', 3, NULL),
                        ('ORFANO', NULL, 5000);
                    """);
            }

            await new Database(path).InitializeAsync(env.Token);

            await using var upgraded = new SqliteConnection($"Data Source={path}");
            await upgraded.OpenAsync(env.Token);
            Assert.Equal(Schema.Version, await upgraded.ExecuteScalarAsync<int>("PRAGMA user_version"));
            var clients = (await upgraded.QueryAsync<(string, long?)>("SELECT name, hourly_rate_cents FROM clients ORDER BY id")).ToList();
            Assert.Equal([("UGUALI", 5000L), ("DIVERSI", null), ("SENZA", null)], clients);
            var projects = (await upgraded.QueryAsync<(string, long?)>("SELECT name, hourly_rate_cents FROM projects ORDER BY id")).ToList();
            Assert.Equal(
                [("U1", null), ("U2", null), ("U3", null), ("D1", 5000L), ("D2", 6000L), ("S1", null), ("ORFANO", 5000L)],
                projects);
            Assert.Equal(
                ("HOURLY", "DAYS", ""),
                await upgraded.QuerySingleAsync<(string, string, string)>("SELECT billing_type, fixed_unit, fixed_description FROM projects WHERE name = 'U1'"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}
