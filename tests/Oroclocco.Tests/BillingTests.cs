// Prove della fatturazione: cosa conta come da fatturare e l'anteprima che non scrive.

using Oroclocco.Domain;

namespace Oroclocco.Tests;

public sealed class BillingTests(TestEnvironment env) : IClassFixture<TestEnvironment>
{
    [Fact]
    public async Task Uninvoiced_counts_only_billable_ended_open_entries()
    {
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        await env.AddHourAsync(project.Id, startHour: 9);
        await env.AddHourAsync(project.Id, startHour: 11);
        await env.AddHourAsync(project.Id, startHour: 14, billable: false);

        var line = Assert.Single(await env.Billing.UninvoicedAsync(project.Id, env.Token));

        Assert.Equal(2, line.Entries);
        Assert.Equal(7200, line.Seconds);
        Assert.Equal(2m, line.Hours);
        Assert.Equal("2026-11-03", line.FirstDate);
        Assert.Equal("2026-11-03", line.LastDate);
    }

    [Fact]
    public async Task Preview_does_not_write_and_confirm_does()
    {
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        var entry = await env.AddHourAsync(project.Id);

        var preview = await env.InvoiceNovemberAsync(project.Id, confirm: false);
        var stillOpen = await env.Entries.ListAsync(new TimeEntryFilter(ProjectId: project.Id, Invoiced: false), 10, 0, env.Token);

        Assert.False(preview.Written);
        Assert.Equal(1, preview.Entries);
        Assert.Equal(entry.Id, Assert.Single(stillOpen.Entries).Id);

        var written = await env.InvoiceNovemberAsync(project.Id);
        var invoiced = await env.Entries.ListAsync(new TimeEntryFilter(ProjectId: project.Id, Invoiced: true), 10, 0, env.Token);

        Assert.True(written.Written);
        Assert.Equal("2026-11-09", Assert.Single(invoiced.Entries).InvoicedOn);
        Assert.Empty(await env.Billing.UninvoicedAsync(project.Id, env.Token));
    }

    [Fact]
    public async Task Marking_respects_the_period_and_defaults_to_the_end_of_its_month()
    {
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        await env.Entries.AddAsync(new TimeEntryDraft(ProjectId: project.Id), "2026-10-31T09:00", "2026-10-31T10:00", env.Token);
        await env.AddHourAsync(project.Id);

        var result = await env.Billing.MarkInvoicedAsync(project.Id, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 15), null, null, true, env.Token);

        // Le ore di novembre si chiudono al 30 novembre, in qualunque giorno si segnino.
        Assert.Equal(1, result.Entries);
        Assert.Equal("2026-11-30", result.InvoicedOn);
        Assert.Equal(1, Assert.Single(await env.Billing.UninvoicedAsync(project.Id, env.Token)).Entries);
    }

    [Fact]
    public async Task Reference_is_saved_with_the_mark_and_cleared_with_it()
    {
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        var entry = await env.AddHourAsync(project.Id);

        var preview = await env.InvoiceNovemberAsync(project.Id, confirm: false, reference: " 12/2026 ");
        var afterPreview = await env.Entries.ListAsync(new TimeEntryFilter(ProjectId: project.Id), 10, 0, env.Token);
        Assert.Equal("12/2026", preview.InvoiceReference);
        Assert.Null(Assert.Single(afterPreview.Entries).InvoiceReference);

        await env.InvoiceNovemberAsync(project.Id, reference: " 12/2026 ");
        var invoiced = Assert.Single((await env.Entries.ListAsync(new TimeEntryFilter(ProjectId: project.Id), 10, 0, env.Token)).Entries);
        Assert.Equal("12/2026", invoiced.InvoiceReference);

        await env.Billing.ClearInvoicedAsync([entry.Id], env.Token);
        var cleared = Assert.Single((await env.Entries.ListAsync(new TimeEntryFilter(ProjectId: project.Id), 10, 0, env.Token)).Entries);
        Assert.Null(cleared.InvoicedOn);
        Assert.Null(cleared.InvoiceReference);
    }

    [Fact]
    public async Task Blank_reference_counts_as_none()
    {
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        await env.AddHourAsync(project.Id);

        var result = await env.InvoiceNovemberAsync(project.Id, reference: "   ");

        Assert.True(result.Written);
        Assert.Null(result.InvoiceReference);
    }

    [Fact]
    public async Task Marking_an_unknown_project_is_refused()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => env.InvoiceNovemberAsync(999_999));
    }
}
