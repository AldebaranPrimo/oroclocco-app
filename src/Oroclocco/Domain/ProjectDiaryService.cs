// Diario di uno o più progetti, per la pagina «Diario» e lo strumento MCP get_project_diary: tutte le voci concluse dalla più
// recente, divise per mese solare (il giorno di inizio nel fuso dell'utente decide il mese), con lo stato di ogni voce e i
// totali di ogni mese e dell'insieme. Le voci in corso (timer senza fine) restano fuori. Gli importi da fatturare si
// calcolano voce per voce con la stessa regola del file per il cliente (ExportService.Amount) e poi si sommano; le ore
// fatturabili di un progetto a forfait contano fra quelle da fatturare ma non nell'importo, come nel resto del programma.
// I messaggi seguono la lingua scelta (Resources/DomainTexts*.resx).

using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>
/// Stato di una voce nel diario: fatturata (ha la data di fatturazione, qualunque sia il suo fatturabile), da fatturare
/// (fatturabile e non ancora fatturata), non fatturabile.
/// </summary>
public static class DiaryStatuses
{
    public const string ToInvoice = "TO_INVOICE";
    public const string Invoiced = "INVOICED";
    public const string NotBillable = "NOT_BILLABLE";

    /// <summary>Elenco «CODICE (significato)», per i messaggi d'errore e le descrizioni MCP.</summary>
    public const string Description = "TO_INVOICE (da fatturare), INVOICED (fatturata), NOT_BILLABLE (non fatturabile)";

    /// <summary>Stato di una voce dal suo segno di fatturato e dal suo fatturabile.</summary>
    public static string Of(TimeEntryView entry) =>
        entry.InvoicedOn is not null ? Invoiced : entry.Billable ? ToInvoice : NotBillable;
}

/// <summary>
/// Totali di un mese o dell'intero diario, durate in secondi. ToInvoiceSeconds comprende le ore da fatturare dei progetti a
/// forfait, contate anche a parte in ToInvoiceFixedSeconds; ToInvoiceAmount, in euro, le esclude: è la somma degli importi
/// delle voci da fatturare dei progetti a ore, ciascuno arrotondato al centesimo come nel file per il cliente.
/// </summary>
public sealed record DiaryTotals(
    int Entries,
    long Seconds,
    long ToInvoiceSeconds,
    decimal ToInvoiceAmount,
    long ToInvoiceFixedSeconds,
    long InvoicedSeconds,
    long NotBillableSeconds);

/// <summary>Una voce del diario con il suo stato (<see cref="DiaryStatuses"/>).</summary>
public sealed record DiaryEntry(string Status, TimeEntryView Entry);

/// <summary>Un mese solare del diario (Month nella forma AAAA-MM), con i suoi totali e le sue voci dalla più recente.</summary>
public sealed record DiaryMonth(string Month, DiaryTotals Totals, IReadOnlyList<DiaryEntry> Entries);

/// <summary>
/// Diario dei progetti richiesti: i progetti, nell'ordine della richiesta; Status il filtro applicato (null: tutte le voci);
/// FirstDate e LastDate il giorno (AAAA-MM-GG) della voce più vecchia e della più recente fra quelle mostrate, null senza
/// voci; Totals i totali di tutte le voci mostrate; Months i mesi dal più recente.
/// </summary>
public sealed record ProjectDiary(
    IReadOnlyList<Project> Projects,
    string? Status,
    string? FirstDate,
    string? LastDate,
    DiaryTotals Totals,
    IReadOnlyList<DiaryMonth> Months);

/// <summary>Legge il diario di uno o più progetti: voci concluse, stato, mesi e totali. texts dà i messaggi d'errore.</summary>
public sealed class ProjectDiaryService(TimeEntryService entries, CatalogService catalog, IStringLocalizer<DomainTexts> texts)
{
    /// <summary>
    /// Diario completo dei progetti indicati, archiviati compresi, senza limite di voci. Con status si tengono solo le voci
    /// in quello stato, e mesi e totali contano solo quelle. Un progetto inesistente o uno stato sconosciuto sono un errore.
    /// </summary>
    public async Task<ProjectDiary> GetAsync(IReadOnlyCollection<long> projectIds, string? status, CancellationToken cancellationToken)
    {
        var ids = projectIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            throw new DomainRuleException(texts["Projects_Required"]);
        }

        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
        if (status is not (null or DiaryStatuses.ToInvoice or DiaryStatuses.Invoiced or DiaryStatuses.NotBillable))
        {
            throw new DomainRuleException(texts["Diary_InvalidStatus", status]);
        }

        var known = (await catalog.ListProjectsAsync(null, includeArchived: true, cancellationToken)).ToDictionary(project => project.Id);
        var projects = ids
            .Select(id => known.GetValueOrDefault(id) ?? throw new DomainRuleException(texts["Project_NotFound", id]))
            .ToList();

        var lines = (await entries.ListAllAsync(new TimeEntryFilter(OnlyEnded: true, ProjectIds: ids), cancellationToken))
            .Select(entry => new DiaryEntry(DiaryStatuses.Of(entry), entry))
            .Where(line => status is null || line.Status == status)
            .ToList();

        // Le voci arrivano dalla più recente: i mesi, raggruppati nell'ordine d'arrivo, vanno anch'essi dal più recente.
        var months = lines
            .GroupBy(line => line.Entry.Start[..7])
            .Select(month => new DiaryMonth(month.Key, Sum(month.ToList(), known), month.ToList()))
            .ToList();

        return new ProjectDiary(
            projects,
            status,
            lines.Count == 0 ? null : lines[^1].Entry.Start[..10],
            lines.Count == 0 ? null : lines[0].Entry.Start[..10],
            Sum(lines, known),
            months);
    }

    private static DiaryTotals Sum(IReadOnlyList<DiaryEntry> lines, IReadOnlyDictionary<long, Project> projects)
    {
        var toInvoice = lines.Where(line => line.Status == DiaryStatuses.ToInvoice).ToList();
        return new DiaryTotals(
            lines.Count,
            lines.Sum(line => line.Entry.DurationSeconds),
            toInvoice.Sum(line => line.Entry.DurationSeconds),
            toInvoice.Where(line => !IsFixed(line, projects))
                .Sum(line => ExportService.Amount(line.Entry.DurationSeconds, projects[line.Entry.ProjectId!.Value].EffectiveHourlyRateCents)),
            toInvoice.Where(line => IsFixed(line, projects)).Sum(line => line.Entry.DurationSeconds),
            lines.Where(line => line.Status == DiaryStatuses.Invoiced).Sum(line => line.Entry.DurationSeconds),
            lines.Where(line => line.Status == DiaryStatuses.NotBillable).Sum(line => line.Entry.DurationSeconds));
    }

    private static bool IsFixed(DiaryEntry line, IReadOnlyDictionary<long, Project> projects) =>
        projects[line.Entry.ProjectId!.Value].BillingType == BillingTypes.Fixed;
}
