// Rapporti sulle ore: riepilogo raggruppato e dettaglio di un periodo. Contano solo le voci concluse. Il raggruppamento
// si fa qui e non in SQL perché il giorno di una voce dipende dal fuso dell'utente, che SQLite non conosce. I messaggi e
// il nome del gruppo «nessuno» sono nella lingua scelta (ExportTexts); date e numeri in cultura invariante.

using System.Globalization;
using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Calcola i rapporti a partire dalle voci di tempo.</summary>
public sealed class ReportService(TimeEntryService entries, TimeConverter time, IStringLocalizer<ExportTexts> texts)
{
    private const string ByClient = "client";
    private const string ByProject = "project";
    private const string ByTag = "tag";
    private const string ByDate = "date";

    // Raggruppamenti ammessi, con i nomi italiani di prima come alias non documentati, per compatibilità con i chiamanti esistenti.
    private static readonly Dictionary<string, string> Groupings = new(StringComparer.Ordinal)
    {
        [ByClient] = ByClient,
        [ByProject] = ByProject,
        [ByTag] = ByTag,
        [ByDate] = ByDate,
        ["cliente"] = ByClient,
        ["progetto"] = ByProject,
        ["etichetta"] = ByTag,
        ["data"] = ByDate,
    };

    /// <summary>
    /// Riepilogo del periodo, estremi inclusi. <paramref name="groupBy"/> vale client, project, tag o date (accettati anche
    /// cliente, progetto, etichetta, data); il riepilogo restituisce sempre il nome inglese. Le voci senza cliente, progetto
    /// o etichetta formano un gruppo a sé, distinto da un cliente, progetto o etichetta che si chiami come la sua dicitura.
    /// </summary>
    public async Task<SummaryReport> SummaryAsync(
        DateOnly from, DateOnly to, string groupBy, long? projectId, long? clientId, CancellationToken cancellationToken)
    {
        RequireOrdered(from, to);
        if (!Groupings.TryGetValue(groupBy, out var grouping))
        {
            throw new DomainRuleException(texts["Error_InvalidGrouping", groupBy, $"{ByClient}, {ByProject}, {ByTag}, {ByDate}"]);
        }

        // La chiave null è il gruppo «nessuno»: la dicitura si aggiunge solo dopo il raggruppamento.
        Func<TimeEntryView, IEnumerable<string?>> keys = grouping switch
        {
            ByClient => entry => [entry.ClientName],
            ByProject => entry => [entry.ProjectName],
            ByTag => entry => entry.Tags.Count == 0 ? [null] : entry.Tags.Select(tag => (string?)tag.Name),
            _ => entry => [time.LocalDate(DateTimeOffset.Parse(entry.Start, CultureInfo.InvariantCulture))],
        };

        var selected = await entries.ListAllAsync(
            new TimeEntryFilter(from, to, projectId, clientId, OnlyEnded: true), cancellationToken);

        string noGroup = texts["Report_NoGroup"];
        var grouped = selected
            .SelectMany(entry => keys(entry).Select(key => (Key: key, Entry: entry)))
            .GroupBy(item => item.Key)
            .Select(group =>
            {
                var seconds = group.Sum(item => item.Entry.DurationSeconds);
                var billable = group.Where(item => item.Entry.HourlyBillable).Sum(item => item.Entry.DurationSeconds);
                return new SummaryLine(group.Key ?? noGroup, group.Count(), seconds, Durations.ToHours(seconds), billable, Durations.ToHours(billable));
            });
        var lines = grouping == ByDate
            ? grouped.OrderBy(line => line.Group, StringComparer.Ordinal).ToList()
            : grouped.OrderByDescending(line => line.Seconds).ThenBy(line => line.Group, StringComparer.Ordinal).ToList();

        var total = selected.Sum(entry => entry.DurationSeconds);
        var totalBillable = selected.Where(entry => entry.HourlyBillable).Sum(entry => entry.DurationSeconds);
        return new SummaryReport(
            grouping, Format(from), Format(to), selected.Count, total, Durations.ToHours(total), totalBillable, Durations.ToHours(totalBillable), lines);
    }

    /// <summary>Tutte le voci concluse del periodo, estremi inclusi, con il totale.</summary>
    public async Task<DetailReport> DetailAsync(DateOnly from, DateOnly to, long? projectId, long? clientId, CancellationToken cancellationToken)
    {
        RequireOrdered(from, to);
        var selected = await entries.ListAllAsync(
            new TimeEntryFilter(from, to, projectId, clientId, OnlyEnded: true), cancellationToken);
        var total = selected.Sum(entry => entry.DurationSeconds);
        return new DetailReport(Format(from), Format(to), selected.Count, total, Durations.ToHours(total), selected);
    }

    private void RequireOrdered(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw new DomainRuleException(texts["Error_EndBeforeStart"]);
        }
    }

    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
