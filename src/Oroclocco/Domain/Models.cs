// Tipi di dato scambiati fra servizi e interfacce: anagrafiche, voci di tempo, filtri, rapporti e fatturazione.

using System.Text.Json.Serialization;

namespace Oroclocco.Domain;

/// <summary>
/// Cliente, con i campi compatibili con Clockify più la denominazione completa, la tariffa oraria e il colore, che esistono
/// solo qui. La tariffa vale per i progetti del cliente che non ne hanno una propria. Personal segna il cliente che raggruppa
/// i progetti personali dell'utente: le voci nuove sui suoi progetti nascono non fatturabili. Color è il colore scelto (vuoto se
/// non scelto), EffectiveColor quello che vale, automatico se non è stato scelto.
/// </summary>
public sealed class Client
{
    public long Id { get; set; }
    public string? ClockifyId { get; set; }
    public string Name { get; set; } = "";
    public bool Archived { get; set; }
    public string Currency { get; set; } = "";
    public string Note { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    public string FullName { get; set; } = "";
    public long? HourlyRateCents { get; set; }
    public bool Personal { get; set; }
    public string Color { get; set; } = "";
    public string EffectiveColor => ProjectColors.Client(Id, Color);
}

/// <summary>
/// Progetto; il cliente è facoltativo e la persona di riferimento serve all'esportazione per il cliente. HourlyRateCents è
/// la tariffa propria (assente: eredita quella del cliente), EffectiveHourlyRateCents quella che vale. BillingType vale
/// HOURLY (a ore) o FIXED (forfait: importo fisso per una quantità di giornate o di ore, in FixedUnit DAYS o HOURS).
/// ClientPersonal dice se il cliente è personale; senza cliente è falso. Color è il colore proprio (vuoto: vale la sfumatura
/// del cliente), EffectiveColor quello che vale, ClientColor quello che vale per il cliente (grigio neutro senza cliente).
/// Phase è la fase dell'avanzamento (un codice di <see cref="ProjectPhases"/>; null = «Fase da assegnare»); StatusText e
/// NextStep sono l'ultima riga di stato e il prossimo passo, scritti dalle sessioni di lavoro; StatusUpdatedAt è l'istante
/// in UTC in cui il servizio li ha scritti, null se mai.
/// </summary>
public sealed class Project
{
    public long Id { get; set; }
    public string? ClockifyId { get; set; }
    public string Name { get; set; } = "";
    public long? ClientId { get; set; }
    public string? ClientName { get; set; }
    public bool ClientPersonal { get; set; }
    public string Color { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Archived { get; set; }
    public bool Billable { get; set; }
    public long? HourlyRateCents { get; set; }
    public long? EffectiveHourlyRateCents { get; set; }
    public long? ClientHourlyRateCents { get; set; }
    public string ContactPerson { get; set; } = "";
    public string FullName { get; set; } = "";
    public string BillingType { get; set; } = BillingTypes.Hourly;
    public long? FixedAmountCents { get; set; }
    public double? FixedQuantity { get; set; }
    public string FixedUnit { get; set; } = FixedUnits.Days;
    public string FixedDescription { get; set; } = "";
    public string? Phase { get; set; }
    public string StatusText { get; set; } = "";
    public string NextStep { get; set; } = "";
    public string? StatusUpdatedAt { get; set; }
    public string EffectiveColor => ProjectColors.Project(Color, ClientId, ClientOwnColor, ColorPosition);
    public string ClientColor => ProjectColors.ClientOf(ClientId, ClientOwnColor);

    /// <summary>Colore scelto per il cliente, letto dal database solo per calcolare i colori; resta fuori dalle risposte.</summary>
    [JsonIgnore]
    public string? ClientOwnColor { get; set; }

    /// <summary>Posizione del progetto fra quelli del suo cliente, contata da zero; resta fuori dalle risposte.</summary>
    [JsonIgnore]
    public long ColorPosition { get; set; }
}

/// <summary>Modi di fatturare un progetto: a ore con la tariffa, oppure a forfait.</summary>
public static class BillingTypes
{
    public const string Hourly = "HOURLY";
    public const string Fixed = "FIXED";
}

/// <summary>Unità della quantità di un forfait.</summary>
public static class FixedUnits
{
    public const string Days = "DAYS";
    public const string Hours = "HOURS";
}

/// <summary>
/// Le undici fasi dell'avanzamento di un progetto, con il codice salvato e l'etichetta
/// italiana mostrata nell'interfaccia e nelle descrizioni MCP. Un progetto senza fase è «Fase da assegnare». «Chiuso» e
/// archiviato restano distinti: un progetto chiuso compare ancora nella panoramica, uno archiviato no.
/// </summary>
public static class ProjectPhases
{
    public const string Closed = "CLOSED";

