// Prove del riepilogo delle ore nelle lingue: raggruppamenti con i nomi inglesi e con gli alias italiani di prima, messaggio
// d'errore che elenca i soli nomi inglesi, gruppo «nessuno» distinto da un'etichetta che si chiami come la sua dicitura e
// dicitura nella lingua scelta.

using System.Globalization;
using Oroclocco.Domain;

namespace Oroclocco.Tests;

public sealed class ReportTests : IAsyncLifetime
{
    private static readonly DateOnly November1 = new(2026, 11, 1);
    private static readonly DateOnly November30 = new(2026, 11, 30);

    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private Task<SummaryReport> SummaryAsync(string groupBy) => env.Reports.SummaryAsync(November1, November30, groupBy, null, null, env.Token);

    [Theory]
    [InlineData("client", "cliente")]
    [InlineData("project", "progetto")]
    [InlineData("tag", "etichetta")]
    [InlineData("date", "data")]
    public async Task Italian_grouping_names_give_the_same_summary_with_the_english_name(string english, string italian)
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ALFA"), env.Token);
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_WEB", client.Id), env.Token);
        var tag = await env.Catalog.AddTagAsync("CALL", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", project.Id, TagIds: [tag.Id]), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        await env.AddHourAsync(null, startHour: 11);

        var byEnglish = await SummaryAsync(english);
        var byItalian = await SummaryAsync(italian);

        Assert.Equal((english, english), (byEnglish.GroupBy, byItalian.GroupBy));
        Assert.Equal(byEnglish.Lines, byItalian.Lines);
        Assert.Equal(2, byEnglish.Lines.Sum(line => line.Entries));
    }

    [Fact]
    public async Task Unknown_grouping_lists_only_the_english_names()
    {
        var error = await Assert.ThrowsAsync<DomainRuleException>(() => SummaryAsync("colore"));

        Assert.Contains("client, project, tag, date", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("etichetta", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Entries_without_a_tag_stay_apart_from_a_tag_named_like_the_none_group()
    {
        // L'etichetta si chiama come la dicitura italiana del gruppo «nessuno», ma resta una riga a sé.
        var lookalike = await env.Catalog.AddTagAsync("(nessuno)", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft(TagIds: [lookalike.Id]), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        await env.AddHourAsync(null, startHour: 11);
        await env.AddHourAsync(null, startHour: 14);

        var report = await SummaryAsync("tag");

        Assert.Equal([(2, "(nessuno)"), (1, "(nessuno)")], report.Lines.Select(line => (line.Entries, line.Group)));
    }

    [Fact]
    public async Task None_group_is_named_in_the_chosen_language()
    {
        await env.AddHourAsync(null, startHour: 9);
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            var report = await SummaryAsync("project");

            Assert.Equal("(none)", Assert.Single(report.Lines).Group);
            var error = await Assert.ThrowsAsync<DomainRuleException>(() => env.Reports.SummaryAsync(November30, November1, "project", null, null, env.Token));
            Assert.Equal("The end date cannot precede the start date.", error.Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
