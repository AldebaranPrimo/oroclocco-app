// Prove delle ore macchina: registrazione ripetibile per sessione, unione degli intervalli delle sessioni parallele,
// abbinamento delle cartelle (prefisso più lungo, maiuscole e barre ignorate), cartelle con più progetti (riga di gruppo,
// ore uomo contate una volta, togliere un progetto, cancellare un progetto di una cartella condivisa), giorno di un
// intervallo a cavallo di mezzanotte, giorni scoperti e progetti personali, esportazione e conteggi delle ore uomo identici
// con e senza ore macchina, segnalazioni ignorate (giorni scoperti e cartelle temporanee), filtro per cartella di lavoro,
// titolo delle sessioni, ore macchina passate dopo la derivazione di un progetto (al gruppo del vecchio e del nuovo), passaggi
// dello schema dalla versione 5, dalla 6, dalla 7, dalla 8 e dalla 10 senza toccare i dati esistenti. Gli orari degli
// intervalli sono in UTC: a novembre l'ora di Roma è un'ora avanti.

using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.Sqlite;
using Oroclocco.Data;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

public sealed class MachineHoursTests : IAsyncLifetime
{
    private const string OrocloccoFolder = @"C:\Lavori\Casa\Oroclocco";

    private static readonly DateOnly November1 = new(2026, 11, 1);
    private static readonly DateOnly November30 = new(2026, 11, 30);

    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private static MachineSessionDraft Session(string id, string folder, params (string Start, string End)[] intervals) =>
        new(id, folder, "main", intervals.Select(interval => new MachineInterval(interval.Start, interval.End)).ToList(), "1");

    private Task<MachineSessionsRecorded> RecordAsync(params MachineSessionDraft[] sessions) => env.MachineHours.RecordAsync(sessions, env.Token);

    private Task<MachineComparison> CompareAsync(
        DateOnly from, DateOnly to, bool onlyUncovered = false, int minimumMinutes = MachineHoursService.DefaultMinimumMinutes, string? folder = null) =>
        env.MachineHours.CompareAsync(from, to, onlyUncovered, minimumMinutes, folder, env.Token);

    private Task<IReadOnlyList<UnmatchedFolder>> UnmatchedAsync(string? folder = null) => env.MachineHours.ListUnmatchedFoldersAsync(folder, env.Token);

    // Servizio delle ore macchina su un altro database (quello di una prova di migrazione), con l'orologio e i testi delle prove.
    private MachineHoursService NewService(Database database) =>
        new(database, new TimeEntryService(database, env.Time, env.Clock, TestEnvironment.Localizer<DomainTexts>()), env.Time, env.Clock,
            TestEnvironment.Localizer<DomainTexts>());