    /// <summary>Codici ed etichette, nell'ordine del flusso di lavoro.</summary>
    public static readonly IReadOnlyList<(string Code, string Label)> All =
    [
        ("IDEA", "Idea"),
        ("ANALYSIS", "Analisi"),
        ("QUOTE", "Preventivo"),
        ("DESIGN", "Progettazione"),
        ("DEVELOPMENT", "In sviluppo"),
        ("BETA", "In beta"),
        ("RELEASED", "Rilasciato"),
        ("EVOLUTION", "Ripreso per un'evoluzione"),
        ("WAITING_CLIENT", "In attesa del cliente"),
        ("PAUSED", "In pausa"),
        (Closed, "Chiuso"),
    ];

    /// <summary>Elenco «CODICE (etichetta)» separato da virgole, per i messaggi d'errore e le descrizioni MCP.</summary>
    public const string Description =
        "IDEA (Idea), ANALYSIS (Analisi), QUOTE (Preventivo), DESIGN (Progettazione), DEVELOPMENT (In sviluppo), BETA (In beta), " +
        "RELEASED (Rilasciato), EVOLUTION (Ripreso per un'evoluzione), WAITING_CLIENT (In attesa del cliente), PAUSED (In pausa), CLOSED (Chiuso)";
}

/// <summary>
/// Classi del filtro per fatturazione della pagina «Progetti», dai campi del progetto (non ereditati dal cliente): a ore
/// (fatturabile e HOURLY), a forfait (fatturabile e FIXED), non fatturabile (qualunque modo di fatturare). Ogni progetto cade
/// in una sola classe.
/// </summary>
public static class BillingClasses
{
    public const string Hourly = "HOURLY";
    public const string Fixed = "FIXED";
    public const string NotBillable = "NOT_BILLABLE";

