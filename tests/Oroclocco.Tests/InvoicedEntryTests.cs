// Prove della regola principale del progetto: una voce fatturata non cambia, da nessun percorso, finché non si toglie il segno.
// Il rifiuto del servizio arriva nella lingua scelta; le prove guardano prima di tutto che nulla sia stato scritto.

using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using Oroclocco.Domain;

namespace Oroclocco.Tests;

public sealed class InvoicedEntryTests(TestEnvironment env) : IClassFixture<TestEnvironment>
{
    private async Task<TimeEntryView> InvoicedEntryAsync()
    {
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        var entry = await env.AddHourAsync(project.Id);
        await env.InvoiceNovemberAsync(project.Id, reference: "12/2026");
        return entry;
    }

    [Fact]
    public async Task Reference_alone_can_change_on_an_invoiced_entry()
    {
        var entry = await InvoicedEntryAsync();
        await using var connection = await env.Database.OpenAsync(env.Token);

        await connection.ExecuteAsync("UPDATE time_entries SET invoice_reference = 'altra' WHERE id = @Id", new { entry.Id });

        Assert.Equal("altra", await connection.ExecuteScalarAsync<string>("SELECT invoice_reference FROM time_entries WHERE id = @Id", new { entry.Id }));
    }

    [Fact]
    public async Task Database_refuses_a_reference_without_invoice_date()
    {
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        var entry = await env.AddHourAsync(project.Id);
        await using var connection = await env.Database.OpenAsync(env.Token);

        await Assert.ThrowsAsync<SqliteException>(() => connection.ExecuteAsync(
            "UPDATE time_entries SET invoice_reference = 'x' WHERE id = @Id", new { entry.Id }));
    }

    [Fact]
    public async Task Service_refuses_update_and_delete_of_invoiced_entry()
    {
        var entry = await InvoicedEntryAsync();

        var update = await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Entries.UpdateAsync(entry.Id, new TimeEntryPatch(Description: "altro"), env.Token));
        Assert.Contains("fatturata", update.Message);
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Entries.DeleteAsync(entry.Id, env.Token));

        // L'esito conta più del testo: la voce c'è ancora, identica e sempre fatturata.
        var stored = await StoredAsync(entry.Id);
        Assert.Equal((entry.Description, entry.Start, entry.End, "2026-11-09"), (stored.Description, stored.Start, stored.End, stored.InvoicedOn));
    }

    [Fact]
    public async Task The_refusal_speaks_the_chosen_language_and_still_writes_nothing()
    {
        var entry = await InvoicedEntryAsync();

        // Solo la cultura dei testi cambia, come nelle richieste di un'installazione inglese.
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            var refused = await Assert.ThrowsAsync<DomainRuleException>(() => env.Entries.DeleteAsync(entry.Id, env.Token));
            Assert.Equal(
                $"Entry {entry.Id} was invoiced on 2026-11-09: it cannot be changed or deleted. Remove the invoiced mark first with clear_invoiced.",
                refused.Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }

        Assert.Equal("2026-11-09", (await StoredAsync(entry.Id)).InvoicedOn);
    }

    // La voce come è salvata, letta dall'elenco del servizio.
    private async Task<TimeEntryView> StoredAsync(long id) =>
        (await env.Entries.ListAllAsync(new TimeEntryFilter(), env.Token)).Single(item => item.Id == id);

    [Theory]
    [InlineData("UPDATE time_entries SET description = 'x' WHERE id = @Id")]
    [InlineData("UPDATE time_entries SET internal_note = 'x' WHERE id = @Id")]
    [InlineData("UPDATE time_entries SET start_at = '2026-01-01T00:00:00Z' WHERE id = @Id")]
    [InlineData("UPDATE time_entries SET fatturato_il = '2020-01-01' WHERE id = @Id")]
    [InlineData("UPDATE time_entries SET fatturato_il = NULL WHERE id = @Id AND invoice_reference IS NOT NULL")]
    [InlineData("UPDATE time_entries SET fatturato_il = NULL, description = 'x' WHERE id = @Id")]
    [InlineData("DELETE FROM time_entries WHERE id = @Id")]
    public async Task Database_blocks_direct_writes_on_invoiced_entry(string sql)
    {
        var entry = await InvoicedEntryAsync();
        await using var connection = await env.Database.OpenAsync(env.Token);

        await Assert.ThrowsAsync<SqliteException>(() => connection.ExecuteAsync(sql, new { entry.Id }));
    }

    [Fact]
    public async Task Database_blocks_tag_changes_on_invoiced_entry()
    {
        var tag = await env.Catalog.AddTagAsync("DEV", env.Token);
        var entry = await InvoicedEntryAsync();
        await using var connection = await env.Database.OpenAsync(env.Token);

        await Assert.ThrowsAsync<SqliteException>(() => connection.ExecuteAsync(
            "INSERT INTO time_entry_tags (time_entry_id, tag_id) VALUES (@Id, @TagId)", new { entry.Id, TagId = tag.Id }));
    }

    [Fact]
    public async Task Clearing_the_mark_makes_the_entry_editable_again()
    {
        var entry = await InvoicedEntryAsync();

        var cleared = await env.Billing.ClearInvoicedAsync([entry.Id], env.Token);
        var updated = await env.Entries.UpdateAsync(entry.Id, new TimeEntryPatch(Description: "corretta"), env.Token);

        Assert.Equal(1, cleared.Cleared);
        Assert.Equal("corretta", updated.Description);
        Assert.Null(updated.InvoicedOn);
    }

    [Fact]
    public async Task Tag_used_by_an_invoiced_entry_cannot_be_deleted()
    {
        var tag = await env.Catalog.AddTagAsync("BUG", env.Token);
        var project = await env.AddProjectAsync($"P{Guid.NewGuid():N}");
        await env.Entries.AddAsync(new TimeEntryDraft(ProjectId: project.Id, TagIds: [tag.Id]), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        await env.InvoiceNovemberAsync(project.Id);

        await Assert.ThrowsAsync<DomainRuleException>(() => env.Catalog.DeleteTagAsync(tag.Id, env.Token));
    }
}
