// Prove della panoramica dei progetti e della riga di stato: settimane da lunedì nel fuso di Roma, anche in quella del
// cambio d'ora del 25 ottobre 2026 e con una voce a cavallo della mezzanotte di domenica; ore macchina calcolate come il
// confronto (intervallo intero nel giorno in cui comincia, unione delle sessioni parallele); cartella condivisa e progetto in
// due gruppi, con i totali come unione; ultima attività; archiviati esclusi; fasi; classi del filtro per fatturazione con i
// casi di confine; scrittura della riga di stato dalla cartella o dal progetto. Gli orari degli intervalli sono in UTC.

using Oroclocco.Domain;

namespace Oroclocco.Tests;

public sealed class ProjectOverviewTests : IAsyncLifetime
{
    private const string FolderA = @"D:\Clienti\A";
    private const string SharedFolder = @"D:\Clienti\Condivisa";

    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private static MachineSessionDraft Session(string id, string folder, params (string Start, string End)[] intervals) =>
        new(id, folder, "main", intervals.Select(interval => new MachineInterval(interval.Start, interval.End)).ToList(), "1");

    private Task<MachineSessionsRecorded> RecordAsync(params MachineSessionDraft[] sessions) => env.MachineHours.RecordAsync(sessions, env.Token);

    private Task<ProjectOverview> OverviewAsync(string? billingClass = null) => env.Overview.GetAsync(billingClass, env.Token);

    private Task<TimeEntryView> AddEntryAsync(long projectId, string start, string end) =>
        env.Entries.AddAsync(new TimeEntryDraft("lavoro", projectId), start, end, env.Token);

    [Fact]
    public async Task Weeks_start_on_monday_in_rome_also_across_the_october_time_change()
    {
        env.Clock.Now = new DateTimeOffset(2026, 10, 28, 11, 0, 0, TimeSpan.Zero);
        var project = await env.AddProjectAsync("MIO_ORO");
        await env.MachineHours.LinkFolderAsync(FolderA, project.Id, env.Token);

        // Ore uomo: lunedì 19 ottobre poco dopo mezzanotte (ancora ora legale), una voce da domenica 25 alle 23 a lunedì 26
        // all'una (dopo il cambio d'ora) che conta tutta nella settimana in cui comincia, lunedì 26 e domenica 18.
        await AddEntryAsync(project.Id, "2026-10-19T00:10", "2026-10-19T00:40");
        await AddEntryAsync(project.Id, "2026-10-25T23:00", "2026-10-26T01:00");
        await AddEntryAsync(project.Id, "2026-10-26T00:30", "2026-10-26T01:00");
        await AddEntryAsync(project.Id, "2026-10-18T23:30", "2026-10-18T23:50");
        await AddEntryAsync(project.Id, "2026-09-06T10:00", "2026-09-06T11:00");

        // Ore macchina: lunedì 19 alle 00:30 di Roma, domenica 25 alle 23:30 (fino a lunedì 00:30, tutto a domenica),
        // lunedì 26 alle 00:40 e domenica 18 alle 23:30.
        await RecordAsync(Session("s1", FolderA,
            ("2026-10-18T22:30:00Z", "2026-10-18T23:00:00Z"),
            ("2026-10-25T22:30:00Z", "2026-10-25T23:30:00Z"),
            ("2026-10-25T23:40:00Z", "2026-10-26T00:10:00Z"),
            ("2026-10-18T21:30:00Z", "2026-10-18T21:45:00Z")));

        var overview = await OverviewAsync();

        Assert.Equal("2026-10-28", overview.Today);
        Assert.Equal(["2026-09-07", "2026-09-14", "2026-09-21", "2026-09-28", "2026-10-05", "2026-10-12", "2026-10-19", "2026-10-26"], overview.Weeks);
        var line = Assert.Single(overview.Projects);
        Assert.Equal([0m, 0m, 0m, 0m, 0m, 0.33m, 2.5m, 0.5m], line.HumanHours);
        Assert.Equal([0m, 0m, 0m, 0m, 0m, 0.25m, 1.5m, 0.5m], line.MachineHours);
        Assert.Equal(line.MachineHours, overview.MachineTotalHours);
        Assert.Equal(line.HumanHours, overview.HumanTotalHours);

        // La pagina «Ore macchina» dice lo stesso per la settimana del cambio d'ora.
        var comparison = await env.MachineHours.CompareAsync(new DateOnly(2026, 10, 19), new DateOnly(2026, 10, 25), false, 15, null, env.Token);
        Assert.Equal(5400, comparison.Lines.Sum(item => item.MachineSeconds));
        Assert.Equal(9000, comparison.Lines.Sum(item => item.HumanSeconds));
    }