    /// <summary>Classe di un progetto dal suo fatturabile e dal suo modo di fatturare.</summary>
    public static string Of(bool billable, string billingType) =>
        !billable ? NotBillable : billingType == BillingTypes.Fixed ? Fixed : Hourly;
}

/// <summary>Riferimento breve a un progetto: id e codice.</summary>
public sealed record ProjectReference(long Id, string Name);

/// <summary>
/// Dati di un cliente nuovo; la valuta predefinita è EUR, senza indicazioni il cliente non è personale e ha il colore
/// automatico. Color è #RRGGBB oppure vuoto.
/// </summary>
public sealed record ClientDraft(
    string Name,
    string? Currency = null,
    string? Note = null,
    string? Email = null,
    string? Address = null,
    string? FullName = null,
    long? HourlyRateCents = null,
    bool? Personal = null,
    string? Color = null);

/// <summary>
/// Modifica di un cliente: un campo null resta com'è; RemoveHourlyRate toglie la tariffa e prevale su HourlyRateCents; un
/// Color vuoto toglie il colore scelto e il cliente torna a quello automatico.
/// </summary>
public sealed record ClientPatch(
    string? Name = null,
    string? Currency = null,
    string? Note = null,
    string? Email = null,
    string? Address = null,
    string? FullName = null,
    long? HourlyRateCents = null,
    bool RemoveHourlyRate = false,
    bool? Personal = null,
    string? Color = null);

/// <summary>
/// Dati di un progetto nuovo. Senza indicazioni il progetto è fatturabile, a ore, eredita la tariffa del cliente, prende
/// una sfumatura del suo colore ed è senza fase; un forfait (BillingType FIXED) richiede l'importo. Color è #RRGGBB oppure
/// vuoto; Phase un codice di <see cref="ProjectPhases"/>.
/// </summary>
public sealed record ProjectDraft(
    string Name,
    long? ClientId = null,
    string? Color = null,
    string? Note = null,
    bool? Billable = null,
    long? HourlyRateCents = null,
    string? ContactPerson = null,
    string? FullName = null,
    string? BillingType = null,
    long? FixedAmountCents = null,
    double? FixedQuantity = null,
    string? FixedUnit = null,
    string? FixedDescription = null,
    string? Phase = null);

/// <summary>
/// Modifica di un progetto: un campo null resta com'è. Gli indicatori «Remove» svuotano cliente, tariffa propria (il progetto
/// torna a ereditare quella del cliente), quantità del forfait e fase («Fase da assegnare»), e prevalgono sul valore
/// indicato. Un Color vuoto toglie il colore proprio e il progetto torna alla sfumatura del cliente.
/// </summary>
public sealed record ProjectPatch(
    string? Name = null,
    long? ClientId = null,
    bool RemoveClient = false,
    string? Color = null,
    string? Note = null,
    bool? Billable = null,
    long? HourlyRateCents = null,
    bool RemoveHourlyRate = false,
    string? ContactPerson = null,
    string? FullName = null,
    string? BillingType = null,
    long? FixedAmountCents = null,
    double? FixedQuantity = null,
    bool RemoveFixedQuantity = false,
    string? FixedUnit = null,
    string? FixedDescription = null,
    string? Phase = null,
    bool RemovePhase = false);

/// <summary>
/// Esito della derivazione di un progetto: Old è il progetto di partenza, ora in fase «Chiuso» e con le sue voci; New il
/// progetto nuovo sotto il cliente scelto, aggiunto alle cartelle di lavoro del vecchio.
/// </summary>
public sealed record ProjectDerivation(Project Old, Project New);

/// <summary>Attività di un progetto; lo stato DONE equivale ad archiviata.</summary>
public sealed class ProjectTask
{
    public long Id { get; set; }
    public string? ClockifyId { get; set; }
    public string Name { get; set; } = "";
    public long ProjectId { get; set; }
    public string Status { get; set; } = "";
    public bool Billable { get; set; }
}

/// <summary>Etichetta applicabile alle voci.</summary>
public sealed class Tag
{
    public long Id { get; set; }
    public string? ClockifyId { get; set; }
    public string Name { get; set; } = "";
    public bool Archived { get; set; }
}

/// <summary>Riferimento breve a un'etichetta, dentro una voce.</summary>
public sealed record TagReference(long Id, string Name);

/// <summary>
/// Voce di tempo come la vede chi legge. Orari nel fuso dell'utente; senza fine se il timer è in corso. ClientPersonal dice
/// se il cliente del progetto è personale. InternalNote è la nota interna: solo per l'utente, mai nelle esportazioni.
/// HourlyBillable dice se la voce è fatturabile a ore: fatturabile e di un progetto non a forfait.
/// </summary>
public sealed record TimeEntryView(
    long Id,
    string? ClockifyId,
    string Description,
    string InternalNote,
    string Start,
    string? End,
    bool Running,
    long DurationSeconds,
    decimal Hours,
    long? ProjectId,
    string? ProjectName,
    long? ClientId,
    string? ClientName,
    bool ClientPersonal,
    long? TaskId,
    string? TaskName,
    IReadOnlyList<TagReference> Tags,
    bool Billable,
    bool HourlyBillable,
    string Type,
    string? InvoicedOn,
    string? InvoiceReference);

/// <summary>
/// Filtri dell'elenco voci; il periodo si riferisce al giorno di inizio nel fuso dell'utente, estremi inclusi. ProjectIds
/// tiene le voci di uno qualunque dei progetti indicati (vuoto o assente: nessun filtro) e si somma a ProjectId.
/// </summary>
public sealed record TimeEntryFilter(
    DateOnly? From = null,
    DateOnly? To = null,
    long? ProjectId = null,
    long? ClientId = null,
    long? TagId = null,
    bool? Invoiced = null,
    string? Text = null,
    bool OnlyEnded = false,
    IReadOnlyCollection<long>? ProjectIds = null);

/// <summary>Pagina dell'elenco voci; Total conta tutte le voci che rispettano i filtri.</summary>
public sealed record TimeEntryPage(IReadOnlyList<TimeEntryView> Entries, int Total, int Limit, int Offset);

/// <summary>Dati di una voce nuova o di un timer; InternalNote è la nota interna, mai esportata.</summary>
public sealed record TimeEntryDraft(
    string? Description = null,
    long? ProjectId = null,
    long? TaskId = null,
    IReadOnlyCollection<long>? TagIds = null,
    bool? Billable = null,
    string? InternalNote = null);

/// <summary>Modifica di una voce: un campo null resta com'è; le etichette, se indicate, sostituiscono le precedenti.</summary>
public sealed record TimeEntryPatch(
    string? Description = null,
    string? Start = null,
    string? End = null,
    long? ProjectId = null,
    bool RemoveProject = false,
    long? TaskId = null,
    bool RemoveTask = false,
    IReadOnlyCollection<long>? TagIds = null,
    bool? Billable = null,
    string? InternalNote = null);

/// <summary>Stato del timer.</summary>
public sealed record TimerStatus(bool Running, TimeEntryView? Entry);

/// <summary>Esito dell'avvio di un timer; Stopped è la voce fermata per fare posto alla nuova.</summary>
public sealed record TimerStarted(TimeEntryView Started, TimeEntryView? Stopped);

/// <summary>Riga di un riepilogo; HourlyBillable* conta le sole ore fatturabili a ore (forfait esclusi).</summary>
public sealed record SummaryLine(string Group, int Entries, long Seconds, decimal Hours, long HourlyBillableSeconds, decimal HourlyBillableHours);

/// <summary>
/// Riepilogo di un periodo. TotalSeconds conta ogni voce una volta sola: raggruppando per etichetta una voce con più
/// etichette compare in più righe e la somma delle righe può superare il totale. TotalHourlyBillable* sono le ore
/// fatturabili a ore del periodo, i due totali del calendario.
/// </summary>
public sealed record SummaryReport(
    string GroupBy, string From, string To, int Entries, long TotalSeconds, decimal TotalHours,
    long TotalHourlyBillableSeconds, decimal TotalHourlyBillableHours, IReadOnlyList<SummaryLine> Lines);

/// <summary>Dettaglio di un periodo: tutte le voci concluse e il loro totale.</summary>
public sealed record DetailReport(string From, string To, int Entries, long TotalSeconds, decimal TotalHours, IReadOnlyList<TimeEntryView> Lines);

/// <summary>Ore fatturabili non ancora fatturate di un progetto.</summary>
public sealed record UninvoicedLine(
    long ProjectId,
    string ProjectName,
    string? ClientName,
    string ContactPerson,
    int Entries,
    long Seconds,
    decimal Hours,
    string FirstDate,
    string LastDate);

/// <summary>Anteprima o esito della marcatura come fatturate; Written dice se il database è stato toccato.</summary>
public sealed record InvoiceMarking(
    long ProjectId,
    string ProjectName,
    string From,
    string To,
    string InvoicedOn,
    string? InvoiceReference,
    int Entries,
    long Seconds,
    decimal Hours,
    string? FirstDate,
    string? LastDate,
    bool Written);

/// <summary>Esito della rimozione del segno di fatturato.</summary>
public sealed record InvoiceCleared(int Cleared);

/// <summary>Conversione unica da secondi a ore con due decimali.</summary>
public static class Durations
{
    public static decimal ToHours(long seconds) => Math.Round(seconds / 3600m, 2);
}
