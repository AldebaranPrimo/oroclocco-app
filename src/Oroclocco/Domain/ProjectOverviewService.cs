// Panoramica dei progetti per la pagina «Progetti» e per l'MCP: per ogni progetto non archiviato fase, classe di
// fatturazione, cartelle di lavoro, ultima attività, ore delle ultime otto settimane e ultima riga di stato. Nulla si salva
// in più: ore per settimana e ultima attività si calcolano a ogni lettura da voci e ore macchina, che restano due serie
// distinte, mai sommate. Le ore macchina si calcolano come il confronto della pagina «Ore macchina», così le due pagine
// concordano. Qui si scrive anche la riga di stato, che le sessioni di lavoro mandano a fine sessione.
// I messaggi seguono la lingua scelta
// (Resources/DomainTexts*.resx); date e orari si leggono e si scrivono in cultura invariante.

using System.Globalization;
using Dapper;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Ultima attività di un progetto: il giorno (AAAA-MM-GG) e la fonte, ENTRIES (voci) o MACHINE (ore macchina).</summary>
public sealed record ProjectActivity(string Date, string Source);

/// <summary>
/// Un progetto nella panoramica. Name è il codice, FullName la denominazione completa; ClientName la sigla del cliente e
/// ClientPersonal il segno personale del cliente, in sola lettura. BillingClass è la classe del filtro per fatturazione
/// (<see cref="BillingClasses"/>); MissingRate dice che un progetto a ore non ha tariffa, né propria né del cliente. Phase è
/// un codice di <see cref="ProjectPhases"/>, null = «Fase da assegnare». Folders sono le cartelle di lavoro abbinate.
/// LastActivity è null se il progetto non è mai stato lavorato. MachineHours e HumanHours hanno un valore per ognuna delle
/// otto settimane della panoramica, dalla più vecchia; MachineSharedWith elenca i progetti non archiviati che condividono con questo almeno
/// una cartella, quindi le stesse ore macchina. StatusUpdatedAt è l'istante in UTC della riga di stato, null se mai scritta.
/// </summary>
public sealed record ProjectOverviewLine(
    long Id,
    string Name,
    string FullName,
    long? ClientId,
    string? ClientName,
    bool ClientPersonal,
    bool Billable,
    string BillingType,
    string BillingClass,
    bool MissingRate,
    string? Phase,
    IReadOnlyList<string> Folders,
    ProjectActivity? LastActivity,
    IReadOnlyList<decimal> MachineHours,
    IReadOnlyList<decimal> HumanHours,
    IReadOnlyList<ProjectReference> MachineSharedWith,
    string StatusText,
    string NextStep,
    string? StatusUpdatedAt);

/// <summary>
/// Panoramica dei progetti. Today è il giorno del servizio nel fuso dell'utente; Weeks i lunedì delle otto settimane, dalla
/// più vecchia all'ultima, quella in corso. BillingClass è il filtro applicato, null per tutti. MachineTotalHours è, per
/// settimana, l'unione delle ore macchina dei progetti elencati (una cartella condivisa conta una volta), HumanTotalHours la
/// somma delle loro ore uomo.
/// </summary>
public sealed record ProjectOverview(
    string Today,
    IReadOnlyList<string> Weeks,
    string? BillingClass,
    IReadOnlyList<decimal> MachineTotalHours,
    IReadOnlyList<decimal> HumanTotalHours,
    IReadOnlyList<ProjectOverviewLine> Projects);

/// <summary>Esito della scrittura della riga di stato; StatusUpdatedAt è l'istante in UTC messo dal servizio.</summary>
public sealed record ProjectStatusRecorded(long ProjectId, string ProjectName, string StatusText, string NextStep, string StatusUpdatedAt);

