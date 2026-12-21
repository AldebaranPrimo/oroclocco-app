// Prove di voci, timer, fuso orario e riferimenti fra voce, progetto e attività, e dei messaggi nella lingua scelta.

using System.Globalization;
using Oroclocco.Domain;

namespace Oroclocco.Tests;

public sealed class TimeEntryTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    [Fact]
    public async Task Time_without_offset_is_read_in_the_user_zone()
    {
        var entry = await env.Entries.AddAsync(new TimeEntryDraft("orario"), "2026-07-01T09:00", "2026-07-01T10:30", env.Token);

        Assert.Equal("2026-07-01T09:00:00+02:00", entry.Start);
        Assert.Equal(5400, entry.DurationSeconds);
        Assert.Equal(1.5m, entry.Hours);
    }

    [Fact]
    public async Task Time_with_offset_keeps_the_instant()
    {
        var entry = await env.Entries.AddAsync(new TimeEntryDraft(), "2026-11-03T08:00:00Z", "2026-11-03T09:00:00Z", env.Token);

        Assert.Equal("2026-11-03T09:00:00+01:00", entry.Start);
    }

    [Theory]
    [InlineData("2026-10-25T02:30")] // ora doppia
    [InlineData("2026-03-29T02:30")] // ora inesistente
    [InlineData("09/11/2026 10:00")] // formato ambiguo
    public async Task Unsafe_times_are_refused(string start)
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Entries.AddAsync(new TimeEntryDraft(), start, "2026-12-01T10:00", env.Token));
    }

    [Fact]
    public async Task End_before_start_is_refused()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Entries.AddAsync(new TimeEntryDraft(), "2026-11-03T10:00", "2026-11-03T09:00", env.Token));
    }

    [Fact]
    public async Task Entry_inherits_billable_from_its_project()
    {
        var billableProject = await env.AddProjectAsync("A");
        var internalProject = await env.Catalog.AddProjectAsync(new ProjectDraft("B", Billable: false), env.Token);

        Assert.True((await env.AddHourAsync(billableProject.Id)).Billable);
        Assert.False((await env.AddHourAsync(internalProject.Id)).Billable);
        Assert.False((await env.AddHourAsync(null)).Billable);
    }

    [Fact]
    public async Task Entry_on_a_personal_client_project_is_not_billable_unless_requested()
    {
        var personal = await env.Catalog.AddClientAsync(new ClientDraft("MIO", Personal: true), env.Token);
        var work = await env.Catalog.AddClientAsync(new ClientDraft("ACM"), env.Token);
        var home = await env.Catalog.AddProjectAsync(new ProjectDraft("MIO_HOME", personal.Id), env.Token);
        var site = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", work.Id), env.Token);

        var homeEntry = await env.AddHourAsync(home.Id, startHour: 9);
        Assert.Equal((false, true), (homeEntry.Billable, homeEntry.ClientPersonal));
        Assert.True((await env.AddHourAsync(home.Id, startHour: 10, billable: true)).Billable);
        var siteEntry = await env.AddHourAsync(site.Id, startHour: 11);
        Assert.Equal((true, false), (siteEntry.Billable, siteEntry.ClientPersonal));
        Assert.False((await env.AddHourAsync(null, startHour: 12)).ClientPersonal);

        var timer = await env.Entries.StartTimerAsync(new TimeEntryDraft(ProjectId: home.Id), env.Token);
        Assert.Equal((false, true), (timer.Started.Billable, timer.Started.ClientPersonal));

        // Il segno messo dopo cambia solo le voci nuove: quella già registrata resta fatturabile.
        await env.Catalog.UpdateClientAsync(work.Id, new ClientPatch(Personal: true), env.Token);
        var entries = (await env.Entries.ListAllAsync(new TimeEntryFilter(ProjectId: site.Id), env.Token)).ToList();
        Assert.Equal((true, true), (Assert.Single(entries).Billable, entries[0].ClientPersonal));
        Assert.False((await env.AddHourAsync(site.Id, startHour: 14)).Billable);
    }

    [Fact]
    public async Task Task_must_belong_to_the_entry_project()
    {
        var first = await env.AddProjectAsync("A");
        var second = await env.AddProjectAsync("B");
        var task = await env.Catalog.AddTaskAsync("DEV", first.Id, null, env.Token);

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Entries.AddAsync(new TimeEntryDraft(ProjectId: second.Id, TaskId: task.Id), "2026-11-03T09:00", "2026-11-03T10:00", env.Token));
    }

    [Fact]
    public async Task Changing_project_clears_the_task_and_tags_are_replaced()
    {
        var first = await env.AddProjectAsync("A");
        var second = await env.AddProjectAsync("B");
        var task = await env.Catalog.AddTaskAsync("DEV", first.Id, null, env.Token);
        var oldTag = await env.Catalog.AddTagAsync("OLD", env.Token);
        var newTag = await env.Catalog.AddTagAsync("NEW", env.Token);
        var entry = await env.Entries.AddAsync(
            new TimeEntryDraft(ProjectId: first.Id, TaskId: task.Id, TagIds: [oldTag.Id]), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);

        var updated = await env.Entries.UpdateAsync(entry.Id, new TimeEntryPatch(ProjectId: second.Id, TagIds: [newTag.Id]), env.Token);

        Assert.Equal(second.Id, updated.ProjectId);
        Assert.Null(updated.TaskId);
        Assert.Equal("NEW", Assert.Single(updated.Tags).Name);
    }

    [Fact]
    public async Task Update_leaves_absent_fields_alone()
    {
        var project = await env.AddProjectAsync();
        var entry = await env.AddHourAsync(project.Id);

        var updated = await env.Entries.UpdateAsync(entry.Id, new TimeEntryPatch(Description: "nuova"), env.Token);

        Assert.Equal("nuova", updated.Description);
        Assert.Equal(entry.Start, updated.Start);
        Assert.Equal(entry.End, updated.End);
        Assert.Equal(project.Id, updated.ProjectId);
    }

    [Fact]
    public async Task Internal_note_is_kept_by_other_changes_and_cleared_with_an_empty_text()
    {
        var entry = await env.Entries.AddAsync(
            new TimeEntryDraft("analisi", InternalNote: "chiesto da Anna al telefono"), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        Assert.Equal("chiesto da Anna al telefono", entry.InternalNote);

        var other = await env.Entries.UpdateAsync(entry.Id, new TimeEntryPatch(Description: "analisi e sviluppo"), env.Token);
        Assert.Equal("chiesto da Anna al telefono", other.InternalNote);

        var cleared = await env.Entries.UpdateAsync(entry.Id, new TimeEntryPatch(InternalNote: ""), env.Token);
        Assert.Equal("", cleared.InternalNote);
        Assert.Equal("analisi e sviluppo", cleared.Description);

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Entries.UpdateAsync(entry.Id, new TimeEntryPatch(InternalNote: new string('x', 3001)), env.Token));
    }

    [Fact]
    public async Task Starting_a_timer_stops_the_running_one()
    {
        var first = await env.Entries.StartTimerAsync(new TimeEntryDraft("primo"), env.Token);
        env.Clock.Now = env.Clock.Now.AddMinutes(30);

        var second = await env.Entries.StartTimerAsync(new TimeEntryDraft("secondo"), env.Token);
        var status = await env.Entries.GetTimerAsync(env.Token);

        Assert.True(first.Started.Running);
        Assert.Equal(first.Started.Id, second.Stopped!.Id);
        Assert.Equal(1800, second.Stopped.DurationSeconds);
        Assert.Equal(second.Started.Id, status.Entry!.Id);
    }

    [Fact]
    public async Task Stopping_without_a_timer_is_refused()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Entries.StopTimerAsync(env.Token));
        Assert.False((await env.Entries.GetTimerAsync(env.Token)).Running);
    }

    [Fact]
    public async Task Messages_follow_the_text_culture_while_dates_stay_invariant()
    {
        var italian = await Assert.ThrowsAsync<DomainRuleException>(() => env.Entries.StopTimerAsync(env.Token));
        Assert.Equal("Nessun timer in corso.", italian.Message);

        // Solo la cultura dei testi cambia, come nelle richieste di un'installazione inglese; formati e letture restano invarianti.
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            var english = await Assert.ThrowsAsync<DomainRuleException>(() => env.Entries.StopTimerAsync(env.Token));
            Assert.Equal("No timer is running.", english.Message);
            var date = Assert.Throws<DomainRuleException>(() => TimeConverter.ParseDate("09/11/2026"));
            Assert.Equal("Invalid date: «09/11/2026». Expected format: 2026-11-09.", date.Message);
            var entry = await env.Entries.AddAsync(new TimeEntryDraft("inglese"), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
            Assert.Equal("2026-11-03T09:00:00+01:00", entry.Start);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task List_pages_and_reports_the_total()
    {
        for (var hour = 8; hour < 13; hour++)
        {
            await env.AddHourAsync(null, startHour: hour);
        }

        var page = await env.Entries.ListAsync(new TimeEntryFilter(), limit: 2, offset: 1, env.Token);

        Assert.Equal(5, page.Total);
        Assert.Equal(2, page.Entries.Count);
        Assert.StartsWith("2026-11-03T11:00", page.Entries[0].Start);
    }

    [Fact]
    public async Task Date_filter_uses_the_local_day()
    {
        // Le 23:30 UTC del 31 ottobre sono già il 1° novembre a Roma.
        await env.Entries.AddAsync(new TimeEntryDraft("notte"), "2026-10-31T23:30:00Z", "2026-11-01T00:30:00Z", env.Token);

        var october = await env.Entries.ListAsync(new TimeEntryFilter(new DateOnly(2026, 10, 31), new DateOnly(2026, 10, 31)), 10, 0, env.Token);
        var november = await env.Entries.ListAsync(new TimeEntryFilter(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1)), 10, 0, env.Token);

        Assert.Empty(october.Entries);
        Assert.Single(november.Entries);
    }
}