    [Fact]
    public async Task Recording_again_replaces_the_intervals_of_the_same_session()
    {
        var first = await RecordAsync(Session("s1", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z"), ("2026-11-03T10:00:00Z", "2026-11-03T10:30:00Z")));
        await RecordAsync(Session("s2", OrocloccoFolder, ("2026-11-03T12:00:00Z", "2026-11-03T12:10:00Z")));
        var again = await RecordAsync(Session("s1", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T08:15:00Z")));

        Assert.Equal(new MachineSessionsRecorded(1, 2), first);
        Assert.Equal(new MachineSessionsRecorded(1, 1), again);
        var sessions = await env.MachineHours.ListSessionsAsync(November1, November30, null, env.Token);
        Assert.Equal(["s2", "s1"], sessions.Select(session => session.SessionId));
        var s1 = sessions.Single(session => session.SessionId == "s1");
        Assert.Equal(900, s1.Seconds);
        Assert.Equal("2026-11-03T09:00:00+01:00", Assert.Single(s1.Intervals).Start);
        Assert.Equal("main", s1.GitBranch);
        Assert.Empty(s1.ProjectIds);
        Assert.Equal(600, sessions.Single(session => session.SessionId == "s2").Seconds);
    }

    [Fact]
    public async Task A_rejected_session_leaves_the_whole_batch_unwritten()
    {
        var error = await Assert.ThrowsAsync<DomainRuleException>(() => RecordAsync(
            Session("buona", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")),
            Session("rovescia", OrocloccoFolder, ("2026-11-03T09:00:00Z", "2026-11-03T08:00:00Z"))));

        Assert.Contains("rovescia", error.Message);
        Assert.Empty(await env.MachineHours.ListSessionsAsync(November1, November30, null, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => RecordAsync(Session("", OrocloccoFolder)));
        await Assert.ThrowsAsync<DomainRuleException>(() => RecordAsync(Session("s", "  ")));
    }

    [Fact]
    public async Task Parallel_sessions_of_the_same_project_count_once()
    {
        var project = await env.AddProjectAsync("MIO_ORO");
        await env.MachineHours.LinkFolderAsync(OrocloccoFolder, project.Id, env.Token);
        await RecordAsync(
            Session("s1", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")),
            Session("s2", @"c:\lavori\casa\oroclocco", ("2026-11-03T08:30:00Z", "2026-11-03T09:30:00Z")));

        var line = Assert.Single((await CompareAsync(November1, November30)).Lines);

        Assert.Equal(("2026-11-03", project.Id, 2, 5400L), (line.Date, Assert.Single(line.ProjectIds), line.Sessions, line.MachineSeconds));
        Assert.Equal(1.5m, line.MachineHours);
    }

    [Fact]
    public async Task The_longest_linked_folder_wins_ignoring_case_and_slashes()
    {
        var general = await env.AddProjectAsync("MIO_GEN");
        var oroclocco = await env.AddProjectAsync("MIO_ORO");
        var home = await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Casa", general.Id, env.Token);
        await env.MachineHours.LinkFolderAsync("c:/lavori/casa/oroclocco/", oroclocco.Id, env.Token);
        await RecordAsync(
            Session("web", @"c:\Lavori\Casa\Oroclocco\web", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")),
            Session("altro", @"C:\Lavori\Casa\Altro", ("2026-11-03T08:00:00Z", "2026-11-03T08:30:00Z")),
            Session("casa", @"C:\Lavori\CasaNuova", ("2026-11-03T08:00:00Z", "2026-11-03T08:20:00Z")));

        var sessions = (await env.MachineHours.ListSessionsAsync(November1, November30, null, env.Token)).ToDictionary(session => session.SessionId);
        Assert.Equal([oroclocco.Id], sessions["web"].ProjectIds);
        Assert.Equal([general.Id], sessions["altro"].ProjectIds);
        Assert.Empty(sessions["casa"].ProjectIds);
        Assert.Equal(["web"], (await env.MachineHours.ListSessionsAsync(November1, November30, oroclocco.Id, env.Token)).Select(session => session.SessionId));

        var unmatched = Assert.Single(await UnmatchedAsync());
        Assert.Equal((@"C:\Lavori\CasaNuova", 1, 1200L, "2026-11-03", "2026-11-03"), (unmatched.Folder, unmatched.Sessions, unmatched.Seconds, unmatched.FirstDate, unmatched.LastDate));
        var folderLine = Assert.Single((await CompareAsync(November1, November30)).Lines, line => line.ProjectIds.Count == 0);
        Assert.Equal((@"C:\Lavori\CasaNuova", 1200L, false), (folderLine.Folder, folderLine.MachineSeconds, folderLine.Uncovered));

        // La stessa cartella scritta in un altro modo aggiunge il progetto all'abbinamento esistente invece di crearne un secondo.
        var moved = await env.MachineHours.LinkFolderAsync(@"C:\LAVORI\CASA", oroclocco.Id, env.Token);
        Assert.Equal(home.Id, moved.Id);
        Assert.Equal(["MIO_GEN", "MIO_ORO"], moved.Projects.Select(project => project.ProjectName));
        Assert.Equal(2, (await env.MachineHours.ListLinksAsync(env.Token)).Count);

        await env.MachineHours.DeleteLinkAsync(moved.Id, env.Token);
        Assert.Equal(
            new HashSet<string> { @"C:\Lavori\Casa\Altro", @"C:\Lavori\CasaNuova" },
            (await UnmatchedAsync()).Select(folder => folder.Folder).ToHashSet());
        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.LinkFolderAsync(OrocloccoFolder, 999, env.Token));
    }

    [Fact]
    public async Task Temporary_folders_keep_their_hours_are_never_linked_and_flag_use_on_several_days()
    {
        const string scratchpad = @"C:\Users\utente\AppData\Local\Temp\claude\00000000-0000-0000-0000-000000000001\scratchpad";
        const string desktop = @"C:\Users\utente\AppData\Roaming\Claude\scratch-workspaces\00000000-0000-0000-0000-000000000002\scratch-0001";
        var project = await env.AddProjectAsync("MIO_ORO");
        await RecordAsync(
            Session("prova", scratchpad, ("2026-11-03T08:00:00Z", "2026-11-03T08:01:00Z")),
            Session("desktop", desktop, ("2026-11-17T08:00:00Z", "2026-11-17T09:00:00Z"), ("2026-11-19T08:00:00Z", "2026-11-19T08:30:00Z")),
            Session("vera", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T08:20:00Z")));

        var folders = (await UnmatchedAsync()).ToDictionary(folder => folder.Folder);
        Assert.Equal((true, false, 60L), (folders[scratchpad].Temporary, folders[scratchpad].Anomaly, folders[scratchpad].Seconds));
        Assert.Equal((true, true, 5400L), (folders[desktop].Temporary, folders[desktop].Anomaly, folders[desktop].Seconds));
        Assert.Equal((false, false), (folders[OrocloccoFolder].Temporary, folders[OrocloccoFolder].Anomaly));

        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.LinkFolderAsync(scratchpad, project.Id, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.LinkFolderAsync(desktop.ToUpperInvariant(), project.Id, env.Token));
        Assert.Empty(await env.MachineHours.ListLinksAsync(env.Token));

        var lines = (await CompareAsync(November1, November30)).Lines;
        Assert.All(lines.Where(line => line.Folder is scratchpad or desktop), line => Assert.True(line.Temporary));
        Assert.False(Assert.Single(lines, line => line.Folder == OrocloccoFolder).Temporary);
    }

    [Fact]
    public async Task Deleting_a_project_removes_its_links_and_the_sessions_stay()
    {
        var project = await env.AddProjectAsync("MIO_PROVA");
        await env.MachineHours.LinkFolderAsync(OrocloccoFolder, project.Id, env.Token);
        await RecordAsync(Session("s1", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")));

        await env.Catalog.DeleteProjectAsync(project.Id, env.Token);

        Assert.Empty(await env.MachineHours.ListLinksAsync(env.Token));
        Assert.Empty(Assert.Single(await env.MachineHours.ListSessionsAsync(November1, November30, null, env.Token)).ProjectIds);
    }

    [Fact]
    public async Task An_interval_across_midnight_belongs_to_the_day_it_starts()
    {
        var project = await env.AddProjectAsync("MIO_ORO");
        await env.MachineHours.LinkFolderAsync(OrocloccoFolder, project.Id, env.Token);
        await RecordAsync(Session("notte", OrocloccoFolder, ("2026-11-03T22:50:00Z", "2026-11-03T23:20:00Z")));

        var line = Assert.Single((await CompareAsync(new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 4))).Lines);

        Assert.Equal(("2026-11-03", 1800L, true), (line.Date, line.MachineSeconds, line.Uncovered));
        Assert.Empty((await CompareAsync(new DateOnly(2026, 11, 4), new DateOnly(2026, 11, 4))).Lines);
        Assert.Empty(await env.MachineHours.ListSessionsAsync(new DateOnly(2026, 11, 4), new DateOnly(2026, 11, 4), null, env.Token));
    }

    [Fact]
    public async Task A_day_is_uncovered_with_machine_hours_over_the_threshold_and_no_human_hours()
    {
        var project = await env.AddProjectAsync("MIO_ORO");
        await env.MachineHours.LinkFolderAsync(OrocloccoFolder, project.Id, env.Token);
        await RecordAsync(Session("s1", OrocloccoFolder,
            ("2026-11-03T08:00:00Z", "2026-11-03T08:20:00Z"),
            ("2026-11-04T08:00:00Z", "2026-11-04T08:20:00Z"),
            ("2026-11-05T08:00:00Z", "2026-11-05T08:10:00Z")));
        await env.Entries.AddAsync(new TimeEntryDraft("riunione", project.Id, Billable: false), "2026-11-04T15:00", "2026-11-04T15:30", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", project.Id), "2026-11-06T09:00", "2026-11-06T10:00", env.Token);

        var all = await CompareAsync(November1, November30);

        Assert.Equal(
            [("2026-11-03", 1200L, 0L, true), ("2026-11-04", 1200L, 1800L, false), ("2026-11-05", 600L, 0L, false), ("2026-11-06", 0L, 3600L, false)],
            all.Lines.Select(line => (line.Date, line.MachineSeconds, line.HumanSeconds, line.Uncovered)));
        Assert.Equal(["2026-11-03"], (await CompareAsync(November1, November30, onlyUncovered: true)).Lines.Select(line => line.Date));
        Assert.Equal(["2026-11-03", "2026-11-05"], (await CompareAsync(November1, November30, onlyUncovered: true, minimumMinutes: 5)).Lines.Select(line => line.Date));
        await Assert.ThrowsAsync<DomainRuleException>(() => CompareAsync(November30, November1));
    }

    [Fact]
    public async Task A_dismissed_day_stays_in_the_comparison_with_its_flag_and_is_never_uncovered()
    {
        var project = await env.AddProjectAsync("ACM_WEB");
        await env.MachineHours.LinkFolderAsync(OrocloccoFolder, project.Id, env.Token);
        await RecordAsync(Session("s1", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T08:30:00Z"), ("2026-11-04T08:00:00Z", "2026-11-04T08:30:00Z")));
        var day = new DateOnly(2026, 11, 3);

        await env.MachineHours.DismissDayAsync(day, [project.Id], env.Token);
        await env.MachineHours.DismissDayAsync(day, [project.Id, project.Id], env.Token);

        Assert.Equal(
            [("2026-11-03", true, false), ("2026-11-04", false, true)],
            (await CompareAsync(November1, November30)).Lines.Select(line => (line.Date, line.Dismissed, line.Uncovered)));
        Assert.Equal(["2026-11-04"], (await CompareAsync(November1, November30, onlyUncovered: true)).Lines.Select(line => line.Date));

        await env.MachineHours.RestoreDayAsync(day, [project.Id], env.Token);
        await env.MachineHours.RestoreDayAsync(day, [project.Id], env.Token);

        Assert.Equal(["2026-11-03", "2026-11-04"], (await CompareAsync(November1, November30, onlyUncovered: true)).Lines.Select(line => line.Date));
        Assert.All((await CompareAsync(November1, November30)).Lines, line => Assert.False(line.Dismissed));

        var unknown = await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.DismissDayAsync(day, [project.Id, 999], env.Token));
        Assert.Contains("999", unknown.Message);
        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.DismissDayAsync(day, [], env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.RestoreDayAsync(day, [999], env.Token));
        Assert.True((await CompareAsync(day, day)).Lines.Single().Uncovered);
    }

    [Fact]
    public async Task A_group_line_is_dismissed_only_when_all_its_projects_are()
    {
        var (app, extra) = await AddSharedFolderAsync(@"C:\Lavori\Brava\App");
        await RecordAsync(Session("app", @"C:\Lavori\Brava\App", ("2026-11-04T08:00:00Z", "2026-11-04T08:30:00Z")));
        var day = new DateOnly(2026, 11, 4);

        await env.MachineHours.DismissDayAsync(day, [app], env.Token);
        var partial = Assert.Single((await CompareAsync(November1, November30)).Lines);
        Assert.Equal((false, true), (partial.Dismissed, partial.Uncovered));

        await env.MachineHours.DismissDayAsync(day, [extra], env.Token);
        var full = Assert.Single((await CompareAsync(November1, November30)).Lines);
        Assert.Equal((true, false), (full.Dismissed, full.Uncovered));
        Assert.Empty((await CompareAsync(November1, November30, onlyUncovered: true)).Lines);
    }

    [Fact]
    public async Task Deleting_a_project_with_a_dismissed_day_removes_the_dismissal()
    {
        var project = await env.AddProjectAsync("MIO_PROVA");
        await env.MachineHours.DismissDayAsync(new DateOnly(2026, 11, 3), [project.Id], env.Token);

        await env.Catalog.DeleteProjectAsync(project.Id, env.Token);

        await using var connection = await env.Database.OpenAsync(env.Token);
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM machine_dismissed_days", cancellationToken: env.Token)));
    }

    [Fact]
    public async Task The_folder_filter_keeps_only_the_lines_of_the_projects_of_the_folder()
    {
        var (app, _) = await AddSharedFolderAsync(@"C:\Lavori\Brava\App");
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\App\Solo", app, env.Token);
        var web = await env.AddProjectAsync("ACM_WEB");
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Acme\Web", web.Id, env.Token);
        await RecordAsync(
            Session("gruppo", @"C:\Lavori\Brava\App", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")),
            Session("solo", @"C:\Lavori\Brava\App\Solo", ("2026-11-03T10:00:00Z", "2026-11-03T11:00:00Z")),
            Session("sito", @"C:\Lavori\Acme\Web", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")),
            Session("altro", @"D:\Altro", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")));
        // Ore uomo senza ore macchina: riga del solo progetto.
        await env.Entries.AddAsync(new TimeEntryDraft("riunione", web.Id), "2026-11-05T09:00", "2026-11-05T10:00", env.Token);

        Assert.Equal(5, (await CompareAsync(November1, November30)).Lines.Count);
        Assert.Equal(
            [("2026-11-03", "ACM_WEB"), ("2026-11-05", "ACM_WEB")],
            (await CompareAsync(November1, November30, folder: @"c:/lavori/acme/web/pagine")).Lines.Select(line => (line.Date, line.ProjectName)));
        // La sottocartella è abbinata al solo APP: restano le righe che contengono APP, anche quella di gruppo.
        Assert.Equal(
            ["BRV_APP", "BRV_APP + BRV_APP_EXTRA"],
            (await CompareAsync(November1, November30, folder: @"C:\Lavori\Brava\App\Solo")).Lines.Select(line => line.ProjectName));
        Assert.Equal(2, (await CompareAsync(November1, November30, folder: @"C:\Lavori\Brava\App")).Lines.Count);
        Assert.Empty((await CompareAsync(November1, November30, folder: @"D:\Altro")).Lines);
        Assert.Empty((await CompareAsync(November1, November30, folder: @"D:\Nessuna")).Lines);
    }

    [Fact]
    public async Task Unmatched_folders_carry_titles_and_dismissal_and_can_be_filtered_by_folder()
    {
        const string desktop = @"C:\Users\utente\AppData\Roaming\Claude\scratch-workspaces\00000000-0000-0000-0000-000000000002\scratch-0001";
        const string scratchpad = @"C:\Users\utente\AppData\Local\Temp\claude\00000000-0000-0000-0000-000000000001\scratchpad";
        await RecordAsync(
            Session("d1", desktop, ("2026-11-17T08:00:00Z", "2026-11-17T09:00:00Z")) with { Title = "  sito-prova.example  " },
            Session("d2", desktop, ("2026-11-20T08:00:00Z", "2026-11-20T08:30:00Z")) with { Title = "sito: pagina contatti" },
            Session("d3", desktop, ("2026-11-19T08:00:00Z", "2026-11-19T08:30:00Z")) with { Title = "sito-prova.example" },
            Session("d4", desktop, ("2026-11-18T08:00:00Z", "2026-11-18T08:30:00Z")) with { Title = "   " },
            Session("p1", scratchpad, ("2026-11-03T08:00:00Z", "2026-11-03T08:01:00Z")),
            Session("altro", @"D:\Altro", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")));

        var folder = Assert.Single(await UnmatchedAsync(desktop));
        Assert.Equal((true, true, false), (folder.Temporary, folder.Anomaly, folder.Dismissed));
        // Dalla sessione più recente, senza ripetizioni né titoli vuoti.
        Assert.Equal(["sito: pagina contatti", "sito-prova.example"], folder.Titles);
        Assert.Empty(Assert.Single(await UnmatchedAsync(scratchpad)).Titles);

        // La cartella stessa, quelle che la contengono e quelle che contiene, a parte maiuscole e barre.
        Assert.Equal([desktop], (await UnmatchedAsync(desktop.ToUpperInvariant().Replace('\\', '/') + "/")).Select(item => item.Folder));
        Assert.Equal([desktop], (await UnmatchedAsync(desktop + @"\sito")).Select(item => item.Folder));
        Assert.Equal([desktop], (await UnmatchedAsync(@"C:\Users\utente\AppData\Roaming\Claude")).Select(item => item.Folder));
        Assert.Empty(await UnmatchedAsync(@"D:\Nessuna"));
        Assert.Empty(await UnmatchedAsync(@"C:\Users\utente\AppData\Roaming\Claude\scratch"));
        Assert.Equal(3, (await UnmatchedAsync()).Count);

        await env.MachineHours.DismissFolderAsync(desktop.ToUpperInvariant(), env.Token);
        await env.MachineHours.DismissFolderAsync(desktop, env.Token);
        var dismissed = Assert.Single(await UnmatchedAsync(desktop));
        Assert.Equal((true, false, true), (dismissed.Temporary, dismissed.Anomaly, dismissed.Dismissed));

        await env.MachineHours.RestoreFolderAsync(desktop + "/", env.Token);
        await env.MachineHours.RestoreFolderAsync(desktop, env.Token);
        Assert.Equal((true, false), (Assert.Single(await UnmatchedAsync(desktop)).Anomaly, Assert.Single(await UnmatchedAsync(desktop)).Dismissed));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.DismissFolderAsync(" ", env.Token));
    }

    [Fact]
    public async Task The_session_title_is_trimmed_cut_updated_and_kept_when_a_later_send_has_none()
    {
        const string folder = @"D:\Altro";
        await RecordAsync(Session("s1", folder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")) with { Title = "  primo  " });
        Assert.Equal("primo", await TitleAsync("s1"));

        await RecordAsync(Session("s1", folder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")));
        Assert.Equal("primo", await TitleAsync("s1"));

        await RecordAsync(Session("s1", folder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")) with { Title = "secondo" });
        Assert.Equal("secondo", await TitleAsync("s1"));

        await RecordAsync(Session("s2", folder, ("2026-11-03T10:00:00Z", "2026-11-03T11:00:00Z")) with { Title = new string('x', 250) });
        Assert.Equal(new string('x', 200), await TitleAsync("s2"));

        await RecordAsync(Session("s3", folder, ("2026-11-03T12:00:00Z", "2026-11-03T13:00:00Z")) with { Title = "" });
        Assert.Null(await TitleAsync("s3"));
    }

    // Titolo registrato di una sessione, letto dal database.
    private async Task<string?> TitleAsync(string sessionId)
    {
        await using var connection = await env.Database.OpenAsync(env.Token);
        return await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT title FROM machine_sessions WHERE session_id = @SessionId", new { SessionId = sessionId }, cancellationToken: env.Token));
    }

    // Cliente con due progetti alla pari, un progetto e il suo seguito, abbinati alla stessa cartella; restituisce i due id.
    private async Task<(long App, long Extra)> AddSharedFolderAsync(string folder)
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        var app = await env.Catalog.AddProjectAsync(new ProjectDraft("BRV_APP", client.Id), env.Token);
        var extra = await env.Catalog.AddProjectAsync(new ProjectDraft("BRV_APP_EXTRA", client.Id), env.Token);
        await env.MachineHours.LinkFolderAsync(folder, extra.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(folder, app.Id, env.Token);
        return (app.Id, extra.Id);
    }

    [Fact]
    public async Task A_folder_with_two_projects_is_one_line_covered_by_the_hours_of_either()
    {
        var (app, extra) = await AddSharedFolderAsync(@"C:\Lavori\Brava\App");
        await RecordAsync(Session("app", @"c:\Lavori\Brava\App\src",
            ("2026-11-03T08:00:00Z", "2026-11-03T08:30:00Z"),
            ("2026-11-04T08:00:00Z", "2026-11-04T08:30:00Z")));
        await env.Entries.AddAsync(new TimeEntryDraft("manuale", extra), "2026-11-03T15:00", "2026-11-03T16:00", env.Token);

        var lines = (await CompareAsync(November1, November30)).Lines;

        Assert.Equal(
            [("2026-11-03", 1800L, 3600L, false), ("2026-11-04", 1800L, 0L, true)],
            lines.Select(line => (line.Date, line.MachineSeconds, line.HumanSeconds, line.Uncovered)));
        Assert.All(lines, line => Assert.Equal(($"{app},{extra}", "BRV_APP + BRV_APP_EXTRA", "BRV"), (string.Join(',', line.ProjectIds), line.ProjectName, line.ClientName)));
        Assert.Equal(["2026-11-04"], (await CompareAsync(November1, November30, onlyUncovered: true)).Lines.Select(line => line.Date));

        // Le sessioni della riga si trovano da ognuno dei due progetti.
        var session = Assert.Single(await env.MachineHours.ListSessionsAsync(November1, November30, extra, env.Token));
        Assert.Equal(($"{app},{extra}", "BRV_APP + BRV_APP_EXTRA"), (string.Join(',', session.ProjectIds), session.ProjectName));
        Assert.Single(await env.MachineHours.ListSessionsAsync(November1, November30, app, env.Token));
    }

    [Fact]
    public async Task Personal_projects_are_never_uncovered_unless_grouped_with_a_client_project()
    {
        var home = await env.Catalog.AddClientAsync(new ClientDraft("MIO", Personal: true), env.Token);
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        var oroclocco = await env.Catalog.AddProjectAsync(new ProjectDraft("MIO_ORO", home.Id), env.Token);
        var notes = await env.Catalog.AddProjectAsync(new ProjectDraft("MIO_NOTE", home.Id), env.Token);
        var shop = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_SHOP", acme.Id), env.Token);
        await env.MachineHours.LinkFolderAsync(OrocloccoFolder, oroclocco.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"D:\Note", oroclocco.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"D:\Note", notes.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"D:\Misto", notes.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"D:\Misto", shop.Id, env.Token);
        await RecordAsync(
            Session("oro", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T10:00:00Z")),
            Session("note", @"D:\Note", ("2026-11-03T11:00:00Z", "2026-11-03T12:00:00Z")),
            Session("misto", @"D:\Misto", ("2026-11-03T13:00:00Z", "2026-11-03T14:00:00Z")));

        var lines = (await CompareAsync(November1, November30)).Lines;

        Assert.Equal(
            [("ACM_SHOP + MIO_NOTE", "ACM + MIO", true), ("MIO_NOTE + MIO_ORO", "MIO", false), ("MIO_ORO", "MIO", false)],
            lines.Select(line => (line.ProjectName, line.ClientName, line.Uncovered)));
        Assert.Equal(["ACM_SHOP + MIO_NOTE"], (await CompareAsync(November1, November30, onlyUncovered: true)).Lines.Select(line => line.ProjectName));
    }

    [Fact]
    public async Task Human_hours_of_a_project_in_two_groups_count_once_in_the_smallest()
    {
        var (app, extra) = await AddSharedFolderAsync(@"C:\Lavori\Brava\App");
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\App\Solo", app, env.Token);
        var other = await env.AddProjectAsync("ACM_ALTRO");
        await RecordAsync(
            Session("gruppo", @"C:\Lavori\Brava\App", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")),
            Session("solo", @"C:\Lavori\Brava\App\Solo", ("2026-11-03T08:30:00Z", "2026-11-03T10:00:00Z")),
            Session("solo-4", @"C:\Lavori\Brava\App\Solo", ("2026-11-04T08:00:00Z", "2026-11-04T09:00:00Z")),
            Session("gruppo-4", @"C:\Lavori\Brava\App", ("2026-11-04T10:00:00Z", "2026-11-04T11:00:00Z")));
        await env.Entries.AddAsync(new TimeEntryDraft("app", app), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("extra", extra), "2026-11-03T11:00", "2026-11-03T11:30", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("altro", other.Id), "2026-11-03T12:00", "2026-11-03T12:15", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("app", app), "2026-11-04T09:00", "2026-11-04T09:20", env.Token);

        var lines = (await CompareAsync(November1, November30)).Lines;

        Assert.Equal(
            [("2026-11-03", "ACM_ALTRO", 0L, 900L, false), ("2026-11-03", "BRV_APP", 5400L, 3600L, false), ("2026-11-03", "BRV_APP + BRV_APP_EXTRA", 3600L, 1800L, false),
             ("2026-11-04", "BRV_APP", 3600L, 1200L, false), ("2026-11-04", "BRV_APP + BRV_APP_EXTRA", 3600L, 0L, false)],
            lines.Select(line => (line.Date, line.ProjectName, line.MachineSeconds, line.HumanSeconds, line.Uncovered)));
        // Ogni voce conta una volta sola: i totali delle righe sono quelli delle voci.
        Assert.Equal(3600 + 1800 + 900 + 1200, lines.Sum(line => line.HumanSeconds));
    }

    [Fact]
    public async Task Removing_a_project_from_a_folder_keeps_the_others_and_the_last_one_removes_the_link()
    {
        var (app, extra) = await AddSharedFolderAsync(@"C:\Lavori\Brava\App");
        await RecordAsync(Session("s1", @"C:\Lavori\Brava\App", ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")));
        var link = Assert.Single(await env.MachineHours.ListLinksAsync(env.Token));

        // Il primo progetto abbinato è EXTRA, quello scritto anche in machine_folders.project_id: toglierlo sposta la colonna.
        await env.MachineHours.UnlinkProjectAsync(link.Id, extra, env.Token);

        Assert.Equal([app], Assert.Single(await env.MachineHours.ListLinksAsync(env.Token)).Projects.Select(project => project.ProjectId));
        Assert.Equal(app, await LegacyProjectIdAsync(link.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.UnlinkProjectAsync(link.Id, extra, env.Token));

        await env.MachineHours.UnlinkProjectAsync(link.Id, app, env.Token);

        Assert.Empty(await env.MachineHours.ListLinksAsync(env.Token));
        Assert.Equal(@"C:\Lavori\Brava\App", Assert.Single(await UnmatchedAsync()).Folder);
        Assert.Equal(1, Assert.Single((await CompareAsync(November1, November30)).Lines).Sessions);
    }

    [Fact]
    public async Task Deleting_a_project_of_a_shared_folder_keeps_the_folder_with_the_other_projects()
    {
        var (app, extra) = await AddSharedFolderAsync(@"C:\Lavori\Brava\App");
        var link = Assert.Single(await env.MachineHours.ListLinksAsync(env.Token));
        Assert.Equal(extra, await LegacyProjectIdAsync(link.Id));

        await env.Catalog.DeleteProjectAsync(extra, env.Token);

        var kept = Assert.Single(await env.MachineHours.ListLinksAsync(env.Token));
        Assert.Equal(link.Id, kept.Id);
        Assert.Equal([app], kept.Projects.Select(project => project.ProjectId));
        Assert.Equal(app, await LegacyProjectIdAsync(link.Id));

        await env.Catalog.DeleteProjectAsync(app, env.Token);

        Assert.Empty(await env.MachineHours.ListLinksAsync(env.Token));
        await using var connection = await env.Database.OpenAsync(env.Token);
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM machine_folder_projects", cancellationToken: env.Token)));
    }

    // Valore della vecchia colonna machine_folders.project_id, che le letture ignorano ma che deve restare su un progetto della cartella.
    private async Task<long?> LegacyProjectIdAsync(long folderId)
    {
        await using var connection = await env.Database.OpenAsync(env.Token);
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT project_id FROM machine_folders WHERE id = @Id", new { Id = folderId }, cancellationToken: env.Token));
    }

    [Fact]
    public async Task Deleting_a_session_removes_its_intervals()
    {
        await RecordAsync(Session("s1", OrocloccoFolder, ("2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z")));

        await env.MachineHours.DeleteSessionAsync("s1", env.Token);

        Assert.Empty(await env.MachineHours.ListSessionsAsync(November1, November30, null, env.Token));
        await using var connection = await env.Database.OpenAsync(env.Token);
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM machine_intervals", cancellationToken: env.Token)));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.MachineHours.DeleteSessionAsync("s1", env.Token));
    }

    [Fact]
    public async Task Export_reports_and_billing_are_identical_with_or_without_machine_hours()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ACM", FullName: "Acme Srl"), env.Token);
        var web = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", client.Id, HourlyRateCents: 5000, ContactPerson: "Anna"), env.Token);
        var shop = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_SHOP", client.Id, HourlyRateCents: 5000), env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id), "2026-11-03T09:00", "2026-11-03T10:30", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("riunione interna", web.Id, Billable: false), "2026-11-04T09:00", "2026-11-04T10:00", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("modulo contatti", shop.Id), "2026-11-05T09:00", "2026-11-05T11:00", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("ottobre", shop.Id), "2026-10-20T09:00", "2026-10-20T11:00", env.Token);
        await env.Exports.ExportAsync(
            new ExportRequest(client.Id, Billable: "fatturabili", From: new DateOnly(2026, 10, 1), To: new DateOnly(2026, 10, 31), ForInvoice: true, Confirm: true),
            env.Token);

        var before = await SnapshotAsync(client.Id);

        // Ore macchina sugli stessi progetti e negli stessi giorni, comprese quelle di una cartella da abbinare.
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Acme\Web", web.Id, env.Token);
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Acme\Shop", shop.Id, env.Token);
        await RecordAsync(
            Session("m1", @"C:\Lavori\Acme\Web", ("2026-11-03T07:00:00Z", "2026-11-03T12:00:00Z")),
            Session("m2", @"C:\Lavori\Acme\Shop", ("2026-11-05T07:00:00Z", "2026-11-05T09:00:00Z"), ("2026-10-20T08:00:00Z", "2026-10-20T09:00:00Z")),
            Session("m3", @"D:\Altro", ("2026-11-06T07:00:00Z", "2026-11-06T09:00:00Z")));

        Assert.Equal(before, await SnapshotAsync(client.Id));
    }

    // Tutto ciò che le ore uomo producono: anteprima e file dell'esportazione, riepiloghi, dettaglio, ore da fatturare e fatture
    // emesse, come testo confrontabile. Il percorso del file cambia a ogni esportazione e resta fuori.
    private async Task<string> SnapshotAsync(long clientId)
    {
        var request = new ExportRequest(clientId, Billable: "fatturabili", From: November1, To: November30);
        var export = await env.Exports.ExportAsync(request, env.Token);
        var cells = new List<string>();
        using (var workbook = new XLWorkbook(export.FilePath!))
        {
            cells.AddRange(workbook.Worksheet(1).CellsUsed().Select(cell => $"{cell.Address}={cell.GetString()}"));
        }

        var parts = new object[]
        {
            export with { FilePath = null, FileName = null, Content = null },
            cells,
            await env.Exports.PreviewAsync(request with { Billable = "tutte" }, env.Token),
            await env.Exports.ListInvoicesAsync(env.Token),
            await env.Reports.SummaryAsync(new DateOnly(2026, 10, 1), November30, "progetto", null, null, env.Token),
            await env.Reports.SummaryAsync(new DateOnly(2026, 10, 1), November30, "data", null, null, env.Token),
            await env.Reports.DetailAsync(new DateOnly(2026, 10, 1), November30, null, null, env.Token),
            await env.Billing.UninvoicedAsync(null, env.Token),
        };
        return JsonSerializer.Serialize(parts);
    }

    [Fact]
    public async Task Migration_from_version_5_adds_tables_and_leaves_existing_data_untouched()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oroclocco-migrazione-{Guid.NewGuid():N}");
        var path = Path.Combine(Database.ResolvePath(Path.Combine(directory, "v5.db")));
        try
        {
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString()))
            {
                await connection.OpenAsync(env.Token);
                foreach (var step in new[] { Schema.CreateVersion1, Schema.MigrateToVersion2, Schema.MigrateToVersion3, Schema.MigrateToVersion4, Schema.MigrateToVersion5 })
                {
                    await connection.ExecuteAsync(new CommandDefinition(step, cancellationToken: env.Token));
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    PRAGMA user_version = 5;
                    INSERT INTO clients (id, name, full_name, hourly_rate_cents, personal, color) VALUES (1, 'ACM', 'Acme Srl', 5000, 0, '#1E66F5');
                    INSERT INTO projects (id, name, client_id, full_name, billing_type) VALUES (1, 'ACM_WEB', 1, 'Negozio Aurora', 'HOURLY');
                    INSERT INTO tasks (id, name, project_id) VALUES (1, 'analisi', 1);
                    INSERT INTO tags (id, name) VALUES (1, 'CALL');
                    INSERT INTO time_entries (id, description, start_at, end_at, project_id, task_id, billable)
                        VALUES (1, 'aperta', '2026-11-03T08:00:00Z', '2026-11-03T09:00:00Z', 1, 1, 1),
                               (2, 'fatturata', '2026-10-03T08:00:00Z', '2026-10-03T09:00:00Z', 1, NULL, 1);
                    INSERT INTO time_entry_tags (time_entry_id, tag_id) VALUES (1, 1), (2, 1);
                    UPDATE time_entries SET fatturato_il = '2026-10-31', invoice_reference = 'FT 12' WHERE id = 2;
                    """,
                    cancellationToken: env.Token));
            }

            var before = await DumpAsync(path);
            await new Database(path).InitializeAsync(env.Token);
            var after = await DumpAsync(path);

            Assert.Equal(5, before.Version);
            Assert.Equal(Schema.Version, after.Version);
            after = WithoutVersion9(WithoutVersion10(WithoutVersion11(after)));
            Assert.Equal(WithoutVersion9(WithoutVersion10(WithoutVersion11(before))).Objects, after.Objects.Where(item => !item.Contains("machine_", StringComparison.Ordinal)));
            Assert.Equal(
                ["index|ix_machine_dismissed_days_project", "index|ix_machine_folder_projects_project", "index|ix_machine_folders_project",
                 "index|ix_machine_intervals_session", "index|ix_machine_intervals_start", "table|machine_dismissed_days", "table|machine_dismissed_folders",
                 "table|machine_folder_projects", "table|machine_folders", "table|machine_intervals", "table|machine_sessions",
                 "trigger|machine_folders_keep_on_project_delete"],
                after.Objects.Where(item => item.Contains("machine_", StringComparison.Ordinal) && !item.StartsWith("index|sqlite_autoindex", StringComparison.Ordinal))
                    .Select(item => string.Join('|', item.Split('|').Take(2))));
            Assert.Equal(before.Rows, after.Rows.Where(row => !row.StartsWith("machine_", StringComparison.Ordinal)));
            Assert.Contains(before.Rows, row => row.Contains("FT 12", StringComparison.Ordinal));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Migration_from_version_6_copies_the_existing_links_and_leaves_everything_else_untouched()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oroclocco-migrazione-{Guid.NewGuid():N}");
        var path = Database.ResolvePath(Path.Combine(directory, "v6.db"));
        try
        {
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString()))
            {
                await connection.OpenAsync(env.Token);
                foreach (var step in new[] { Schema.CreateVersion1, Schema.MigrateToVersion2, Schema.MigrateToVersion3, Schema.MigrateToVersion4, Schema.MigrateToVersion5, Schema.MigrateToVersion6 })
                {
                    await connection.ExecuteAsync(new CommandDefinition(step, cancellationToken: env.Token));
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    PRAGMA user_version = 6;
                    INSERT INTO clients (id, name, personal) VALUES (1, 'BRV', 0);
                    INSERT INTO projects (id, name, client_id) VALUES (1, 'BRV_APP', 1), (2, 'BRV_WEB', 1);
                    INSERT INTO time_entries (id, description, start_at, end_at, project_id, billable)
                        VALUES (1, 'fatturata', '2026-10-03T08:00:00Z', '2026-10-03T09:00:00Z', 1, 1);
                    UPDATE time_entries SET fatturato_il = '2026-10-31', invoice_reference = 'FT 7' WHERE id = 1;
                    INSERT INTO machine_folders (id, folder, folder_key, project_id)
                        VALUES (1, 'C:\Lavori\Brava\App', 'c:/lavori/brava/app', 1), (2, 'C:\Lavori\Brava\Web', 'c:/lavori/brava/web', 2);
                    INSERT INTO machine_sessions (session_id, folder, git_branch, script_version, recorded_at)
                        VALUES ('s1', 'C:\Lavori\Brava\App', 'main', '2', '2026-11-19T10:00:00Z');
                    INSERT INTO machine_intervals (session_id, start_at, end_at) VALUES ('s1', '2026-11-03T08:00:00Z', '2026-11-03T09:00:00Z');
                    """,
                    cancellationToken: env.Token));
            }

            var before = await DumpAsync(path);
            var database = new Database(path);
            await database.InitializeAsync(env.Token);
            var after = await DumpAsync(path);

            Assert.Equal((6, Schema.Version), (before.Version, after.Version));
            // Le aggiunte delle versioni dalla 8 in poi hanno la loro prova: qui si tolgono, per guardare solo il passaggio alla 7.
            var (beforeObjects, beforeRows) = WithoutVersion8(WithoutVersion9(WithoutVersion10(WithoutVersion11(before))));
            var (afterObjects, afterRows) = WithoutVersion8(WithoutVersion9(WithoutVersion10(WithoutVersion11(after))));
            static bool IsNew(string item) => item.Contains("machine_folder_projects", StringComparison.Ordinal) || item.Contains("machine_folders_keep_on_project_delete", StringComparison.Ordinal);
            Assert.Equal(beforeObjects, afterObjects.Where(item => !IsNew(item)));
            Assert.Equal(3, afterObjects.Count(IsNew));
            Assert.Equal(beforeRows, afterRows.Where(row => !row.StartsWith("machine_folder_projects|", StringComparison.Ordinal)));
            Assert.Equal(["machine_folder_projects|1|1", "machine_folder_projects|2|2"], afterRows.Where(row => row.StartsWith("machine_folder_projects|", StringComparison.Ordinal)));

            var service = NewService(database);
            Assert.Equal(
                [(@"C:\Lavori\Brava\App", "BRV_APP"), (@"C:\Lavori\Brava\Web", "BRV_WEB")],
                (await service.ListLinksAsync(env.Token)).Select(link => (link.Folder, Assert.Single(link.Projects).ProjectName)));
            Assert.Equal("BRV_APP", Assert.Single((await service.CompareAsync(November1, November30, false, 15, null, env.Token)).Lines).ProjectName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Migration_from_version_7_adds_the_title_column_and_the_dismissal_tables_and_leaves_existing_data_untouched()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oroclocco-migrazione-{Guid.NewGuid():N}");
        var path = Database.ResolvePath(Path.Combine(directory, "v7.db"));
        try
        {
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString()))
            {
                await connection.OpenAsync(env.Token);
                foreach (var step in new[] { Schema.CreateVersion1, Schema.MigrateToVersion2, Schema.MigrateToVersion3, Schema.MigrateToVersion4, Schema.MigrateToVersion5, Schema.MigrateToVersion6, Schema.MigrateToVersion7 })
                {
                    await connection.ExecuteAsync(new CommandDefinition(step, cancellationToken: env.Token));
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    PRAGMA user_version = 7;
                    INSERT INTO clients (id, name, personal) VALUES (1, 'ACM', 0);
                    INSERT INTO projects (id, name, client_id) VALUES (1, 'ACM_WEB', 1);
                    INSERT INTO time_entries (id, description, start_at, end_at, project_id, billable)
                        VALUES (1, 'fatturata', '2026-10-03T08:00:00Z', '2026-10-03T09:00:00Z', 1, 1);
                    UPDATE time_entries SET fatturato_il = '2026-10-31', invoice_reference = 'FT 9' WHERE id = 1;
                    INSERT INTO machine_folders (id, folder, folder_key, project_id) VALUES (1, 'C:\Lavori\Acme\Web', 'c:/lavori/acme/web', 1);
                    INSERT INTO machine_folder_projects (folder_id, project_id) VALUES (1, 1);
                    INSERT INTO machine_sessions (session_id, folder, git_branch, script_version, recorded_at)
                        VALUES ('s1', 'C:\Lavori\Acme\Web', 'main', '3', '2026-11-19T10:00:00Z');
                    INSERT INTO machine_intervals (session_id, start_at, end_at) VALUES ('s1', '2026-11-03T08:00:00Z', '2026-11-03T09:00:00Z');
                    """,
                    cancellationToken: env.Token));
            }

            var before = await DumpAsync(path);
            var database = new Database(path);
            await database.InitializeAsync(env.Token);
            var after = await DumpAsync(path);

            Assert.Equal((7, Schema.Version), (before.Version, after.Version));
            var (beforeObjects, beforeRows) = WithoutVersion8(WithoutVersion9(WithoutVersion10(WithoutVersion11(before))));
            var (afterObjects, afterRows) = WithoutVersion8(WithoutVersion9(WithoutVersion10(WithoutVersion11(after))));
            Assert.Equal(beforeObjects, afterObjects);
            Assert.Equal(beforeRows, afterRows);
            Assert.Contains(beforeRows, row => row.Contains("FT 9", StringComparison.Ordinal));
            Assert.Equal(
                ["index|ix_machine_dismissed_days_project", "table|machine_dismissed_days", "table|machine_dismissed_folders"],
                after.Objects.Where(item => item.Contains("machine_dismissed_", StringComparison.Ordinal) && !item.StartsWith("index|sqlite_autoindex", StringComparison.Ordinal))
                    .Select(item => string.Join('|', item.Split('|').Take(2))));
            Assert.Contains("title TEXT", Assert.Single(after.Objects, item => item.StartsWith("table|machine_sessions|", StringComparison.Ordinal)), StringComparison.Ordinal);
            // La sessione esistente ha il titolo vuoto, e nessuna segnalazione è ignorata.
            Assert.Equal(["machine_sessions|s1|C:\\Lavori\\Acme\\Web|main|3|2026-11-19T10:00:00Z|NULL"], after.Rows.Where(row => row.StartsWith("machine_sessions|", StringComparison.Ordinal)));
            Assert.DoesNotContain(after.Rows, row => row.StartsWith("machine_dismissed_", StringComparison.Ordinal));

            var service = NewService(database);
            Assert.True(Assert.Single((await service.CompareAsync(November1, November30, false, 15, null, env.Token)).Lines).Uncovered);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Migration_from_version_8_adds_an_empty_internal_note_that_stays_locked_on_invoiced_entries()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oroclocco-migrazione-{Guid.NewGuid():N}");
        var path = Path.Combine(Database.ResolvePath(Path.Combine(directory, "v8.db")));
        try
        {
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString()))
            {
                await connection.OpenAsync(env.Token);
                foreach (var step in new[] { Schema.CreateVersion1, Schema.MigrateToVersion2, Schema.MigrateToVersion3, Schema.MigrateToVersion4, Schema.MigrateToVersion5, Schema.MigrateToVersion6, Schema.MigrateToVersion7, Schema.MigrateToVersion8 })
                {
                    await connection.ExecuteAsync(new CommandDefinition(step, cancellationToken: env.Token));
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    PRAGMA user_version = 8;
                    INSERT INTO clients (id, name, personal) VALUES (1, 'ACM', 0);
                    INSERT INTO projects (id, name, client_id) VALUES (1, 'ACM_WEB', 1);
                    INSERT INTO time_entries (id, description, start_at, end_at, project_id, billable)
                        VALUES (1, 'aperta', '2026-11-03T08:00:00Z', '2026-11-03T09:00:00Z', 1, 1),
                               (2, 'fatturata', '2026-10-03T08:00:00Z', '2026-10-03T09:00:00Z', 1, 1);
                    UPDATE time_entries SET fatturato_il = '2026-10-31', invoice_reference = 'FT 9' WHERE id = 2;
                    """,
                    cancellationToken: env.Token));
            }

            var before = await DumpAsync(path);
            var database = new Database(path);
            await database.InitializeAsync(env.Token);
            var after = await DumpAsync(path);

            Assert.Equal((8, Schema.Version), (before.Version, after.Version));
            Assert.Equal(WithoutVersion9(WithoutVersion10(WithoutVersion11(before))).Objects, WithoutVersion9(WithoutVersion10(WithoutVersion11(after))).Objects);
            Assert.Equal(before.Rows, WithoutVersion9(WithoutVersion10(WithoutVersion11(after))).Rows);
            Assert.All(after.Rows.Where(row => row.StartsWith("time_entries|", StringComparison.Ordinal)), row => Assert.EndsWith("|", row));

            // Sulla voce fatturata la nota è bloccata come il resto, il riferimento della fattura no.
            await using var check = await database.OpenAsync(env.Token);
            await Assert.ThrowsAsync<SqliteException>(() => check.ExecuteAsync("UPDATE time_entries SET internal_note = 'x' WHERE id = 2"));
            await check.ExecuteAsync("UPDATE time_entries SET invoice_reference = 'FT 10' WHERE id = 2");
            await check.ExecuteAsync("UPDATE time_entries SET internal_note = 'x' WHERE id = 1");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task After_a_derivation_past_machine_hours_go_to_the_group_of_the_old_and_the_new_project()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        var brava = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        var old = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_APP", acme.Id), env.Token);
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Brava\App", old.Id, env.Token);
        await RecordAsync(Session("s1", @"C:\Lavori\Brava\App", ("2026-11-03T08:00:00Z", "2026-11-03T10:00:00Z")));
        await env.AddHourAsync(old.Id, 9);

        var derived = (await env.Catalog.DeriveProjectAsync(old.Id, brava.Id, null, env.Token)).New;
        await RecordAsync(Session("s2", @"C:\Lavori\Brava\App", ("2026-11-05T08:00:00Z", "2026-11-05T09:00:00Z")));

        var lines = (await CompareAsync(November1, November30)).Lines;
        Assert.Equal(
            [("2026-11-03", "ACM_APP + ACM_APP2", 7200L, 3600L, false), ("2026-11-05", "ACM_APP + ACM_APP2", 3600L, 0L, true)],
            lines.Select(line => (line.Date, line.ProjectName!, line.MachineSeconds, line.HumanSeconds, line.Uncovered)));
        Assert.All(lines, line => Assert.Equal([old.Id, derived.Id], line.ProjectIds.Order()));
    }

    [Fact]
    public async Task A_dismissed_uncovered_day_stays_dismissed_after_a_derivation()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        var old = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", acme.Id), env.Token);
        await env.MachineHours.LinkFolderAsync(@"C:\Lavori\Acme\Web", old.Id, env.Token);
        await RecordAsync(Session("s1", @"C:\Lavori\Acme\Web", ("2026-11-03T08:00:00Z", "2026-11-03T10:00:00Z")));
        Assert.True(Assert.Single((await CompareAsync(November1, November30)).Lines).Uncovered);
        await env.MachineHours.DismissDayAsync(new DateOnly(2026, 11, 3), [old.Id], env.Token);

        // Derivazione sotto lo stesso cliente, il caso tipico di un progetto che diventa non fatturabile.
        var derived = (await env.Catalog.DeriveProjectAsync(old.Id, acme.Id, null, env.Token)).New;

        var line = Assert.Single((await CompareAsync(November1, November30)).Lines);
        Assert.Equal([old.Id, derived.Id], line.ProjectIds.Order());
        Assert.Equal((true, false), (line.Dismissed, line.Uncovered));
    }

    [Fact]
    public async Task Migration_from_version_10_adds_the_four_empty_project_columns_and_leaves_existing_data_untouched()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oroclocco-migrazione-{Guid.NewGuid():N}");
        var path = Database.ResolvePath(Path.Combine(directory, "v10.db"));
        try
        {
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString()))
            {
                await connection.OpenAsync(env.Token);
                foreach (var step in new[]
                {
                    Schema.CreateVersion1, Schema.MigrateToVersion2, Schema.MigrateToVersion3, Schema.MigrateToVersion4, Schema.MigrateToVersion5,
                    Schema.MigrateToVersion6, Schema.MigrateToVersion7, Schema.MigrateToVersion8, Schema.MigrateToVersion9, Schema.MigrateToVersion10,
                })
                {
                    await connection.ExecuteAsync(new CommandDefinition(step, cancellationToken: env.Token));
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    PRAGMA user_version = 10;
                    INSERT INTO clients (id, name, personal) VALUES (1, 'ACM', 0);
                    INSERT INTO projects (id, name, client_id, full_name, contact_person) VALUES (1, 'ACM_WEB', 1, 'Negozio Aurora', 'Anna'), (2, 'ACM_MISC', 1, '', '');
                    INSERT INTO time_entries (id, description, start_at, end_at, project_id, billable)
                        VALUES (1, 'aperta', '2026-11-03T08:00:00Z', '2026-11-03T09:00:00Z', 1, 1),
                               (2, 'fatturata', '2026-10-03T08:00:00Z', '2026-10-03T09:00:00Z', 1, 1);
                    UPDATE time_entries SET fatturato_il = '2026-10-31', invoice_reference = 'FT 11' WHERE id = 2;
                    INSERT INTO machine_folders (id, folder, folder_key, project_id) VALUES (1, 'C:\Lavori\Acme\Web', 'c:/lavori/acme/web', 1);
                    INSERT INTO machine_folder_projects (folder_id, project_id) VALUES (1, 1);
                    """,
                    cancellationToken: env.Token));
            }

            var before = await DumpAsync(path);
            var database = new Database(path);
            await database.InitializeAsync(env.Token);
            var after = await DumpAsync(path);

            Assert.Equal((10, Schema.Version), (before.Version, after.Version));
            Assert.Equal(WithoutVersion12(WithoutVersion11(before)).Objects, WithoutVersion12(WithoutVersion11(after)).Objects);
            Assert.Equal(WithoutVersion12(before).Rows, WithoutVersion12(WithoutVersion11(after)).Rows);
            Assert.Contains(before.Rows, row => row.Contains("FT 11", StringComparison.Ordinal));
            var projectsTable = Assert.Single(after.Objects, item => item.StartsWith("table|projects|", StringComparison.Ordinal));
            Assert.All(["phase TEXT", "status_text TEXT NOT NULL DEFAULT ''", "next_step TEXT NOT NULL DEFAULT ''", "status_updated_at TEXT"],
                column => Assert.Contains(column, projectsTable, StringComparison.Ordinal));
            Assert.All(after.Rows.Where(row => row.StartsWith("projects|", StringComparison.Ordinal)), row => Assert.EndsWith("|NULL|||NULL", row));

            // Una fase che non è fra le undici si rifiuta anche scrivendo direttamente sul database.
            await using var check = await database.OpenAsync(env.Token);
            await Assert.ThrowsAsync<SqliteException>(() => check.ExecuteAsync("UPDATE projects SET phase = 'FINITO' WHERE id = 1"));
            await check.ExecuteAsync("UPDATE projects SET phase = 'CLOSED' WHERE id = 1");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    // Toglie da un'immagine del database le aggiunte della versione 12: il testo SQL della tabella work_schedule e lingua e
    // Paese («it» e «IT», i valori di un database già in uso) in fondo alla sua riga, solo se l'immagine è già alla versione 12.
    private static (int Version, List<string> Objects, List<string> Rows) WithoutVersion12((int Version, List<string> Objects, List<string> Rows) dump) =>
        (dump.Version,
         dump.Objects.Where(item => !item.StartsWith("table|work_schedule|", StringComparison.Ordinal)).ToList(),
         dump.Rows
            .Select(row => dump.Version >= 12 && row.StartsWith("work_schedule|", StringComparison.Ordinal) && row.EndsWith("|it|IT", StringComparison.Ordinal)
                ? row[..^"|it|IT".Length]
                : row)
            .ToList());

    // Toglie da un'immagine del database le aggiunte della versione 11: il testo SQL della tabella projects e le quattro
    // colonne in fondo alle righe dei progetti (fase e istante vuoti, riga di stato e prossimo passo vuoti), solo se
    // l'immagine è già alla versione 11 e i valori sono quelli iniziali.
    private static (int Version, List<string> Objects, List<string> Rows) WithoutVersion11((int Version, List<string> Objects, List<string> Rows) dump) =>
        (dump.Version,
         dump.Objects.Where(item => !item.StartsWith("table|projects|", StringComparison.Ordinal)).ToList(),
         dump.Rows
            .Select(row => dump.Version >= 11 && row.StartsWith("projects|", StringComparison.Ordinal) && row.EndsWith("|NULL|||NULL", StringComparison.Ordinal)
                ? row[..^"|NULL|||NULL".Length]
                : row)
            .ToList());

    // Toglie da un'immagine del database l'aggiunta della versione 10: la tabella dell'orario di lavoro e la sua riga.
    private static (int Version, List<string> Objects, List<string> Rows) WithoutVersion10((int Version, List<string> Objects, List<string> Rows) dump) =>
        (dump.Version,
         dump.Objects.Where(item => !item.Contains("work_schedule", StringComparison.Ordinal)).ToList(),
         dump.Rows.Where(row => !row.StartsWith("work_schedule|", StringComparison.Ordinal)).ToList());

    // Toglie da un'immagine del database le aggiunte della versione 9: il testo SQL di time_entries e del trigger delle voci
    // fatturate, e la nota interna, vuota, in fondo alle righe delle voci (solo se l'immagine è già alla versione 9).
    private static (int Version, List<string> Objects, List<string> Rows) WithoutVersion9((int Version, List<string> Objects, List<string> Rows) dump) =>
        (dump.Version,
         dump.Objects
            .Where(item => !item.StartsWith("table|time_entries|", StringComparison.Ordinal) && !item.StartsWith("trigger|time_entries_invoiced_no_update|", StringComparison.Ordinal))
            .ToList(),
         dump.Rows
            .Select(row => dump.Version >= 9 && row.StartsWith("time_entries|", StringComparison.Ordinal) && row.EndsWith('|') ? row[..^1] : row)
            .ToList());

    // Toglie da un'immagine del database le aggiunte della versione 8: le tabelle delle segnalazioni ignorate e la colonna
    // title di machine_sessions (il testo SQL della tabella e il valore, vuoto, in fondo a ogni riga).
    private static (List<string> Objects, List<string> Rows) WithoutVersion8((int Version, List<string> Objects, List<string> Rows) dump) =>
        (dump.Objects
            .Where(item => !item.Contains("machine_dismissed_", StringComparison.Ordinal) && !item.StartsWith("table|machine_sessions|", StringComparison.Ordinal))
            .ToList(),
         dump.Rows
            .Where(row => !row.StartsWith("machine_dismissed_", StringComparison.Ordinal))
            .Select(row => row.StartsWith("machine_sessions|", StringComparison.Ordinal) && row.EndsWith("|NULL", StringComparison.Ordinal) ? row[..^"|NULL".Length] : row)
            .ToList());

    // Versione, oggetti dello schema (tipo, nome, testo SQL) e tutte le righe di tutte le tabelle, come testo ordinato.
    private async Task<(int Version, List<string> Objects, List<string> Rows)> DumpAsync(string path)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await connection.OpenAsync(env.Token);
        var version = await connection.ExecuteScalarAsync<int>(new CommandDefinition("PRAGMA user_version;", cancellationToken: env.Token));
        var objects = (await connection.QueryAsync<(string Type, string Name, string? Sql)>(new CommandDefinition(
            "SELECT type, name, sql FROM sqlite_master ORDER BY type, name", cancellationToken: env.Token)))
            .Select(item => $"{item.Type}|{item.Name}|{item.Sql}")
            .ToList();
        var rows = new List<string>();
        foreach (var table in objects.Where(item => item.StartsWith("table|", StringComparison.Ordinal)).Select(item => item.Split('|')[1]))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\"";
            await using var reader = await command.ExecuteReaderAsync(env.Token);
            while (await reader.ReadAsync(env.Token))
            {
                var values = Enumerable.Range(0, reader.FieldCount).Select(index => reader.IsDBNull(index) ? "NULL" : Convert.ToString(reader.GetValue(index), System.Globalization.CultureInfo.InvariantCulture));
                rows.Add($"{table}|{string.Join('|', values)}");
            }
        }

        rows.Sort(StringComparer.Ordinal);
        return (version, objects, rows);
    }
}