/// <summary>Calcola la panoramica dei progetti e scrive la loro riga di stato. texts dà i messaggi d'errore.</summary>
public sealed class ProjectOverviewService(
    Database database,
    CatalogService catalog,
    MachineHoursService machineHours,
    TimeEntryService entries,
    TimeConverter time,
    TimeProvider clock,
    IStringLocalizer<DomainTexts> texts)
{
    /// <summary>Numero di settimane della panoramica, l'ultima in corso.</summary>
    public const int WeekCount = 8;

    /// <summary>Lunghezza massima della riga di stato e del prossimo passo.</summary>
    public const int MaxStatusLength = 300;

    /// <summary>Fonti dell'ultima attività.</summary>
    public const string EntriesSource = "ENTRIES";
    public const string MachineSource = "MACHINE";

    /// <summary>
    /// Panoramica dei progetti non archiviati, in ordine di codice, eventualmente di una sola classe di fatturazione. Le
    /// settimane cominciano il lunedì nel fuso dell'utente. Ore macchina: ogni intervallo conta per intero nel giorno in cui
    /// comincia, gli intervalli di un giorno si uniscono, la settimana è la somma dei suoi giorni. Ore uomo: le voci che
    /// cominciano nella settimana, fatturabili o no, con la loro durata intera. L'ultima attività guarda tutto lo storico; a
    /// parità di giorno vale la fonte «voci».
    /// </summary>
    public async Task<ProjectOverview> GetAsync(string? billingClass, CancellationToken cancellationToken)
    {
        // Vuoto vale «nessun filtro», così API e MCP si comportano allo stesso modo.
        billingClass = string.IsNullOrWhiteSpace(billingClass) ? null : billingClass;
        if (billingClass is not (null or BillingClasses.Hourly or BillingClasses.Fixed or BillingClasses.NotBillable))
        {
            throw new DomainRuleException(texts["Overview_InvalidBillingClass", billingClass]);
        }

        var today = TimeConverter.ParseDate(time.LocalDate(clock.GetUtcNow()));
        var currentMonday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var firstMonday = currentMonday.AddDays(-7 * (WeekCount - 1));
        var lastDay = currentMonday.AddDays(6);
        int WeekOf(string date) => (TimeConverter.ParseDate(date).DayNumber - firstMonday.DayNumber) / 7;

        var notArchived = await catalog.ListProjectsAsync(null, false, cancellationToken);
        var projects = notArchived
            .Where(project => billingClass is null || BillingClasses.Of(project.Billable, project.BillingType) == billingClass)
            .ToList();
        var projectIds = projects.Select(project => project.Id).ToHashSet();
        var links = await machineHours.ListLinksAsync(cancellationToken);

        // La pagina non mostra gli archiviati, quindi non li nomina nemmeno fra i progetti che condividono le ore macchina; le
        // ore di una cartella condivisa con un archiviato restano comunque nella serie del progetto.
        var shown = notArchived.Select(project => project.Id).ToHashSet();
        var machine = await machineHours.ListProjectDaysAsync(firstMonday, lastDay, projectIds, cancellationToken);
        var lastMachine = await machineHours.LastMachineDaysAsync(cancellationToken);
        var lastEntries = await LastEntryDaysAsync(cancellationToken);

        // Come nel confronto: il giorno di una voce è quello in cui comincia, e conta tutta la sua durata.
        var human = (await entries.ListAllAsync(new TimeEntryFilter(firstMonday, lastDay), cancellationToken))
            .Where(entry => entry.ProjectId is { } id && projectIds.Contains(id))
            .GroupBy(entry => (ProjectId: entry.ProjectId!.Value, Week: WeekOf(time.LocalDate(DateTimeOffset.Parse(entry.Start, CultureInfo.InvariantCulture)))))
            .ToDictionary(group => group.Key, group => group.Sum(entry => entry.DurationSeconds));

        var lines = projects.Select(project =>
        {
            var projectLinks = links.Where(link => link.Projects.Any(item => item.ProjectId == project.Id)).ToList();
            var machineWeeks = new long[WeekCount];
            foreach (var (date, seconds) in machine.Projects.GetValueOrDefault(project.Id) ?? new Dictionary<string, long>())
            {
                machineWeeks[WeekOf(date)] += seconds;
            }

            var billing = BillingClasses.Of(project.Billable, project.BillingType);
            return new ProjectOverviewLine(
                project.Id,
                project.Name,
                project.FullName,
                project.ClientId,
                project.ClientName,
                project.ClientPersonal,
                project.Billable,
                project.BillingType,
                billing,
                billing == BillingClasses.Hourly && project.EffectiveHourlyRateCents is null,
                project.Phase,
                projectLinks.Select(link => link.Folder).ToList(),
                LastActivity(lastEntries.GetValueOrDefault(project.Id), lastMachine.GetValueOrDefault(project.Id)),
                machineWeeks.Select(Durations.ToHours).ToList(),
                Enumerable.Range(0, WeekCount).Select(week => Durations.ToHours(human.GetValueOrDefault((project.Id, week)))).ToList(),
                projectLinks
                    .SelectMany(link => link.Projects)
                    .Where(item => item.ProjectId != project.Id && shown.Contains(item.ProjectId))
                    .DistinctBy(item => item.ProjectId)
                    .OrderBy(item => item.ProjectName, StringComparer.CurrentCultureIgnoreCase)
                    .Select(item => new ProjectReference(item.ProjectId, item.ProjectName))
                    .ToList(),
                project.StatusText,
                project.NextStep,
                project.StatusUpdatedAt);
        }).ToList();

        var machineTotal = new long[WeekCount];
        foreach (var (date, seconds) in machine.Union)
        {
            machineTotal[WeekOf(date)] += seconds;
        }

        var humanTotal = new long[WeekCount];
        foreach (var ((_, week), seconds) in human)
        {
            humanTotal[week] += seconds;
        }

        return new ProjectOverview(
            Format(today),
            Enumerable.Range(0, WeekCount).Select(week => Format(firstMonday.AddDays(7 * week))).ToList(),
            billingClass,
            machineTotal.Select(Durations.ToHours).ToList(),
            humanTotal.Select(Durations.ToHours).ToList(),
            lines);
    }

    /// <summary>
    /// Scrive la riga di stato e il prossimo passo di un progetto, sovrascrivendo i precedenti; l'istante lo mette il servizio.
    /// Il progetto è <paramref name="projectId"/>, oppure si trova da <paramref name="folder"/> (la cartella di lavoro della
    /// sessione) con l'abbinamento più lungo, come nel confronto: fra i progetti della cartella si ignorano quelli in fase
    /// «Chiuso» o archiviati, e se ne deve restare uno solo, altrimenti l'errore elenca i candidati e chiede projectId. Con
    /// entrambi, il progetto deve essere fra quelli della cartella. Una cartella non abbinata, un testo vuoto o oltre i 300
    /// caratteri danno errore e non scrivono nulla.
    /// </summary>
    public async Task<ProjectStatusRecorded> RecordStatusAsync(
        string? statusText, string? nextStep, string? folder, long? projectId, CancellationToken cancellationToken)
    {
        var status = RequireStatusText(statusText, "Status_TooLong");
        if (status.Length == 0)
        {
            throw new DomainRuleException(texts["Status_Required"]);
        }

        var next = RequireStatusText(nextStep, "Status_NextStepTooLong");
        var hasFolder = !string.IsNullOrWhiteSpace(folder);
        if (!hasFolder && projectId is null)
        {
            throw new DomainRuleException(texts["Status_FolderOrProject"]);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        var target = projectId;
        if (hasFolder)
        {
            var link = await machineHours.ResolveFolderAsync(folder!, cancellationToken)
                ?? throw new DomainRuleException(texts["Status_FolderNotLinked", folder!]);
            var candidates = string.Join(", ", link.Projects.Select(project => $"{project.ProjectId} ({project.ProjectName})"));
            if (projectId is { } id)
            {
                if (!link.Projects.Any(project => project.ProjectId == id))
                {
                    throw new DomainRuleException(texts["Status_ProjectNotInFolder", id, folder!, candidates]);
                }
            }
            else
            {
                var open = (await connection.QueryAsync<(long Id, string Name)>(new CommandDefinition(
                    "SELECT id, name FROM projects WHERE id IN @Ids AND archived = 0 AND (phase IS NULL OR phase <> @Closed) ORDER BY name",
                    new { Ids = link.Projects.Select(project => project.ProjectId).ToList(), Closed = ProjectPhases.Closed },
                    cancellationToken: cancellationToken))).ToList();
                target = open.Count switch
                {
                    1 => open[0].Id,
                    0 => throw new DomainRuleException(texts["Status_OnlyClosed", folder!, candidates]),
                    _ => throw new DomainRuleException(
                        texts["Status_ManyOpen", folder!, string.Join(", ", open.Select(project => $"{project.Id} ({project.Name})"))]),
                };
            }
        }

        var updatedAt = TimeConverter.ToStorage(clock.GetUtcNow());
        var name = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "UPDATE projects SET status_text = @Status, next_step = @Next, status_updated_at = @UpdatedAt WHERE id = @Id RETURNING name",
            new { Id = target, Status = status, Next = next, UpdatedAt = updatedAt },
            cancellationToken: cancellationToken))
            ?? throw new DomainRuleException(texts["Project_NotFound", target!.Value]);
        return new ProjectStatusRecorded(target!.Value, name, status, next, updatedAt);
    }

    // Ultimo giorno con una voce di ogni progetto, su tutto lo storico, nel fuso dell'utente.
    private async Task<Dictionary<long, string>> LastEntryDaysAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<(long ProjectId, string LastStart)>(new CommandDefinition(
            "SELECT project_id, MAX(start_at) FROM time_entries WHERE project_id IS NOT NULL GROUP BY project_id",
            cancellationToken: cancellationToken));
        return rows.ToDictionary(row => row.ProjectId, row => time.LocalDate(row.LastStart));
    }

    // Il giorno più recente fra voci e ore macchina; le date AAAA-MM-GG si confrontano come testo.
    private static ProjectActivity? LastActivity(string? entriesDate, string? machineDate) =>
        (entriesDate, machineDate) switch
        {
            (null, null) => null,
            (not null, null) => new ProjectActivity(entriesDate, EntriesSource),
            (null, not null) => new ProjectActivity(machineDate, MachineSource),
            _ => string.CompareOrdinal(machineDate, entriesDate) > 0
                ? new ProjectActivity(machineDate!, MachineSource)
                : new ProjectActivity(entriesDate!, EntriesSource),
        };

    // Testo della riga di stato o del prossimo passo: spazi tolti in testa e in coda, assente vale vuoto, mai oltre il limite;
    // tooLongKey è il messaggio del testo troppo lungo, uno per campo.
    private string RequireStatusText(string? text, string tooLongKey)
    {
        var written = text?.Trim() ?? "";
        if (written.Length > MaxStatusLength)
        {
            throw new DomainRuleException(texts[tooLongKey, MaxStatusLength, written.Length]);
        }

        return written;
    }

    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
