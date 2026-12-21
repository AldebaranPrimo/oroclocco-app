// Prove delle anagrafiche, dei rapporti e del controllo di accesso, compresi il cambio di cliente di un progetto con voci
// fatturate (rifiutato, con il suo codice 409 nell'API, nella lingua scelta e con la forma singolare o plurale) e
// la derivazione di un progetto nuovo sotto un altro cliente. Clienti, progetti e cartelle hanno nomi inventati.

using System.Globalization;
using System.Text.Json;
using Dapper;
using Oroclocco.Api;
using Oroclocco.Domain;
using Oroclocco.Security;

namespace Oroclocco.Tests;

public sealed class CatalogAndReportTests : IAsyncLifetime
{
    private static readonly DateOnly November1 = new(2026, 11, 1);
    private static readonly DateOnly November30 = new(2026, 11, 30);

    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    [Fact]
    public async Task Client_with_projects_is_archived_not_deleted()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", client.Id), env.Token);

        await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.DeleteClientAsync(client.Id, env.Token));

        var archived = await env.Catalog.ArchiveClientAsync(client.Id, true, env.Token);
        Assert.True(archived.Archived);
        Assert.Empty(await env.Catalog.ListClientsAsync(false, env.Token));
        Assert.Single(await env.Catalog.ListClientsAsync(true, env.Token));
    }

    [Fact]
    public async Task Unused_elements_can_be_deleted()
    {
        var project = await env.AddProjectAsync();
        var task = await env.Catalog.AddTaskAsync("DEV", project.Id, null, env.Token);
        var tag = await env.Catalog.AddTagAsync("CALL", env.Token);

        await env.Catalog.DeleteTaskAsync(task.Id, env.Token);
        await env.Catalog.DeleteTagAsync(tag.Id, env.Token);
        await env.Catalog.DeleteProjectAsync(project.Id, env.Token);

        Assert.Empty(await env.Catalog.ListProjectsAsync(null, true, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.DeleteProjectAsync(project.Id, env.Token));
    }

    [Fact]
    public async Task Project_update_keeps_absent_fields_and_can_remove_client()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("MIO"), env.Token);
        var project = await env.Catalog.AddProjectAsync(
            new ProjectDraft("MIO_HOME", client.Id, "#ff0000", HourlyRateCents: 5000, ContactPerson: "Anna", FullName: "Casa di prova"), env.Token);

        var renamed = await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Name: "MIO_CASA"), env.Token);
        Assert.Equal("MIO_CASA", renamed.Name);
        Assert.Equal("MIO", renamed.ClientName);
        Assert.Equal(5000, renamed.HourlyRateCents);
        Assert.Equal("Anna", renamed.ContactPerson);
        Assert.Equal("Casa di prova", renamed.FullName);

        var detached = await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(RemoveClient: true, RemoveHourlyRate: true), env.Token);
        Assert.Null(detached.ClientId);
        Assert.Null(detached.HourlyRateCents);
    }

    [Fact]
    public async Task Client_full_name_is_saved_and_kept_when_absent_from_an_update()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ACM", FullName: "Acme Servizi S.r.l."), env.Token);
        Assert.Equal("Acme Servizi S.r.l.", client.FullName);

        var renamed = await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(Name: "ACMS"), env.Token);
        Assert.Equal("ACMS", renamed.Name);
        Assert.Equal("Acme Servizi S.r.l.", renamed.FullName);

        var corrected = await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(FullName: "Acme Servizi S.p.A."), env.Token);
        Assert.Equal("Acme Servizi S.p.A.", Assert.Single(await env.Catalog.ListClientsAsync(false, env.Token)).FullName);
        Assert.Equal("ACMS", corrected.Name);

        var plain = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        Assert.Equal("", plain.FullName);
    }

    [Fact]
    public async Task Personal_client_flag_is_saved_kept_when_absent_and_shown_on_its_projects()
    {
        var personal = await env.Catalog.AddClientAsync(new ClientDraft("MIO", Personal: true), env.Token);
        var work = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        Assert.True(personal.Personal);
        Assert.False(work.Personal);

        var home = await env.Catalog.AddProjectAsync(new ProjectDraft("MIO_HOME", personal.Id), env.Token);
        var site = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", work.Id), env.Token);
        var loose = await env.AddProjectAsync("SENZA_CLIENTE");
        Assert.Equal((true, false, false), (home.ClientPersonal, site.ClientPersonal, loose.ClientPersonal));

        // Un campo assente resta com'è; il segno si toglie solo indicandolo.
        var renamed = await env.Catalog.UpdateClientAsync(personal.Id, new ClientPatch(Name: "MIO_NUOVO"), env.Token);
        Assert.True(renamed.Personal);
        var cleared = await env.Catalog.UpdateClientAsync(personal.Id, new ClientPatch(Personal: false), env.Token);
        Assert.False(cleared.Personal);
        var flagged = await env.Catalog.UpdateClientAsync(work.Id, new ClientPatch(Personal: true), env.Token);
        Assert.True(flagged.Personal);

        var projects = (await env.Catalog.ListProjectsAsync(null, false, env.Token)).ToDictionary(project => project.Name);
        Assert.Equal((false, true, false), (projects["MIO_HOME"].ClientPersonal, projects["ACM_WEB"].ClientPersonal, projects["SENZA_CLIENTE"].ClientPersonal));
        Assert.Contains("\"personal\":true", JsonSerializer.Serialize(flagged, JsonSerializerOptions.Web));
        Assert.Contains("\"clientPersonal\":true", JsonSerializer.Serialize(projects["ACM_WEB"], JsonSerializerOptions.Web));
    }

    [Fact]
    public async Task Summary_groups_by_project_and_ignores_running_timers()
    {
        var first = await env.AddProjectAsync("A");
        var second = await env.AddProjectAsync("B");
        await env.AddHourAsync(first.Id, startHour: 9);
        await env.AddHourAsync(first.Id, startHour: 11);
        await env.AddHourAsync(second.Id, startHour: 14);
        await env.Entries.StartTimerAsync(new TimeEntryDraft(ProjectId: second.Id), env.Token);

        var report = await env.Reports.SummaryAsync(November1, November30, "project", null, null, env.Token);

        Assert.Equal(3, report.Entries);
        Assert.Equal(3m, report.TotalHours);
        Assert.Equal(["A", "B"], report.Lines.Select(line => line.Group));
        Assert.Equal(2m, report.Lines[0].Hours);
    }

    [Fact]
    public async Task Summary_by_tag_counts_shared_entries_once_in_the_total()
    {
        var one = await env.Catalog.AddTagAsync("DEV", env.Token);
        var two = await env.Catalog.AddTagAsync("CALL", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft(TagIds: [one.Id, two.Id]), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        await env.AddHourAsync(null, startHour: 11);

        var report = await env.Reports.SummaryAsync(November1, November30, "tag", null, null, env.Token);

        Assert.Equal(7200, report.TotalSeconds);
        Assert.Equal(3, report.Lines.Count);
        Assert.Contains(report.Lines, line => line.Group == "(nessuno)");
    }

    [Fact]
    public async Task Summary_by_date_uses_the_local_day()
    {
        await env.Entries.AddAsync(new TimeEntryDraft(), "2026-10-31T23:30:00Z", "2026-11-01T00:30:00Z", env.Token);

        var report = await env.Reports.SummaryAsync(November1, November30, "date", null, null, env.Token);

        Assert.Equal("2026-11-01", Assert.Single(report.Lines).Group);
    }

    [Fact]
    public async Task Summary_separates_hourly_billable_hours_from_fixed_fee_and_unbillable_ones()
    {
        var hourly = await env.Catalog.AddProjectAsync(new ProjectDraft("ORE", HourlyRateCents: 5000), env.Token);
        var fixedFee = await env.Catalog.AddProjectAsync(new ProjectDraft("PACCHETTO", BillingType: "FIXED", FixedAmountCents: 100000), env.Token);
        var a = await env.Entries.AddAsync(new TimeEntryDraft("a ore", hourly.Id, Billable: true), "2026-11-03T09:00", "2026-11-03T11:30", env.Token);
        var f = await env.Entries.AddAsync(new TimeEntryDraft("forfait", fixedFee.Id, Billable: true), "2026-11-03T12:00", "2026-11-03T13:00", env.Token);
        var n = await env.Entries.AddAsync(new TimeEntryDraft("interna", hourly.Id, Billable: false), "2026-11-03T14:00", "2026-11-03T14:30", env.Token);
        Assert.Equal((true, false, false), (a.HourlyBillable, f.HourlyBillable, n.HourlyBillable));

        var report = await env.Reports.SummaryAsync(November1, November30, "date", null, null, env.Token);

        Assert.Equal((14400L, 9000L), (report.TotalSeconds, report.TotalHourlyBillableSeconds));
        var line = Assert.Single(report.Lines);
        Assert.Equal((14400L, 9000L, 2.5m), (line.Seconds, line.HourlyBillableSeconds, line.HourlyBillableHours));
    }

    [Fact]
    public async Task Summary_refuses_unknown_grouping()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Reports.SummaryAsync(November1, November30, "colore", null, null, env.Token));
    }

    [Fact]
    public async Task Detail_lists_every_ended_entry_with_the_total()
    {
        await env.AddHourAsync(null, startHour: 9);
        await env.AddHourAsync(null, startHour: 11);

        var report = await env.Reports.DetailAsync(November1, November30, null, null, env.Token);

        Assert.Equal(2, report.Lines.Count);
        Assert.Equal(2m, report.TotalHours);
    }

    [Fact]
    public async Task A_project_without_invoiced_entries_changes_client_freely()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        var mine = await env.Catalog.AddClientAsync(new ClientDraft("MIO", Personal: true), env.Token);
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_IDEA", acme.Id), env.Token);
        await env.AddHourAsync(project.Id);

        var moved = await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(ClientId: mine.Id, Note: "spostato"), env.Token);
        Assert.Equal(("MIO", true, "spostato"), (moved.ClientName, moved.ClientPersonal, moved.Note));

        var orphan = await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(RemoveClient: true), env.Token);
        Assert.Null(orphan.ClientId);
    }

    [Fact]
    public async Task A_project_with_invoiced_entries_cannot_change_client_and_nothing_is_written()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        var brava = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", acme.Id, Note: "prima"), env.Token);
        await env.AddHourAsync(project.Id, 9);
        await env.AddHourAsync(project.Id, 11);
        await env.InvoiceNovemberAsync(project.Id);
        await env.AddHourAsync(project.Id, 14);

        var toOther = await Assert.ThrowsAsync<ClientChangeRefusedException>(() => env.Catalog.UpdateProjectAsync(
            project.Id, new ProjectPatch(Name: "ACM_ALTRO", ClientId: brava.Id, Note: "dopo", Phase: "CLOSED"), env.Token));
        Assert.Equal("Il progetto ha 2 voci fatturate: non può cambiare cliente. Deriva un progetto nuovo sotto il cliente scelto.", toOther.Message);
        var toNone = await Assert.ThrowsAsync<ClientChangeRefusedException>(() => env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(RemoveClient: true), env.Token));
        Assert.Contains("2 voci fatturate", toNone.Message, StringComparison.Ordinal);

        // L'API risponde 409 solo a questo rifiuto, che la pagina «Progetti» riconosce per offrire la derivazione; le altre
        // regole restano 400, come il cliente inesistente.
        Assert.Equal(409, ApiErrors.StatusCodeOf(toOther));
        var missingClient = await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(ClientId: 9999), env.Token));
        Assert.Equal(400, ApiErrors.StatusCodeOf(missingClient));

        var stored = Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token));
        Assert.Equal(("ACM_WEB", acme.Id, "prima", (string?)null), (stored.Name, stored.ClientId, stored.Note, stored.Phase));

        // Lo stesso cliente non è un cambio, e gli altri campi si modificano come sempre.
        var same = await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(ClientId: acme.Id, Note: "dopo", Phase: "DEVELOPMENT"), env.Token);
        Assert.Equal(("dopo", "DEVELOPMENT", acme.Id), (same.Note, same.Phase, same.ClientId));
    }

    [Fact]
    public async Task The_refused_client_change_speaks_the_chosen_language_with_the_singular_form()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        var brava = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", acme.Id), env.Token);
        await env.AddHourAsync(project.Id, 9);
        await env.InvoiceNovemberAsync(project.Id);

        var italian = await Assert.ThrowsAsync<ClientChangeRefusedException>(() =>
            env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(ClientId: brava.Id), env.Token));
        Assert.StartsWith("Il progetto ha 1 voce fatturata:", italian.Message, StringComparison.Ordinal);

        // Solo la cultura dei testi cambia, come nelle richieste di un'installazione inglese.
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            var english = await Assert.ThrowsAsync<ClientChangeRefusedException>(() =>
                env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(ClientId: brava.Id), env.Token));
            Assert.Equal(
                "The project has 1 invoiced entry: it cannot change client. Derive a new project under the chosen client.", english.Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }

        Assert.Equal(acme.Id, Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token)).ClientId);
    }

    [Fact]
    public async Task Deriving_copies_the_project_under_the_new_client_adds_it_to_the_folders_and_closes_the_old_one()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM", HourlyRateCents: 5000), env.Token);
        var brava = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        var old = await env.Catalog.AddProjectAsync(
            new ProjectDraft("ACM_APP", acme.Id, "#123456", "nota", false, 6000, "Anna", "Gestionale", BillingTypes.Fixed, 150000, 10, FixedUnits.Hours, "fase 1", "BETA"),
            env.Token);
        var other = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_APP_EXTRA", acme.Id), env.Token);
        var own = await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\App", old.Id, env.Token);
        var shared = await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\Condivisa", other.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\Condivisa", old.Id, env.Token);
        await env.AddHourAsync(old.Id, 9, billable: true);
        Assert.Equal(1, (await env.InvoiceNovemberAsync(old.Id)).Entries);
        await env.AddHourAsync(old.Id, 11);
        var invoicesBefore = JsonSerializer.Serialize(await env.Exports.ListInvoicesAsync(env.Token));

        var derivation = await env.Catalog.DeriveProjectAsync(old.Id, brava.Id, null, env.Token);

        var created = derivation.New;
        Assert.Equal(("ACM_APP2", brava.Id, "BRV"), (created.Name, created.ClientId, created.ClientName));
        Assert.Equal(
            ("Gestionale", "nota", "Anna", false, 6000L, BillingTypes.Fixed, 150000L, 10d, FixedUnits.Hours, "fase 1", "#123456"),
            (created.FullName, created.Note, created.ContactPerson, created.Billable, created.HourlyRateCents!.Value, created.BillingType,
             created.FixedAmountCents!.Value, created.FixedQuantity!.Value, created.FixedUnit, created.FixedDescription, created.Color));
        Assert.Null(created.Phase);
        Assert.Equal((ProjectPhases.Closed, acme.Id, "ACM_APP"), (derivation.Old.Phase, derivation.Old.ClientId, derivation.Old.Name));

        // Il nuovo si aggiunge alle cartelle del vecchio; la colonna project_id delle cartelle non cambia.
        var links = await env.MachineHours.ListLinksAsync(env.Token);
        Assert.Equal([old.Id, created.Id], links.Single(link => link.Id == own.Id).Projects.Select(project => project.ProjectId).Order());
        Assert.Equal([old.Id, other.Id, created.Id], links.Single(link => link.Id == shared.Id).Projects.Select(project => project.ProjectId).Order());
        await using (var connection = await env.Database.OpenAsync(env.Token))
        {
            Assert.Equal(
                [(own.Id, old.Id), (shared.Id, other.Id)],
                (await connection.QueryAsync<(long, long)>("SELECT id, project_id FROM machine_folders ORDER BY id")).ToList());
        }

        // Le voci, fatturate o no, restano sul vecchio, e le fatture emesse non cambiano.
        var entries = await env.Entries.ListAllAsync(new TimeEntryFilter(), env.Token);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry => Assert.Equal(old.Id, entry.ProjectId));
        Assert.Equal(invoicesBefore, JsonSerializer.Serialize(await env.Exports.ListInvoicesAsync(env.Token)));

        // Il codice non deve esistere già, a parte maiuscole e minuscole; senza colore proprio vale la sfumatura del cliente nuovo.
        var duplicate = await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.DeriveProjectAsync(other.Id, brava.Id, "acm_app2", env.Token));
        Assert.Contains("acm_app2", duplicate.Message, StringComparison.Ordinal);
        var second = await env.Catalog.DeriveProjectAsync(other.Id, brava.Id, " BRV_EXTRA ", env.Token);
        // BRV_EXTRA è il secondo progetto di BRV in ordine di id (dopo ACM_APP2): prende la sfumatura della posizione 1.
        Assert.Equal(
            ("BRV_EXTRA", "", ProjectColors.Project("", brava.Id, brava.Color, 1)),
            (second.New.Name, second.New.Color, second.New.EffectiveColor));
        Assert.NotEqual(other.EffectiveColor, second.New.EffectiveColor);
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.DeriveProjectAsync(old.Id, 999, "X", env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.DeriveProjectAsync(999, brava.Id, "Y", env.Token));
        Assert.Equal(4, (await env.Catalog.ListProjectsAsync(null, true, env.Token)).Count);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("http://nas:5198", true)]
    [InlineData("https://ok.example", true)]
    [InlineData("https://cattivo.example", false)]
    public void Access_control_checks_only_the_origin(string? origin, bool expected)
    {
        var access = new AccessControl(["https://ok.example"]);

        Assert.Equal(expected, access.IsOriginAllowed(origin, "http://nas:5198"));
    }
}
