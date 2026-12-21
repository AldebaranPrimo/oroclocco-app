// Fatturazione: quante ore restano da fatturare, marcatura come fatturate con anteprima, rimozione esplicita del segno.
// «Fatturabile» dice che una voce si può fatturare, «fatturato_il» che è già stato fatto. Sono considerate solo le voci
// fatturabili, concluse e assegnate a un progetto. I messaggi d'errore sono nella lingua scelta (ExportTexts).

using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Operazioni sullo stato di fatturazione delle voci; i messaggi d'errore vengono dai testi di esportazione.</summary>
public sealed class BillingService(Database database, TimeConverter time, IStringLocalizer<ExportTexts> texts)
{
    private const string BillableOpen = "e.billable = 1 AND e.end_at IS NOT NULL AND e.fatturato_il IS NULL AND e.project_id IS NOT NULL";
    private const string Seconds = "unixepoch(e.end_at) - unixepoch(e.start_at)";

    /// <summary>Ore da fatturare per progetto, con prima e ultima data; eventualmente di un solo progetto.</summary>
    public async Task<IReadOnlyList<UninvoicedLine>> UninvoicedAsync(long? projectId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<UninvoicedRow>(new CommandDefinition(
            $"""
            SELECT p.id AS project_id, p.name AS project_name, c.name AS client_name, p.contact_person,
                   COUNT(*) AS entries, SUM({Seconds}) AS seconds, MIN(e.start_at) AS first_start, MAX(e.start_at) AS last_start
            FROM time_entries e
            JOIN projects p ON p.id = e.project_id
            LEFT JOIN clients c ON c.id = p.client_id
            WHERE {BillableOpen} AND (@ProjectId IS NULL OR e.project_id = @ProjectId)
            GROUP BY p.id
            ORDER BY p.name
            """,
            new { ProjectId = projectId },
            cancellationToken: cancellationToken));

        return rows.Select(row => new UninvoicedLine(
            row.ProjectId,
            row.ProjectName,
            row.ClientName,
            row.ContactPerson,
            row.Entries,
            row.Seconds,
            Durations.ToHours(row.Seconds),
            time.LocalDate(row.FirstStart),
            time.LocalDate(row.LastStart))).ToList();
    }

    /// <summary>
    /// Segna come fatturate le voci del progetto nel periodo, estremi inclusi. Senza <paramref name="confirm"/> restituisce
    /// solo l'anteprima e non scrive nulla. Se la data di fatturazione manca vale l'ultimo giorno del mese in cui finisce il periodo; il
    /// riferimento della fattura è facoltativo e una stringa vuota equivale a nessun riferimento.
    /// </summary>
    public async Task<InvoiceMarking> MarkInvoicedAsync(
        long projectId, DateOnly from, DateOnly to, DateOnly? invoicedOn, string? invoiceReference, bool confirm, CancellationToken cancellationToken)
    {
        if (to < from)
        {
            throw new DomainRuleException(texts["Error_EndBeforeStart"]);
        }

        var invoiceDate = (invoicedOn ?? new DateOnly(to.Year, to.Month, DateTime.DaysInMonth(to.Year, to.Month))).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var reference = string.IsNullOrWhiteSpace(invoiceReference) ? null : invoiceReference.Trim();

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var projectName = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT name FROM projects WHERE id = @Id", new { Id = projectId }, transaction, cancellationToken: cancellationToken))
            ?? throw new DomainRuleException(texts["Error_UnknownProject", projectId]);

        var scope = new { ProjectId = projectId, From = time.StartOfDay(from), To = time.StartOfDay(to.AddDays(1)), InvoicedOn = invoiceDate, InvoiceReference = reference };
        const string Where = $"{BillableOpen} AND e.project_id = @ProjectId AND e.start_at >= @From AND e.start_at < @To";
        var summary = await connection.QuerySingleAsync<ScopeRow>(new CommandDefinition(
            $"SELECT COUNT(*) AS entries, COALESCE(SUM({Seconds}), 0) AS seconds, MIN(e.start_at) AS first_start, MAX(e.start_at) AS last_start FROM time_entries e WHERE {Where}",
            scope,
            transaction,
            cancellationToken: cancellationToken));

        var written = confirm && summary.Entries > 0;
        if (written)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE time_entries AS e SET fatturato_il = @InvoicedOn, invoice_reference = @InvoiceReference WHERE {Where}", scope, transaction, cancellationToken: cancellationToken));
            await transaction.CommitAsync(cancellationToken);
        }

        return new InvoiceMarking(
            projectId,
            projectName,
            from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            invoiceDate,
            reference,
            summary.Entries,
            summary.Seconds,
            Durations.ToHours(summary.Seconds),
            summary.FirstStart is null ? null : time.LocalDate(summary.FirstStart),
            summary.LastStart is null ? null : time.LocalDate(summary.LastStart),
            written);
    }

    /// <summary>Toglie il segno di fatturato, con data e riferimento, dalle voci indicate; restituisce quante erano davvero fatturate.</summary>
    public async Task<InvoiceCleared> ClearInvoicedAsync(IReadOnlyCollection<long> entryIds, CancellationToken cancellationToken)
    {
        if (entryIds.Count == 0)
        {
            throw new DomainRuleException(texts["Error_NoEntries"]);
        }

        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        var cleared = await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE time_entries SET fatturato_il = NULL, invoice_reference = NULL WHERE fatturato_il IS NOT NULL AND id IN @Ids",
            new { Ids = entryIds.Distinct().ToList() },
            cancellationToken: cancellationToken));
        return new InvoiceCleared(cleared);
    }

    private sealed class UninvoicedRow
    {
        public long ProjectId { get; set; }
        public string ProjectName { get; set; } = "";
        public string? ClientName { get; set; }
        public string ContactPerson { get; set; } = "";
        public int Entries { get; set; }
        public long Seconds { get; set; }
        public string FirstStart { get; set; } = "";
        public string LastStart { get; set; } = "";
    }

    private sealed class ScopeRow
    {
        public int Entries { get; set; }
        public long Seconds { get; set; }
        public string? FirstStart { get; set; }
        public string? LastStart { get; set; }
    }
}
