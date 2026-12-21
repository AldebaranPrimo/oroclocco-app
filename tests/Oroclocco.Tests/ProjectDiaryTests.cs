// Prove del diario dei progetti (pagina «Diario» e strumento MCP get_project_diary) e del filtro a più progetti di
// list_entries: voci di più progetti dalla più recente, voci in corso escluse, mese deciso dal giorno locale, stato di ogni
// voce, importi da fatturare arrotondati voce per voce, forfait fuori dall'importo, voci fatturate con data e riferimento,
// filtro di stato e richieste non valide.

using Oroclocco.Domain;
using Oroclocco.Mcp;

namespace Oroclocco.Tests;

public sealed class ProjectDiaryTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    /// <summary>
    /// Cliente a 50 €/h con tre progetti: «A» a ore (eredita la tariffa), «B» a forfait, «C» che non entra mai nel diario.
    /// A: un'ora fatturata a settembre, tre voci da venti minuti a ottobre, mezz'ora la notte del 1° novembre (alle 00:30 ora
    /// italiana, quindi il 31 ottobre in UTC), un'ora non fatturabile il 2 novembre e un timer in corso. B: tre ore
    /// fatturabili il 3 novembre. C: un'ora il 4 novembre.
    /// </summary>
    private async Task<(Project A, Project B, Project C)> SeedAsync()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ACM", HourlyRateCents: 5000), env.Token);
        var a = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_CAL", client.Id), env.Token);
        var b = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_FIX", client.Id, BillingType: BillingTypes.Fixed, FixedAmountCents: 200000), env.Token);
        var c = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_ALTRO", client.Id), env.Token);

        await AddAsync(a.Id, "incontro", "2026-09-10T10:00", "2026-09-10T12:00");
        await env.Billing.MarkInvoicedAsync(a.Id, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 9, 30), "36/2026", true, env.Token);
        foreach (var day in new[] { 5, 6, 7 })
        {
            await AddAsync(a.Id, $"verifica {day}", $"2026-10-0{day}T09:00", $"2026-10-0{day}T09:20");
        }

        await AddAsync(a.Id, "rilascio notturno", "2026-11-01T00:30", "2026-11-01T01:00");
        await AddAsync(a.Id, "lettura dei documenti", "2026-11-02T14:00", "2026-11-02T15:00", billable: false);
        await AddAsync(b.Id, "impaginazione", "2026-11-03T09:00", "2026-11-03T12:00");
        await AddAsync(c.Id, "altro lavoro", "2026-11-04T09:00", "2026-11-04T10:00");
        await env.Entries.StartTimerAsync(new TimeEntryDraft("in corso", a.Id), env.Token);
        return (a, b, c);
    }

    private Task<TimeEntryView> AddAsync(long projectId, string description, string start, string end, bool billable = true) =>
        env.Entries.AddAsync(new TimeEntryDraft(description, projectId, Billable: billable), start, end, env.Token);

    [Fact]
    public async Task Diary_lists_ended_entries_of_the_projects_by_local_month_with_status_and_totals()
    {
        var (a, b, _) = await SeedAsync();

        var diary = await env.Diary.GetAsync([a.Id, b.Id], null, env.Token);

        Assert.Equal([a.Id, b.Id], diary.Projects.Select(project => project.Id));
        Assert.Null(diary.Status);
        Assert.Equal(("2026-09-10", "2026-11-03"), (diary.FirstDate, diary.LastDate));

        // Dalla più recente; né la voce in corso né quella dell'altro progetto. La mezz'ora delle 00:30 del 1° novembre sta
        // a novembre, perché conta il giorno nel fuso dell'utente.
        Assert.Equal(["2026-11", "2026-10", "2026-09"], diary.Months.Select(month => month.Month));
        Assert.Equal(
            ["impaginazione", "lettura dei documenti", "rilascio notturno"],
            diary.Months[0].Entries.Select(line => line.Entry.Description));
        Assert.Equal(
            [DiaryStatuses.ToInvoice, DiaryStatuses.NotBillable, DiaryStatuses.ToInvoice],
            diary.Months[0].Entries.Select(line => line.Status));
        Assert.Equal(["verifica 7", "verifica 6", "verifica 5"], diary.Months[1].Entries.Select(line => line.Entry.Description));

        // Novembre: 3 h di forfait e 30 min a ore da fatturare (solo questi fanno importo), 1 h non fatturabile.
        Assert.Equal(new DiaryTotals(3, 16200, 12600, 25.00m, 10800, 0, 3600), diary.Months[0].Totals);

        // Ottobre: tre voci da venti minuti valgono 16,67 € ciascuna, quindi 50,01 € e non 50,00 €, come nel file per il cliente.
        Assert.Equal(new DiaryTotals(3, 3600, 3600, 50.01m, 0, 0, 0), diary.Months[1].Totals);

        // Settembre: la voce fatturata porta data e riferimento della fattura.
        var invoiced = Assert.Single(diary.Months[2].Entries);
        Assert.Equal(DiaryStatuses.Invoiced, invoiced.Status);
        Assert.Equal(("2026-09-30", "36/2026"), (invoiced.Entry.InvoicedOn, invoiced.Entry.InvoiceReference));
        Assert.Equal(new DiaryTotals(1, 7200, 0, 0m, 0, 7200, 0), diary.Months[2].Totals);

        Assert.Equal(new DiaryTotals(7, 27000, 16200, 75.01m, 10800, 7200, 3600), diary.Totals);
    }

    [Fact]
    public async Task Status_filter_keeps_only_those_entries_in_months_and_totals()
    {
        var (a, b, _) = await SeedAsync();

        var toInvoice = await env.Diary.GetAsync([a.Id, b.Id], DiaryStatuses.ToInvoice, env.Token);
        Assert.Equal(DiaryStatuses.ToInvoice, toInvoice.Status);
        Assert.Equal(["2026-11", "2026-10"], toInvoice.Months.Select(month => month.Month));
        Assert.Equal(new DiaryTotals(5, 16200, 16200, 75.01m, 10800, 0, 0), toInvoice.Totals);
        Assert.Equal(("2026-10-05", "2026-11-03"), (toInvoice.FirstDate, toInvoice.LastDate));

        var invoiced = await env.Diary.GetAsync([a.Id], DiaryStatuses.Invoiced, env.Token);
        Assert.Equal(["2026-09"], invoiced.Months.Select(month => month.Month));
        Assert.Equal(7200, invoiced.Totals.InvoicedSeconds);

        // Un progetto senza voci nello stato chiesto dà un diario vuoto, non un errore.
        var empty = await env.Diary.GetAsync([b.Id], DiaryStatuses.Invoiced, env.Token);
        Assert.Empty(empty.Months);
        Assert.Equal((null, null), (empty.FirstDate, empty.LastDate));
        Assert.Equal(new DiaryTotals(0, 0, 0, 0m, 0, 0, 0), empty.Totals);
    }

    [Fact]
    public async Task Archived_projects_keep_their_diary_and_invalid_requests_are_refused()
    {
        var (a, _, _) = await SeedAsync();
        await env.Catalog.ArchiveProjectAsync(a.Id, true, env.Token);

        var diary = await env.Diary.GetAsync([a.Id], null, env.Token);
        Assert.True(Assert.Single(diary.Projects).Archived);
        Assert.Equal(6, diary.Totals.Entries);

        await Assert.ThrowsAsync<DomainRuleException>(() => env.Diary.GetAsync([], null, env.Token));
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Diary.GetAsync([a.Id, 999_999], null, env.Token));
        var wrongStatus = await Assert.ThrowsAsync<DomainRuleException>(() => env.Diary.GetAsync([a.Id], "da_fatturare", env.Token));
        Assert.Contains("TO_INVOICE", wrongStatus.Message);
    }

    [Fact]
    public async Task Mcp_tools_give_the_diary_and_list_entries_of_several_projects()
    {
        var (a, b, c) = await SeedAsync();

        var diary = await new ProjectDiaryTools(env.Diary).Diary([a.Id, b.Id], DiaryStatuses.ToInvoice, env.Token);
        Assert.Equal(75.01m, diary.Totals.ToInvoiceAmount);

        // list_entries con più progetti: tutte le loro voci, timer in corso compreso, nessuna dell'altro progetto.
        var tools = new TimeEntryTools(env.Entries);
        var page = await tools.List(projectIds: [a.Id, b.Id], cancellationToken: env.Token);
        Assert.Equal(8, page.Total);
        Assert.DoesNotContain(page.Entries, entry => entry.ProjectId == c.Id);
        Assert.Equal("in corso", page.Entries[0].Description);

        // Insieme a projectId valgono entrambi i filtri.
        var both = await tools.List(projectId: b.Id, projectIds: [a.Id, b.Id], cancellationToken: env.Token);
        Assert.Equal(["impaginazione"], both.Entries.Select(entry => entry.Description));
    }
}
