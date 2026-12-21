// Esportazione delle ore per il cliente. Di norma non cambia nulla ed è ripetibile a piacere; «per fattura» invece segna come
// fatturate esattamente le voci finite nel file, nella stessa transazione, dopo un'anteprima da confermare. Il file ha una
// riga per voce; l'anteprima per cliente e progetto (tabella e grafico dei giorni della pagina) e l'elenco delle fatture
// emesse usano le stesse righe e importi del file. Testi, avvisi e nomi dei file sono nella lingua scelta (ExportTexts).

using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>
/// Richiesta di esportazione, la stessa per anteprima, file e fattura; il periodo è facoltativo per chi fattura a progetto.
/// ProjectIds vuoto o assente vale tutti i progetti, e il valore 0 indica le voci senza progetto. Billable vale billable,
/// non_billable o all (predefinito: billable per una fattura, all per una prova). Invoiced vale uninvoiced (predefinito),
/// invoiced o all. I valori italiani di prima (fatturabili, non_fatturabili, tutte, da_fatturare, fatturate) restano
/// accettati. InvoiceDate e InvoiceReferenceFilter ritrovano una fattura passata: il filtro sul
/// riferimento assente vale qualunque riferimento, vuoto vale le sole voci senza riferimento, altrimenti il riferimento esatto.
/// Il file ha una riga per voce. IncludeTags aggiunge al file la colonna delle etichette di ogni voce; non cambia né le voci
/// né le righe. TagIds tiene le voci con almeno una delle etichette indicate; Text le voci la cui descrizione contiene il
/// testo, senza distinguere maiuscole e minuscole delle lettere non accentate. IncludeDates aggiunge al file la colonna
/// «Data», con il giorno di ogni voce, prima della descrizione; non cambia né le voci né le righe.
/// </summary>
public sealed record ExportRequest(
    long? ClientId = null,
    IReadOnlyCollection<long>? ProjectIds = null,
    string? Billable = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Invoiced = null,
    DateOnly? InvoiceDate = null,
    string? InvoiceReferenceFilter = null,
    bool ForInvoice = false,
    DateOnly? InvoicedOn = null,
    string? InvoiceReference = null,
    bool Confirm = false,
    bool IncludeTags = false,
    IReadOnlyCollection<long>? TagIds = null,
    string? Text = null,
    bool IncludeDates = false);

/// <summary>
/// Riepilogo di un progetto esportato. FixedLabel è la dicitura del forfait, vuota per un progetto a ore; un forfait ha
/// importo zero, perché il suo importo è solo un'informazione e resta fuori dai totali.
/// </summary>
public sealed record ExportProjectSummary(string Title, string ContactPerson, long Seconds, decimal Hours, decimal Amount, string FixedLabel = "");

/// <summary>
/// Esito: BillableFilter è il filtro applicato, sempre con il nome inglese (billable, non_billable o all).
/// FilePath e FileName sono assenti nell'anteprima di una fattura o se non ci sono voci; Marked dice se le voci sono
/// state segnate come fatturate; Warnings elenca i dati mancanti che peggiorano il file, come una persona di riferimento non
/// indicata. Content è il file stesso, per chi lo scarica dal browser, e resta fuori dalle risposte JSON, MCP compreso.
/// </summary>
public sealed record ExportResult(
    string? FilePath,
    int Entries,
    long Seconds,
    decimal Hours,
    decimal Amount,
    string? FirstDate,
    string? LastDate,
    string BillableFilter,
    bool ForInvoice,
    bool Marked,
    string? InvoicedOn,
    string? InvoiceReference,
    IReadOnlyList<ExportProjectSummary> Projects,
    IReadOnlyList<string> Warnings,
    string? FileName = null,
    [property: JsonIgnore] byte[]? Content = null);