    [Fact]
    public async Task A_project_in_two_groups_has_the_union_of_its_folders_and_page_totals_count_shared_hours_once()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM", HourlyRateCents: 5000), env.Token);
        var a = await env.Catalog.AddProjectAsync(new ProjectDraft("A_WEB", acme.Id), env.Token);
        var b = await env.Catalog.AddProjectAsync(new ProjectDraft("B_WEB_INTERNO", acme.Id, Billable: false), env.Token);
        var c = await env.Catalog.AddProjectAsync(new ProjectDraft("C_SHOP", acme.Id), env.Token);
        await env.MachineHours.LinkFolderAsync(FolderA, a.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(SharedFolder, a.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(SharedFolder, b.Id, env.Token);

        // Due sessioni parallele nella cartella di A (unione 08:00-09:30) e una nella cartella condivisa (09:00-10:00).
        await RecordAsync(
            Session("s1", FolderA, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")),
            Session("s2", FolderA + @"\src", ("2026-11-03T08:30:00Z", "2026-11-03T09:30:00Z")),
            Session("s3", SharedFolder, ("2026-11-03T09:00:00Z", "2026-11-03T10:00:00Z")));
        await env.AddHourAsync(a.Id);
        await AddEntryAsync(b.Id, "2026-11-03T11:00", "2026-11-03T11:30");

        var overview = await OverviewAsync();

        Assert.Equal("2026-11-09", overview.Weeks[^1]);
        var lineA = overview.Projects.Single(line => line.Id == a.Id);
        var lineB = overview.Projects.Single(line => line.Id == b.Id);
        var lineC = overview.Projects.Single(line => line.Id == c.Id);
        Assert.Equal((2m, 1m, 0m), (lineA.MachineHours[6], lineB.MachineHours[6], lineC.MachineHours[6]));
        Assert.Equal((1m, 0.5m), (lineA.HumanHours[6], lineB.HumanHours[6]));
        Assert.Equal([FolderA, SharedFolder], lineA.Folders);
        Assert.Equal([SharedFolder], lineB.Folders);
        Assert.Equal([new ProjectReference(b.Id, "B_WEB_INTERNO")], lineA.MachineSharedWith);
        Assert.Equal([new ProjectReference(a.Id, "A_WEB")], lineB.MachineSharedWith);
        Assert.Empty(lineC.MachineSharedWith);
        Assert.Equal((2m, 1.5m), (overview.MachineTotalHours[6], overview.HumanTotalHours[6]));

        // Con il filtro i totali sono quelli dei soli progetti elencati.
        var hourly = await OverviewAsync(BillingClasses.Hourly);
        Assert.Equal([a.Id, c.Id], hourly.Projects.Select(line => line.Id));
        Assert.Equal((BillingClasses.Hourly, 2m, 1m), (hourly.BillingClass, hourly.MachineTotalHours[6], hourly.HumanTotalHours[6]));
        var notBillable = await OverviewAsync(BillingClasses.NotBillable);
        Assert.Equal([b.Id], notBillable.Projects.Select(line => line.Id));
        Assert.Equal((1m, 0.5m), (notBillable.MachineTotalHours[6], notBillable.HumanTotalHours[6]));
    }

    [Fact]
    public async Task Last_activity_comes_from_entries_or_machine_hours_and_archived_projects_are_left_out()
    {
        var entriesOnly = await env.Catalog.AddProjectAsync(new ProjectDraft("A_VOCI", Phase: "IDEA"), env.Token);
        var machineOnly = await env.AddProjectAsync("B_MACCHINA");
        var both = await env.AddProjectAsync("C_ENTRAMBE");
        var sameDay = await env.AddProjectAsync("D_STESSO_GIORNO");
        var never = await env.AddProjectAsync("E_MAI");
        var archived = await env.AddProjectAsync("F_ARCHIVIATO");
        await env.MachineHours.LinkFolderAsync(@"D:\B", machineOnly.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"D:\C", both.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"D:\D", sameDay.Id, env.Token);
        await AddEntryAsync(entriesOnly.Id, "2026-08-01T10:00", "2026-08-01T11:00");
        await AddEntryAsync(both.Id, "2026-11-03T10:00", "2026-11-03T11:00");
        await AddEntryAsync(sameDay.Id, "2026-11-03T10:00", "2026-11-03T11:00");
        await AddEntryAsync(archived.Id, "2026-11-03T10:00", "2026-11-03T11:00");
        await RecordAsync(
            Session("b1", @"D:\B", ("2026-11-04T08:00:00Z", "2026-11-04T09:00:00Z"), ("2026-11-05T23:30:00Z", "2026-11-05T23:50:00Z")),
            Session("c1", @"D:\C", ("2026-11-04T08:00:00Z", "2026-11-04T09:00:00Z")),
            Session("d1", @"D:\D", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")));
        await env.Catalog.ArchiveProjectAsync(archived.Id, true, env.Token);

        var lines = (await OverviewAsync()).Projects;

        Assert.Equal(["A_VOCI", "B_MACCHINA", "C_ENTRAMBE", "D_STESSO_GIORNO", "E_MAI"], lines.Select(line => line.Name));
        Assert.Equal(
            [new ProjectActivity("2026-08-01", "ENTRIES"), new ProjectActivity("2026-11-06", "MACHINE"), new ProjectActivity("2026-11-04", "MACHINE"),
             new ProjectActivity("2026-11-03", "ENTRIES"), null],
            lines.Select(line => line.LastActivity));
        Assert.Equal(["IDEA", null, null, null, null], lines.Select(line => line.Phase));
        Assert.All(lines[0].HumanHours, hours => Assert.Equal(0m, hours));
        Assert.All(lines, line => Assert.Equal(("", "", (string?)null), (line.StatusText, line.NextStep, line.StatusUpdatedAt)));
    }

    [Fact]
    public async Task Every_project_falls_in_exactly_one_billing_class()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM", HourlyRateCents: 5000), env.Token);
        var noRate = await env.Catalog.AddClientAsync(new ClientDraft("SENZA"), env.Token);
        var mine = await env.Catalog.AddClientAsync(new ClientDraft("MIO", Personal: true), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("A_ORE", acme.Id), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("B_ORE_PROPRIA", noRate.Id, HourlyRateCents: 4000), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("C_ORE_SENZA_TARIFFA", noRate.Id), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("D_SENZA_CLIENTE"), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("E_FORFAIT", acme.Id, BillingType: BillingTypes.Fixed, FixedAmountCents: 100000), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("F_FORFAIT_NON_FATTURABILE", acme.Id, Billable: false, BillingType: BillingTypes.Fixed, FixedAmountCents: 100000), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("G_NON_FATTURABILE", acme.Id, Billable: false), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("H_PERSONALE", mine.Id), env.Token);

        var all = await OverviewAsync();

        Assert.Equal(
            [("A_ORE", "HOURLY", false), ("B_ORE_PROPRIA", "HOURLY", false), ("C_ORE_SENZA_TARIFFA", "HOURLY", true), ("D_SENZA_CLIENTE", "HOURLY", true),
             ("E_FORFAIT", "FIXED", false), ("F_FORFAIT_NON_FATTURABILE", "NOT_BILLABLE", false), ("G_NON_FATTURABILE", "NOT_BILLABLE", false),
             ("H_PERSONALE", "HOURLY", true)],
            all.Projects.Select(line => (line.Name, line.BillingClass, line.MissingRate)));
        Assert.True(all.Projects.Single(line => line.Name == "H_PERSONALE").ClientPersonal);

        var byClass = new Dictionary<string, IEnumerable<string>>();
        foreach (var billingClass in new[] { BillingClasses.Hourly, BillingClasses.Fixed, BillingClasses.NotBillable })
        {
            byClass[billingClass] = (await OverviewAsync(billingClass)).Projects.Select(line => line.Name);
        }

        Assert.Equal(["A_ORE", "B_ORE_PROPRIA", "C_ORE_SENZA_TARIFFA", "D_SENZA_CLIENTE", "H_PERSONALE"], byClass[BillingClasses.Hourly]);
        Assert.Equal(["E_FORFAIT"], byClass[BillingClasses.Fixed]);
        Assert.Equal(["F_FORFAIT_NON_FATTURABILE", "G_NON_FATTURABILE"], byClass[BillingClasses.NotBillable]);
        Assert.Equal(all.Projects.Count, byClass.Values.Sum(names => names.Count()));
        await Assert.ThrowsAsync<DomainRuleException>(() => OverviewAsync("ORE"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_billing_class_means_no_filter(string billingClass)
    {
        await env.AddProjectAsync("A_ORE");
        await env.Catalog.AddProjectAsync(new ProjectDraft("B_NON", Billable: false), env.Token);

        var overview = await OverviewAsync(billingClass);

        Assert.Null(overview.BillingClass);
        Assert.Equal(["A_ORE", "B_NON"], overview.Projects.Select(line => line.Name));
    }

    [Fact]
    public async Task Archived_projects_are_not_named_among_those_sharing_machine_hours()
    {
        var a = await env.AddProjectAsync("A_WEB");
        var b = await env.AddProjectAsync("B_WEB_VECCHIO");
        await env.MachineHours.LinkFolderAsync(SharedFolder, a.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(SharedFolder, b.Id, env.Token);
        await RecordAsync(Session("s1", SharedFolder, ("2026-11-03T09:00:00Z", "2026-11-03T10:00:00Z")));
        await env.Catalog.ArchiveProjectAsync(b.Id, true, env.Token);

        var line = Assert.Single((await OverviewAsync()).Projects);

        Assert.Equal(a.Id, line.Id);
        Assert.Empty(line.MachineSharedWith);
        Assert.Equal([SharedFolder], line.Folders);
        Assert.Equal(1m, line.MachineHours[6]);
    }

    [Fact]
    public async Task Phases_are_checked_set_and_removed()
    {
        Assert.Equal(ProjectPhases.Description, string.Join(", ", ProjectPhases.All.Select(phase => $"{phase.Code} ({phase.Label})")));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.AddProjectAsync(new ProjectDraft("X", Phase: "FINITO"), env.Token));
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("MIO_ORO", Phase: "IDEA"), env.Token);
        Assert.Equal("IDEA", project.Phase);
        var error = await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Phase: "idea"), env.Token));
        Assert.Contains("WAITING_CLIENT (In attesa del cliente)", error.Message, StringComparison.Ordinal);

        // Ogni codice dell'elenco è accettato anche dal vincolo del database.
        foreach (var (code, _) in ProjectPhases.All)
        {
            Assert.Equal(code, (await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Phase: code), env.Token)).Phase);
        }

        Assert.Null((await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Phase: "BETA", RemovePhase: true), env.Token)).Phase);
        Assert.Null((await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Note: "resta senza fase"), env.Token)).Phase);
    }

    [Fact]
    public async Task The_status_line_is_written_from_the_folder_or_the_project()
    {
        var brava = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        var mine = await env.Catalog.AddClientAsync(new ClientDraft("MIO", Personal: true), env.Token);
        var app = await env.Catalog.AddProjectAsync(new ProjectDraft("BRV_APP", brava.Id), env.Token);
        var extra = await env.Catalog.AddProjectAsync(new ProjectDraft("BRV_APP_EXTRA", brava.Id), env.Token);
        var oro = await env.Catalog.AddProjectAsync(new ProjectDraft("MIO_ORO", mine.Id), env.Token);
        var alone = await env.Catalog.AddProjectAsync(new ProjectDraft("MIO_VECCHIO", mine.Id), env.Token);
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\App", app.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\App", extra.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Casa\Oroclocco", oro.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"D:\Vecchio", alone.Id, env.Token);
        async Task<Dictionary<string, string>> StatusesAsync() =>
            (await OverviewAsync()).Projects.ToDictionary(line => line.Name, line => $"{line.StatusText}|{line.NextStep}|{line.StatusUpdatedAt}");

        // Una sottocartella trova il progetto dell'abbinamento più lungo; data e ora le mette il servizio, in UTC.
        var written = await env.Overview.RecordStatusAsync(" slice 1 pronta ", "prova manuale", @"c:/lavori/casa/oroclocco/src", null, env.Token);
        Assert.Equal(new ProjectStatusRecorded(oro.Id, "MIO_ORO", "slice 1 pronta", "prova manuale", "2026-11-09T12:00:00Z"), written);
        Assert.Equal("slice 1 pronta|prova manuale|2026-11-09T12:00:00Z", (await StatusesAsync())["MIO_ORO"]);

        // Una cartella con due progetti aperti chiede il progetto e non scrive nulla.
        var before = await StatusesAsync();
        var twoProjects = await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Overview.RecordStatusAsync("stato", "passo", @"C:\Lavori\Brava\App", null, env.Token));
        Assert.Contains($"{app.Id} (BRV_APP)", twoProjects.Message, StringComparison.Ordinal);
        Assert.Contains($"{extra.Id} (BRV_APP_EXTRA)", twoProjects.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync("stato", "passo", @"C:\Lavori\Brava\App", oro.Id, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync("stato", "passo", @"D:\Non\Abbinata", null, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync(new string('x', 301), "", null, oro.Id, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync("stato", new string('x', 301), null, oro.Id, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync("   ", "passo", null, oro.Id, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync("stato", "passo", " ", null, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync("stato", "passo", null, 999, env.Token));
        Assert.Equal(before, await StatusesAsync());

        // Con il progetto indicato si scrive; trecento caratteri sono ammessi e la nuova riga sostituisce la precedente.
        env.Clock.Now = env.Clock.Now.AddHours(1);
        await env.Overview.RecordStatusAsync("stato", "passo", @"C:\Lavori\Brava\App", extra.Id, env.Token);
        await env.Overview.RecordStatusAsync(new string('s', 300), "", null, oro.Id, env.Token);
        var after = await StatusesAsync();
        Assert.Equal("stato|passo|2026-11-09T13:00:00Z", after["BRV_APP_EXTRA"]);
        Assert.Equal($"{new string('s', 300)}||2026-11-09T13:00:00Z", after["MIO_ORO"]);

        // I progetti chiusi o archiviati della cartella non contano: dopo una derivazione la cartella torna a un solo progetto.
        var derived = (await env.Catalog.DeriveProjectAsync(oro.Id, brava.Id, null, env.Token)).New;
        Assert.Equal(derived.Id, (await env.Overview.RecordStatusAsync("versione 2", "", @"C:\Lavori\Casa\Oroclocco", null, env.Token)).ProjectId);
        await env.Catalog.ArchiveProjectAsync(extra.Id, true, env.Token);
        Assert.Equal(app.Id, (await env.Overview.RecordStatusAsync("solo APP", "", @"C:\Lavori\Brava\App", null, env.Token)).ProjectId);
        await env.Catalog.UpdateProjectAsync(alone.Id, new ProjectPatch(Phase: ProjectPhases.Closed), env.Token);
        var onlyClosed = await Assert.ThrowsAsync<DomainRuleException>(() => env.Overview.RecordStatusAsync("stato", "", @"D:\Vecchio", null, env.Token));
        Assert.Contains("chiusi o archiviati", onlyClosed.Message, StringComparison.Ordinal);
    }
}