/// <summary>
/// Anteprima dell'esportazione per cliente e progetto, con gli stessi totali del file; non scrive nulla. BillableSeconds
/// sono le sole ore delle voci fatturabili, forfait compresi, per i totali sopra il grafico dei giorni.
/// </summary>
public sealed record ExportPreview(
    int Entries,
    long Seconds,
    decimal Hours,
    long BillableSeconds,
    decimal Amount,
    string? FirstDate,
    string? LastDate,
    IReadOnlyList<ExportClientGroup> Clients,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Progetti di un cliente nell'anteprima; ClientId e ClientName sono assenti per i progetti senza cliente e le voci senza
/// progetto, e in quel caso, come quando non è indicata, ClientFullName è vuota.
/// </summary>
public sealed record ExportClientGroup(
    long? ClientId, string? ClientName, string ClientFullName, long Seconds, decimal Amount, IReadOnlyList<ExportProjectPreview> Projects);

/// <summary>
/// Progetto nell'anteprima, con le righe del file. ProjectId vale 0 per le voci senza progetto, che non hanno mai segnalazioni.
/// HourlyRateCents è la tariffa che vale (propria del progetto o, con RateInherited, del cliente), null per un forfait.
/// BillingType vale HOURLY o FIXED; per un forfait FixedLabel ne porta la dicitura e FixedAmount l'importo in euro, mentre
/// Amount e gli importi delle righe valgono zero, perché il forfait resta fuori dai totali. MissingRate segnala ore
/// fatturabili di un progetto a ore senza tariffa, quindi con importo a zero. Color è il colore che vale per il progetto e
/// ClientColor quello che vale per il cliente, come in Project; le voci senza progetto hanno il grigio neutro per entrambi.
/// BillableSeconds sono le ore delle sole voci fatturabili: zero vuol dire che il progetto, qui, non ha nulla da fatturare.
/// </summary>
public sealed record ExportProjectPreview(
    long ProjectId,
    string Name,
    string FullName,
    string Title,
    string Color,
    string ClientColor,
    string ContactPerson,
    int Entries,
    long Seconds,
    long BillableSeconds,
    long? HourlyRateCents,
    bool RateInherited,
    string BillingType,
    string FixedLabel,
    decimal? FixedAmount,
    decimal Amount,
    bool MissingFullName,
    bool MissingContactPerson,
    bool MissingRate,
    IReadOnlyList<ExportDescriptionLine> Lines);

/// <summary>
/// Fattura emessa: voci fatturate nella stessa data, con lo stesso riferimento e dello stesso cliente. Projects e ProjectIds
/// hanno lo stesso ordine (0 per le voci senza progetto) e bastano, con data e riferimento, a riscaricare il file.
/// ClientFullName è vuota se il cliente non ce l'ha o se manca il cliente.
/// </summary>
public sealed record InvoiceGroup(
    string InvoicedOn,
    string? Reference,
    long? ClientId,
    string? ClientName,
    string ClientFullName,
    IReadOnlyList<string> Projects,
    IReadOnlyList<long> ProjectIds,
    int Entries,
    long Seconds,
    decimal Hours,
    decimal Amount,
    IReadOnlyList<long> EntryIds);

/// <summary>Esito dell'aggiunta di un riferimento di fattura.</summary>
public sealed record InvoiceReferenceSet(int Updated, int SkippedWithOtherReference);

/// <summary>Esito del riferimento di fattura scritto su voci indicate una per una.</summary>
public sealed record InvoiceReferenceUpdated(int Updated);

/// <summary>
/// Seleziona le voci, genera il file e, se richiesto, le segna come fatturate. I testi (file, avvisi, messaggi d'errore)
/// seguono la lingua dell'interfaccia del momento, letta attraverso i testi di esportazione (ExportTexts).
/// </summary>
public sealed class ExportService(
    Database database, TimeConverter time, TimeProvider clock, string exportDirectory, IStringLocalizer<ExportTexts> texts)
{
    private const string BillableOnly = "billable";
    private const string NonBillableOnly = "non_billable";
    private const string AllEntries = "all";
    private const string UninvoicedOnly = "uninvoiced";
    private const string InvoicedOnly = "invoiced";

    // Valori ammessi dei filtri, con i nomi italiani di prima come alias non documentati, per compatibilità con i
    // chiamanti esistenti (script, client MCP, pagine già aperte). Ogni alias porta al nome inglese, l'unico usato dopo.
    private static readonly Dictionary<string, string> BillableValues = new(StringComparer.Ordinal)
    {
        [BillableOnly] = BillableOnly,
        [NonBillableOnly] = NonBillableOnly,
        [AllEntries] = AllEntries,
        ["fatturabili"] = BillableOnly,
        ["non_fatturabili"] = NonBillableOnly,
        ["tutte"] = AllEntries,
    };

    private static readonly Dictionary<string, string> InvoicedValues = new(StringComparer.Ordinal)
    {
        [UninvoicedOnly] = UninvoicedOnly,
        [InvoicedOnly] = InvoicedOnly,
        [AllEntries] = AllEntries,
        ["da_fatturare"] = UninvoicedOnly,
        ["fatturate"] = InvoicedOnly,
        ["tutte"] = AllEntries,
    };

    // Nome mostrato per le voci senza progetto; la loro identità resta project_id NULL (0 nelle richieste), mai il nome.
    private string NoProject => texts["NoProject"];

    /// <summary>
    /// Esegue l'esportazione secondo la richiesta. Una fattura senza conferma resta un'anteprima senza file. Ogni testo
    /// della risposta si prepara prima di segnare le voci: un errore di traduzione o di formato non può lasciare voci
    /// fatturate con una risposta d'errore.
    /// </summary>
    public async Task<ExportResult> ExportAsync(ExportRequest request, CancellationToken cancellationToken)
    {
        var (billable, invoiced) = Filters(request);
        var reference = string.IsNullOrWhiteSpace(request.InvoiceReference) ? null : request.InvoiceReference.Trim();

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var rows = await LoadRowsAsync(connection, transaction, request, billable, invoiced, cancellationToken);
        var blocks = BuildGroups(rows, request.IncludeTags).Select(group => group.Block).ToList();
        var seconds = blocks.Sum(block => block.Seconds);
        var amount = blocks.Sum(block => block.Amount);
        var (firstDate, lastDate) = DateRange(rows);
        var warnings = BuildWarnings(rows);

        // Senza una data indicata la fattura si chiude all'ultimo giorno del mese dell'ultima voce esportata.
        var invoiceDate = request.ForInvoice
            ? request.InvoicedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                ?? TimeConverter.EndOfMonth(lastDate ?? time.LocalDate(clock.GetUtcNow()))
            : null;
        var summaries = blocks
            .Select(block => new ExportProjectSummary(block.Title, block.ContactPerson, block.Seconds, Durations.ToHours(block.Seconds), block.Amount, block.FixedLabel ?? ""))
            .ToList();

        string? filePath = null;
        byte[]? content = null;
        var marked = false;
        if (rows.Count > 0 && (!request.ForInvoice || request.Confirm))
        {
            // File e nome si costruiscono prima di toccare le voci, con tutti i testi della lingua scelta.
            content = ExportWorkbook.Build(texts, blocks, firstDate!, lastDate!, request.IncludeTags, request.IncludeDates);
            var path = FilePath(rows, request, firstDate!, lastDate!);
            if (request.ForInvoice)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE time_entries SET fatturato_il = @InvoicedOn, invoice_reference = @Reference WHERE id IN @Ids",
                    new { InvoicedOn = invoiceDate, Reference = reference, Ids = rows.Select(row => row.Id).ToList() },
                    transaction,
                    cancellationToken: cancellationToken));
                marked = true;
            }

            // Il file si scrive prima del commit: se il disco non lo accetta, nessuna voce risulta fatturata.
            Directory.CreateDirectory(exportDirectory);
            await File.WriteAllBytesAsync(path, content, cancellationToken);
            filePath = path;
            await transaction.CommitAsync(cancellationToken);
        }

        return new ExportResult(
            filePath,
            rows.Count,
            seconds,
            Durations.ToHours(seconds),
            amount,
            firstDate,
            lastDate,
            billable,
            request.ForInvoice,
            marked,
            invoiceDate,
            reference,
            summaries,
            warnings,
            filePath is null ? null : Path.GetFileName(filePath),
            content);
    }

    /// <summary>
    /// Anteprima per cliente e progetto con le stesse voci, righe e importi del file che la stessa richiesta produrrebbe.
    /// Legge soltanto: nessun file e nessuna voce segnata, qualunque cosa dica la richiesta.
    /// </summary>
    public async Task<ExportPreview> PreviewAsync(ExportRequest request, CancellationToken cancellationToken)
    {
        var (billable, invoiced) = Filters(request);

        await using var connection = await database.OpenAsync(cancellationToken);
        var rows = await LoadRowsAsync(connection, null, request, billable, invoiced, cancellationToken);
        var groups = BuildGroups(rows, request.IncludeTags);
        var clients = groups
            .GroupBy(group => group.First.ClientId)
            .Select(client => new ExportClientGroup(
                client.Key,
                client.First().First.ClientName,
                client.First().First.ClientFullName ?? "",
                client.Sum(group => group.Block.Seconds),
                client.Sum(group => group.Block.Amount),
                client.Select(ToPreview).ToList()))
            .OrderBy(client => client.ClientId is null)
            .ThenBy(client => client.ClientName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var seconds = groups.Sum(group => group.Block.Seconds);
        var (firstDate, lastDate) = DateRange(rows);

        return new ExportPreview(
            rows.Count,
            seconds,
            Durations.ToHours(seconds),
            BillableSeconds(rows),
            groups.Sum(group => group.Block.Amount),
            firstDate,
            lastDate,
            clients,
            BuildWarnings(rows));
    }

    /// <summary>
    /// Fatture emesse: tutte le voci fatturate, raggruppate per data di fatturazione, riferimento e cliente del progetto, dalla
    /// data più recente. Ore e importi si calcolano come nel file.
    /// </summary>
    public async Task<IReadOnlyList<InvoiceGroup>> ListInvoicesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var rows = await LoadRowsAsync(connection, null, new ExportRequest(), AllEntries, InvoicedOnly, cancellationToken);
        return rows
            .GroupBy(row => (row.FatturatoIl, row.InvoiceReference, row.ClientId))
            .Select(invoice =>
            {
                var groups = BuildGroups(invoice.ToList(), includeTags: false);
                var seconds = groups.Sum(group => group.Block.Seconds);
                return new InvoiceGroup(
                    invoice.Key.FatturatoIl!,
                    invoice.Key.InvoiceReference,
                    invoice.Key.ClientId,
                    invoice.First().ClientName,
                    invoice.First().ClientFullName ?? "",
                    // Il cliente è già un campo della fattura: qui basta il nome del progetto, senza ripeterlo.
                    groups.Select(group => string.IsNullOrWhiteSpace(group.First.FullName) ? group.First.ProjectName ?? NoProject : group.First.FullName).ToList(),
                    groups.Select(group => group.First.ProjectId ?? 0).ToList(),
                    invoice.Count(),
                    seconds,
                    Durations.ToHours(seconds),
                    groups.Sum(group => group.Block.Amount),
                    invoice.Select(row => row.Id).Order().ToList());
            })
            .OrderByDescending(invoice => invoice.InvoicedOn, StringComparer.Ordinal)
            .ThenBy(invoice => invoice.ClientName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(invoice => invoice.Reference, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Aggiunge il riferimento alle voci fatturate in una certa data, eventualmente di un cliente o progetto. Un riferimento
    /// già presente e diverso resta com'è, salvo richiesta esplicita di sostituirlo.
    /// </summary>
    public async Task<InvoiceReferenceSet> SetInvoiceReferenceAsync(
        DateOnly invoicedOn, string reference, long? clientId, long? projectId, bool replace, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new DomainRuleException(texts["Error_ReferenceRequired"]);
        }

        const string Scope = """
            e.fatturato_il = @InvoicedOn
            AND (@ProjectId IS NULL OR e.project_id = @ProjectId)
            AND (@ClientId IS NULL OR e.project_id IN (SELECT id FROM projects WHERE client_id = @ClientId))
            """;
        var parameters = new
        {
            InvoicedOn = invoicedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Reference = reference.Trim(),
            ClientId = clientId,
            ProjectId = projectId,
            Replace = replace,
        };

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var skipped = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT COUNT(*) FROM time_entries e WHERE {Scope} AND NOT @Replace AND e.invoice_reference IS NOT NULL AND e.invoice_reference <> @Reference",
            parameters, transaction, cancellationToken: cancellationToken));
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE time_entries AS e SET invoice_reference = @Reference WHERE {Scope} AND (@Replace OR e.invoice_reference IS NULL)",
            parameters, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return new InvoiceReferenceSet(updated, skipped);
    }

    /// <summary>
    /// Scrive o sostituisce il riferimento della fattura sulle voci indicate, per esempio quelle di una fattura emessa. Le voci
    /// non fatturate restano come sono e non sono contate.
    /// </summary>
    public async Task<InvoiceReferenceUpdated> SetInvoiceReferenceOnEntriesAsync(
        IReadOnlyCollection<long> entryIds, string reference, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new DomainRuleException(texts["Error_ReferenceRequired"]);
        }

        if (entryIds.Count == 0)
        {
            throw new DomainRuleException(texts["Error_NoEntries"]);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE time_entries SET invoice_reference = @Reference WHERE fatturato_il IS NOT NULL AND id IN @Ids",
            new { Reference = reference.Trim(), Ids = entryIds.Distinct().ToList() },
            cancellationToken: cancellationToken));
        return new InvoiceReferenceUpdated(updated);
    }

    // Applica i valori predefiniti dei filtri, porta gli alias italiani ai nomi inglesi e rifiuta le richieste incoerenti,
    // uguale per anteprima, file e fattura. Il messaggio di un valore sconosciuto elenca solo i nomi inglesi.
    private (string Billable, string Invoiced) Filters(ExportRequest request)
    {
        var requestedBillable = request.Billable ?? (request.ForInvoice ? BillableOnly : AllEntries);
        var requestedInvoiced = request.Invoiced ?? UninvoicedOnly;
        if (!BillableValues.TryGetValue(requestedBillable, out var billable))
        {
            throw new DomainRuleException(texts["Error_InvalidBillableFilter", requestedBillable, $"{BillableOnly}, {NonBillableOnly}, {AllEntries}"]);
        }

        if (!InvoicedValues.TryGetValue(requestedInvoiced, out var invoiced))
        {
            throw new DomainRuleException(texts["Error_InvalidInvoicedFilter", requestedInvoiced, $"{UninvoicedOnly}, {InvoicedOnly}, {AllEntries}"]);
        }

        if (request is { From: { } from, To: { } to } && to < from)
        {
            throw new DomainRuleException(texts["Error_EndBeforeStart"]);
        }

        if (invoiced == UninvoicedOnly && (request.InvoiceDate is not null || !string.IsNullOrWhiteSpace(request.InvoiceReferenceFilter)))
        {
            throw new DomainRuleException(texts["Error_InvoiceSearchNeedsInvoiced", InvoicedOnly, AllEntries]);
        }

        if (request.ForInvoice && request.ClientId is null && request.ProjectIds is null or { Count: 0 })
        {
            throw new DomainRuleException(texts["Error_InvoiceNeedsScope"]);
        }

        if (request.ForInvoice && invoiced != UninvoicedOnly)
        {
            throw new DomainRuleException(texts["Error_InvoiceWithInvoiced"]);
        }

        return (billable, invoiced);
    }

    private async Task<List<ExportRow>> LoadRowsAsync(
        SqliteConnection connection, DbTransaction? transaction, ExportRequest request, string billable, string invoiced, CancellationToken cancellationToken)
    {
        var conditions = new List<string> { "e.end_at IS NOT NULL" };
        var parameters = new DynamicParameters();
        if (request.ClientId is { } clientId)
        {
            conditions.Add("p.client_id = @ClientId");
            parameters.Add("ClientId", clientId);
        }

        if (request.ProjectIds is { Count: > 0 } projectIds)
        {
            var ids = projectIds.Where(id => id != 0).Distinct().ToList();
            var alternatives = new List<string>();
            if (ids.Count > 0)
            {
                alternatives.Add("e.project_id IN @ProjectIds");
                parameters.Add("ProjectIds", ids);
            }

            if (projectIds.Contains(0))
            {
                alternatives.Add("e.project_id IS NULL");
            }

            conditions.Add($"({string.Join(" OR ", alternatives)})");
        }

        if (request.From is { } from)
        {
            conditions.Add("e.start_at >= @From");
            parameters.Add("From", time.StartOfDay(from));
        }

        if (request.To is { } to)
        {
            conditions.Add("e.start_at < @To");
            parameters.Add("To", time.StartOfDay(to.AddDays(1)));
        }

        if (request.TagIds is { Count: > 0 } tagIds)
        {
            conditions.Add("EXISTS (SELECT 1 FROM time_entry_tags x WHERE x.time_entry_id = e.id AND x.tag_id IN @TagIds)");
            parameters.Add("TagIds", tagIds.Distinct().ToList());
        }

        if (!string.IsNullOrWhiteSpace(request.Text))
        {
            conditions.Add("e.description LIKE '%' || @Text || '%'");
            parameters.Add("Text", request.Text.Trim());
        }

        if (billable != AllEntries)
        {
            conditions.Add(billable == BillableOnly ? "e.billable = 1" : "e.billable = 0");
        }

        if (invoiced != AllEntries)
        {
            conditions.Add(invoiced == UninvoicedOnly ? "e.fatturato_il IS NULL" : "e.fatturato_il IS NOT NULL");
        }

        if (request.InvoiceDate is { } invoiceDate)
        {
            conditions.Add("e.fatturato_il = @InvoiceDate");
            parameters.Add("InvoiceDate", invoiceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        if (request.InvoiceReferenceFilter is { } referenceFilter)
        {
            if (string.IsNullOrWhiteSpace(referenceFilter))
            {
                conditions.Add("e.invoice_reference IS NULL");
            }
            else
            {
                conditions.Add("e.invoice_reference = @InvoiceReferenceFilter");
                parameters.Add("InvoiceReferenceFilter", referenceFilter.Trim());
            }
        }

        // Colonne elencate una per una, mai e.*: la nota interna (internal_note) non deve finire nei file per il cliente.
        var rows = await connection.QueryAsync<ExportRow>(new CommandDefinition(
            $"""
            SELECT e.id, e.description, e.start_at, e.end_at, e.billable, e.fatturato_il, e.invoice_reference, e.project_id,
                   p.name AS project_name, p.full_name, p.contact_person, p.color, p.color_position, c.color AS client_own_color,
                   COALESCE(p.hourly_rate_cents, c.hourly_rate_cents) AS effective_rate_cents,
                   (p.hourly_rate_cents IS NULL AND c.hourly_rate_cents IS NOT NULL) AS rate_inherited,
                   p.billing_type, p.fixed_amount_cents, p.fixed_quantity, p.fixed_unit, p.fixed_description,
                   p.client_id, c.name AS client_name, c.full_name AS client_full_name,
                   (SELECT group_concat(name, ', ') FROM (
                        SELECT t.name FROM time_entry_tags et JOIN tags t ON t.id = et.tag_id
                        WHERE et.time_entry_id = e.id ORDER BY t.name COLLATE NOCASE)) AS tags
            FROM time_entries e
            LEFT JOIN {ProjectColors.ProjectsWithPosition} p ON p.id = e.project_id
            LEFT JOIN clients c ON c.id = p.client_id
            WHERE {string.Join(" AND ", conditions)}
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    // Si raggruppa per progetto e non per sigla: due progetti di clienti diversi possono avere la stessa sigla. Ogni voce è
    // una riga, anche con la stessa descrizione di altre (scelta voluta: una voce è un lavoro), dalla più recente; a parità di
    // inizio per id decrescente, perché l'ordine non cambi fra anteprima e file. Il blocco somma gli importi delle righe,
    // così righe e totali restano coerenti. Un forfait non ha tariffa, quindi righe e blocco valgono zero e il suo importo
    // resta fuori dai totali. Le etichette entrano nelle righe solo con includeTags, per la colonna del file.
    private List<ProjectGroup> BuildGroups(IReadOnlyList<ExportRow> rows, bool includeTags) =>
        rows.GroupBy(row => row.ProjectId)
            .Select(project =>
            {
                var first = project.First();
                var rate = first.IsFixed ? null : first.EffectiveRateCents;
                var lines = project
                    .OrderByDescending(row => row.StartAt, StringComparer.Ordinal)
                    .ThenByDescending(row => row.Id)
                    .Select(row => new ExportDescriptionLine(
                        row.Id,
                        time.ToDisplay(row.StartAt),
                        row.Description.Trim(),
                        row.Seconds,
                        Amount(row.Billable ? row.Seconds : 0, rate),
                        includeTags ? row.Tags ?? "" : "",
                        time.ToDisplay(row.EndAt),
                        row.Billable,
                        row.FatturatoIl,
                        row.InvoiceReference))
                    .ToList();
                var block = new ExportProjectBlock(
                    TitleOf(first), first.ContactPerson ?? "", lines.Sum(line => line.Seconds), lines.Sum(line => line.Amount), lines, FixedLabelOf(first));
                return new ProjectGroup(first, project.ToList(), block);
            })
            .OrderBy(group => group.Block.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// Importo di una riga del file, cioè di una voce, arrotondato al centesimo sulle sue ore fatturabili. Il totale del
    /// progetto è la somma delle righe arrotondate: può scostarsi di qualche centesimo dall'arrotondamento delle ore sommate
    /// (tre voci da venti minuti a 50 €/h danno 16,67 × 3 = 50,01 €), e si accetta perché righe e totali restino coerenti.
    /// Lo usa anche il diario dei progetti, perché i suoi importi da fatturare coincidano con quelli del file.
    /// </summary>
    internal static decimal Amount(long billableSeconds, long? hourlyRateCents) =>
        hourlyRateCents is { } cents ? Math.Round(billableSeconds * (decimal)cents / 360000m, 2) : 0m;

    private ExportProjectPreview ToPreview(ProjectGroup group)
    {
        var first = group.First;
        var hasProject = first.ProjectId is not null;
        return new ExportProjectPreview(
            first.ProjectId ?? 0,
            first.ProjectName ?? NoProject,
            first.FullName ?? "",
            group.Block.Title,
            hasProject ? first.EffectiveColor : ProjectColors.NeutralGrey,
            first.ClientColor,
            group.Block.ContactPerson,
            group.Rows.Count,
            group.Block.Seconds,
            BillableSeconds(group.Rows),
            first.IsFixed ? null : first.EffectiveRateCents,
            !first.IsFixed && first.RateInherited,
            first.IsFixed ? BillingTypes.Fixed : BillingTypes.Hourly,
            group.Block.FixedLabel ?? "",
            first.IsFixed ? (first.FixedAmountCents ?? 0) / 100m : null,
            group.Block.Amount,
            hasProject && string.IsNullOrWhiteSpace(first.FullName),
            hasProject && string.IsNullOrWhiteSpace(first.ContactPerson),
            hasProject && first.MissingRate && group.Rows.Any(row => row.Billable && row.Seconds > 0),
            group.Block.Lines);
    }

    private static long BillableSeconds(IEnumerable<ExportRow> rows) => rows.Where(row => row.Billable).Sum(row => row.Seconds);

    private (string? First, string? Last) DateRange(IReadOnlyList<ExportRow> rows) =>
        rows.Count == 0 ? (null, null) : (rows.Min(row => time.LocalDate(row.StartAt)), rows.Max(row => time.LocalDate(row.StartAt)));

    // Avvisi sui dati mancanti, nella lingua scelta. Si calcolano prima di segnare le voci (vedi ExportAsync).
    private List<string> BuildWarnings(IReadOnlyList<ExportRow> rows)
    {
        var projects = rows.Where(row => row.ProjectId is not null).GroupBy(row => row.ProjectId).Select(group => group.First()).ToList();
        var warnings = new List<string>();
        AddWarning(warnings, "Warning_MissingFullName", projects.Where(project => string.IsNullOrWhiteSpace(project.FullName)));
        AddWarning(warnings, "Warning_MissingContactPerson", projects.Where(project => string.IsNullOrWhiteSpace(project.ContactPerson)));
        AddWarning(warnings, "Warning_MissingRate", rows.Where(row => row.Billable && row.ProjectId is not null && row.MissingRate).GroupBy(row => row.ProjectId).Select(group => group.First()));
        if (rows.Any(row => row.ProjectId is null))
        {
            warnings.Add(texts["Warning_EntriesWithoutProject"]);
        }

        return warnings;
    }

    private void AddWarning(List<string> warnings, string key, IEnumerable<ExportRow> projects)
    {
        var names = projects.Select(project => project.ProjectName!).Order(StringComparer.Ordinal).ToList();
        if (names.Count > 0)
        {
            warnings.Add(texts[key, string.Join(", ", names)]);
        }
    }

    // Percorso del file, con le parole del nome nella lingua scelta e l'ora nel fuso dell'utente: per esempio
    // Oroclocco_ore_ALFA_2026-11-03_2026-11-06_20261109-130000.xlsx. Non scrive nulla.
    private string FilePath(IReadOnlyList<ExportRow> rows, ExportRequest request, string firstDate, string lastDate)
    {
        string scope = request.ProjectIds is { Count: 1 } ? rows[0].ProjectName ?? NoProject
            : request.ClientId is not null ? rows[0].ClientName ?? texts["FileName_Project"]
            : request.ProjectIds is { Count: > 1 } ? texts["FileName_Projects"]
            : texts["FileName_All"];
        var local = time.ToDisplay(TimeConverter.ToStorage(clock.GetUtcNow()));
        var stamp = $"{local[..10].Replace("-", "", StringComparison.Ordinal)}-{local[11..19].Replace(":", "", StringComparison.Ordinal)}";
        string kind = request.ForInvoice ? texts["FileName_Invoice"] : texts["FileName_Hours"];
        return Path.Combine(exportDirectory, $"Oroclocco_{Slug(kind)}_{Slug(scope)}_{firstDate}_{lastDate}_{stamp}.xlsx");
    }

    private static string Slug(string text)
    {
        var builder = new StringBuilder();
        foreach (var character in text)
        {
            builder.Append(char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '-');
        }

        return builder.ToString();
    }

    // Nel file progetto e cliente compaiono con la denominazione completa, se c'è, altrimenti con la sigla.
    private string TitleOf(ExportRow row)
    {
        var name = string.IsNullOrWhiteSpace(row.FullName) ? row.ProjectName ?? NoProject : row.FullName;
        var client = string.IsNullOrWhiteSpace(row.ClientFullName) ? row.ClientName : row.ClientFullName;
        return string.IsNullOrWhiteSpace(client) ? name : $"{name} - {client}";
    }

    // Dicitura del forfait nella lingua scelta; null per un progetto a ore.
    private string? FixedLabelOf(ExportRow row) =>
        row.IsFixed ? FixedFee.Label(texts, row.FixedAmountCents ?? 0, row.FixedQuantity, row.FixedUnit ?? FixedUnits.Days, row.FixedDescription) : null;

    // Un progetto del file: la prima voce porta i dati del progetto, Rows tutte le sue voci, Block ciò che finisce nel foglio.
    private sealed record ProjectGroup(ExportRow First, IReadOnlyList<ExportRow> Rows, ExportProjectBlock Block);

    private sealed class ExportRow
    {
        public long Id { get; set; }
        public string Description { get; set; } = "";
        public string StartAt { get; set; } = "";
        public string EndAt { get; set; } = "";
        public bool Billable { get; set; }
        public string? FatturatoIl { get; set; }
        public string? InvoiceReference { get; set; }
        public long? ProjectId { get; set; }
        public string? ProjectName { get; set; }
        public string? FullName { get; set; }
        public string? ContactPerson { get; set; }
        public string? Color { get; set; }
        public long? ColorPosition { get; set; }
        public string? ClientOwnColor { get; set; }

        // Tariffa che vale per il progetto: la sua, altrimenti quella del cliente (RateInherited).
        public long? EffectiveRateCents { get; set; }
        public bool RateInherited { get; set; }
        public string? BillingType { get; set; }
        public long? FixedAmountCents { get; set; }
        public double? FixedQuantity { get; set; }
        public string? FixedUnit { get; set; }
        public string? FixedDescription { get; set; }
        public long? ClientId { get; set; }
        public string? ClientName { get; set; }
        public string? ClientFullName { get; set; }

        // Nomi delle etichette della voce in ordine alfabetico, separati da virgola; null se non ne ha.
        public string? Tags { get; set; }

        public long Seconds => (long)(TimeConverter.FromStorage(EndAt) - TimeConverter.FromStorage(StartAt)).TotalSeconds;

        public bool IsFixed => BillingType == BillingTypes.Fixed;

        public bool MissingRate => !IsFixed && EffectiveRateCents is null;

        public string ClientColor => ProjectColors.ClientOf(ClientId, ClientOwnColor);

        public string EffectiveColor => ProjectColors.Project(Color, ClientId, ClientOwnColor, ColorPosition ?? 0);
    }
}
