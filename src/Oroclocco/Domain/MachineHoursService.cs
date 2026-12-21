// Ore macchina: il tempo lavorato da Claude (le sessioni di Claude Code sul PC dell'utente), misurato dallo script
// strumenti/ore-macchina/ore_macchina.py, che è l'unico pezzo a conoscere il formato delle trascrizioni. Qui arrivano blocchi
// neutri: sessione, cartella di lavoro, ramo git e intervalli in UTC, mai testo dei messaggi. Le ore macchina stanno in
// tabelle proprie, lontane dalle voci: esportazione, riepiloghi e fatturazione non le vedono. Si confrontano con le ore uomo
// per giorno e gruppo di progetti: i progetti si ricavano in lettura dalla cartella, con l'abbinamento più specifico, e una
// cartella può servire più progetti alla pari (un progetto e il suo forfait), le cui ore uomo si sommano. Le cartelle
// temporanee (appoggio delle sessioni, aree di prova di Claude Desktop) tengono le ore ma non si abbinano mai.
// Le segnalazioni (giorni scoperti, cartelle temporanee usate in più giorni) si possono ignorare quando l'utente non le vuole più
// vedere: un giorno ignorato per i progetti della riga non è più scoperto, una cartella ignorata non è più un'anomalia, ma
// entrambi restano visibili con il segno «ignorato». Il titolo della sessione (quello che Claude Code o Claude Desktop le
// danno, mai il testo dei messaggi) serve a riconoscere il lavoro fatto in una cartella temporanea.
// Come si misurano le ore macchina: docs/ore-macchina.md. I messaggi seguono la lingua scelta (Resources/DomainTexts*.resx); le date
// salvate e confrontate (giorni ignorati) si scrivono sempre in cultura invariante.

using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Intervallo di lavoro inviato dallo script: orari ISO 8601 con il fuso, di norma in UTC («2026-11-19T08:30:00Z»).</summary>
public sealed record MachineInterval(string Start, string End);

/// <summary>
/// Una sessione di Claude Code da registrare. SessionId è il codice della sessione; Folder la cartella in cui è stata aperta,
/// come la scrive Claude Code; GitBranch il ramo git prevalente, vuoto se non c'è; ScriptVersion la versione della misura.
/// Title è il titolo della sessione letto dalla trascrizione, facoltativo: vuoto vale nessuno, oltre i 200 caratteri si taglia.
/// </summary>
public sealed record MachineSessionDraft(
    string SessionId, string Folder, string? GitBranch, IReadOnlyList<MachineInterval> Intervals, string ScriptVersion, string? Title = null);

/// <summary>Esito di una registrazione: sessioni sostituite o create e intervalli scritti.</summary>
public sealed record MachineSessionsRecorded(int Sessions, int Intervals);

/// <summary>Intervallo come lo vede chi legge, nel fuso dell'utente.</summary>
public sealed record MachineIntervalView(string Start, string End, long Seconds);

/// <summary>
/// Sessione registrata, limitata agli intervalli che iniziano nel periodo richiesto. ProjectIds sono i progetti abbinati
/// alla cartella, vuoto se la cartella è da abbinare; ProjectName e ClientName i loro nomi uniti da « + », null senza
/// progetti. Date è il giorno del primo intervallo; Start ed End aprono e chiudono gli intervalli mostrati; Seconds è la
/// loro durata. RecordedAt è l'ultima registrazione, nel fuso dell'utente.
/// </summary>
public sealed record MachineSessionView(
    string SessionId,
    string Folder,
    string GitBranch,
    IReadOnlyList<long> ProjectIds,
    string? ProjectName,
    string? ClientName,
    string Date,
    string Start,
    string End,
    long Seconds,
    decimal Hours,
    IReadOnlyList<MachineIntervalView> Intervals,
    string ScriptVersion,
    string RecordedAt);

/// <summary>Progetto abbinato a una cartella di lavoro; ClientPersonal dice se il suo cliente è personale.</summary>
public sealed record MachineFolderProject(long ProjectId, string ProjectName, string? ClientName, bool ClientPersonal);

/// <summary>
/// Cartella di lavoro abbinata a uno o più progetti alla pari, in ordine di nome: vale per la cartella e per tutte quelle che
/// contiene. Le ore macchina della cartella vanno al gruppo dei suoi progetti.
/// </summary>
public sealed record MachineFolderLink(long Id, string Folder, IReadOnlyList<MachineFolderProject> Projects);

/// <summary>
/// Cartella con sessioni registrate e nessun abbinamento, con il tempo totale e il primo e l'ultimo giorno. Temporary dice
/// se è una cartella temporanea (non si abbina mai); Anomaly se è temporanea, usata in più giorni e non ignorata, cioè se sta
/// diventando la cartella di un progetto vero e il lavoro va spostato in una cartella vera. Dismissed dice se l'utente ha chiesto
/// di non vedere più la segnalazione della cartella; Titles sono i titoli delle sue sessioni, dalla più recente, al massimo 5.
/// </summary>
public sealed record UnmatchedFolder(
    string Folder,
    int Sessions,
    long Seconds,
    decimal Hours,
    string FirstDate,
    string LastDate,
    bool Temporary,
    bool Anomaly,
    bool Dismissed,
    IReadOnlyList<string> Titles);

/// <summary>
/// Riga del confronto per giorno e gruppo di progetti (i progetti di una cartella, spesso uno solo). ProjectIds vuoto: la
/// riga è una cartella da abbinare (Folder) e non ha ore uomo; Temporary dice se quella cartella è temporanea, quindi da non
/// abbinare. ProjectName e ClientName sono i nomi uniti da « + ».
/// MachineSeconds è l'unione degli intervalli delle sessioni del gruppo in quel giorno; HumanSeconds la somma delle voci dei
/// suoi progetti, fatturabili o no, ognuna contata in una sola riga del giorno. Uncovered segnala un giorno «scoperto»: ore
/// macchina sopra la soglia, nessuna ora uomo su nessun progetto del gruppo, almeno un progetto non personale e riga non
/// ignorata. Dismissed dice che l'utente ha chiesto di non vedere più quel giorno per tutti i progetti della riga.
/// </summary>
public sealed record MachineComparisonLine(
    string Date,
    IReadOnlyList<long> ProjectIds,
    string? ProjectName,
    string? ClientName,
    string? Folder,
    int Sessions,
    long MachineSeconds,
    decimal MachineHours,
    long HumanSeconds,
    decimal HumanHours,
    bool Uncovered,
    bool Temporary,
    bool Dismissed);

/// <summary>Confronto ore macchina e ore uomo di un periodo, estremi inclusi, per giorno e gruppo di progetti.</summary>
public sealed record MachineComparison(string From, string To, bool OnlyUncovered, int MinimumMinutes, IReadOnlyList<MachineComparisonLine> Lines);

/// <summary>
/// Ore macchina in secondi per giorno (AAAA-MM-GG, nel fuso dell'utente), calcolate come il confronto: ogni intervallo conta
/// per intero nel giorno in cui comincia e gli intervalli di un giorno si uniscono. Projects dà, per ogni progetto richiesto
/// con ore macchina, l'unione degli intervalli di tutte le cartelle a cui è abbinato; Union l'unione degli intervalli di tutti
/// i progetti richiesti insieme, così una cartella condivisa conta una volta sola.
/// </summary>
public sealed record MachineProjectDays(
    IReadOnlyDictionary<long, IReadOnlyDictionary<string, long>> Projects, IReadOnlyDictionary<string, long> Union);

/// <summary>
/// Registra, legge e cancella le ore macchina, gestisce gli abbinamenti fra cartelle e progetti (uno o più per cartella) e
/// le segnalazioni ignorate (giorni scoperti e cartelle temporanee). texts dà i messaggi delle regole violate.
/// </summary>
public sealed class MachineHoursService(
    Database database, TimeEntryService entries, TimeConverter time, TimeProvider clock, IStringLocalizer<DomainTexts> texts)
{
    /// <summary>Soglia predefinita, in minuti, sotto la quale un giorno con ore macchina e senza ore uomo non è «scoperto».</summary>
    public const int DefaultMinimumMinutes = 15;

    private const int MaxIdLength = 200;
    private const int MaxFolderLength = 1000;
    private const int MaxBranchLength = 300;
    private const int MaxVersionLength = 50;
    private const int MaxTitleLength = 200;
    private const int MaxTitlesPerFolder = 5;

    /// <summary>
    /// Registra le sessioni indicate, tutte o nessuna: per ognuna la sessione si crea o si aggiorna e i suoi intervalli
    /// sostituiscono i precedenti. Ripetere lo stesso invio non crea doppioni. Un invio senza titolo lascia quello già
    /// registrato: gli script precedenti al titolo non lo cancellano.
    /// </summary>
    public async Task<MachineSessionsRecorded> RecordAsync(IReadOnlyList<MachineSessionDraft> sessions, CancellationToken cancellationToken)
    {
        var prepared = sessions.Select(Prepare).ToList();
        var recordedAt = TimeConverter.ToStorage(clock.GetUtcNow());

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var session in prepared)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO machine_sessions (session_id, folder, git_branch, script_version, recorded_at, title)
                VALUES (@SessionId, @Folder, @GitBranch, @ScriptVersion, @RecordedAt, @Title)
                ON CONFLICT (session_id) DO UPDATE SET folder = excluded.folder, git_branch = excluded.git_branch,
                    script_version = excluded.script_version, recorded_at = excluded.recorded_at,
                    title = COALESCE(excluded.title, machine_sessions.title)
                """,
                new { session.SessionId, session.Folder, session.GitBranch, session.ScriptVersion, RecordedAt = recordedAt, session.Title },
                transaction,
                cancellationToken: cancellationToken));
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM machine_intervals WHERE session_id = @SessionId", new { session.SessionId }, transaction, cancellationToken: cancellationToken));
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO machine_intervals (session_id, start_at, end_at) VALUES (@SessionId, @StartAt, @EndAt)",
                session.Intervals.Select(interval => new { session.SessionId, interval.StartAt, interval.EndAt }),
                transaction,
                cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
        return new MachineSessionsRecorded(prepared.Count, prepared.Sum(session => session.Intervals.Count));
    }

    /// <summary>
    /// Sessioni con almeno un intervallo che inizia nel periodo, estremi inclusi, dalla più recente; ognuna mostra solo gli
    /// intervalli del periodo. Con <paramref name="projectId"/> solo le sessioni la cui cartella è abbinata anche a quel progetto.
    /// </summary>
    public async Task<IReadOnlyList<MachineSessionView>> ListSessionsAsync(DateOnly from, DateOnly to, long? projectId, CancellationToken cancellationToken)
    {
        RequireOrdered(from, to);
        await using var connection = await database.OpenAsync(cancellationToken);
        var resolver = await LoadResolverAsync(connection, cancellationToken);
        var rows = await LoadIntervalsAsync(connection, from, to, cancellationToken);

        // Le righe arrivano in ordine di inizio: il primo intervallo di ogni gruppo è il più vecchio.
        return rows
            .GroupBy(row => row.SessionId)
            .Select(group => (Rows: group.ToList(), Link: resolver.Resolve(group.First().Folder)))
            .Where(item => projectId is null || item.Link?.Projects.Any(project => project.ProjectId == projectId) == true)
            .OrderByDescending(item => item.Rows[0].StartAt, StringComparer.Ordinal)
            .Select(item =>
            {
                var first = item.Rows[0];
                var seconds = UnionSeconds(item.Rows);
                return new MachineSessionView(
                    first.SessionId,
                    first.Folder,
                    first.GitBranch,
                    ProjectIds(item.Link?.Projects ?? []),
                    GroupName(item.Link?.Projects ?? []),
                    GroupClients(item.Link?.Projects ?? []),
                    time.LocalDate(first.StartAt),
                    time.ToDisplay(first.StartAt),
                    time.ToDisplay(item.Rows.Select(row => row.EndAt).Max(StringComparer.Ordinal)!),
                    seconds,
                    Durations.ToHours(seconds),
                    item.Rows.Select(row => new MachineIntervalView(time.ToDisplay(row.StartAt), time.ToDisplay(row.EndAt), Seconds(row))).ToList(),
                    first.ScriptVersion,
                    time.ToDisplay(first.RecordedAt));
            })
            .ToList();
    }

    /// <summary>Cancella una sessione e i suoi intervalli. Se la trascrizione esiste ancora, il prossimo giro dello script la registra di nuovo.</summary>
    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        if (await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM machine_sessions WHERE session_id = @SessionId", new { SessionId = sessionId }, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts["Machine_SessionNotFound", sessionId]);
        }
    }

    /// <summary>
    /// Confronto per giorno e gruppo di progetti. Il gruppo è l'insieme dei progetti della cartella che copre la sessione, di
    /// solito uno solo; cartelle diverse con gli stessi progetti fanno un solo gruppo. Ore macchina: unione degli intervalli
    /// delle sessioni del gruppo, assegnati al giorno in cui iniziano. Ore uomo: voci che iniziano quel giorno, fatturabili o
    /// no, sommate per i progetti del gruppo; le voci di un progetto contano in una sola riga del giorno, quella del gruppo più
    /// piccolo che lo contiene (a parità, il primo per nome), e senza ore macchina compaiono nella riga del solo progetto.
    /// Le cartelle senza abbinamento compaiono come righe senza progetti. Con <paramref name="onlyUncovered"/> restano solo i
    /// giorni scoperti: almeno <paramref name="minimumMinutes"/> minuti di ore macchina, nessuna ora uomo su nessun progetto
    /// del gruppo e almeno un progetto non personale (per i progetti personali bastano le ore macchina). Un giorno ignorato
    /// per tutti i progetti della riga (<see cref="DismissDayAsync"/>) resta nell'elenco con Dismissed e non è mai scoperto.
    /// Con <paramref name="folder"/> (la cartella di lavoro di chi chiede) restano solo le righe dei progetti della cartella
    /// abbinata più lunga che la contiene: nessuna riga se la cartella non è abbinata. Il filtro si applica a confronto fatto,
    /// quindi le ore uomo di ogni riga sono le stesse del confronto completo.
    /// </summary>
    public async Task<MachineComparison> CompareAsync(
        DateOnly from, DateOnly to, bool onlyUncovered, int minimumMinutes, string? folder, CancellationToken cancellationToken)
    {
        RequireOrdered(from, to);
        if (minimumMinutes < 0)
        {
            throw new DomainRuleException(texts["Machine_NegativeThreshold"]);
        }

        List<IntervalRow> rows;
        FolderResolver resolver;
        HashSet<(string Date, long ProjectId)> dismissed;
        await using (var connection = await database.OpenAsync(cancellationToken))
        {
            resolver = await LoadResolverAsync(connection, cancellationToken);
            rows = await LoadIntervalsAsync(connection, from, to, cancellationToken);
            dismissed = (await connection.QueryAsync<(string Day, long ProjectId)>(new CommandDefinition(
                "SELECT day, project_id FROM machine_dismissed_days WHERE day >= @From AND day <= @To",
                new { From = Format(from), To = Format(to) },
                cancellationToken: cancellationToken))).ToHashSet();
        }

        // Una riga è ignorata se lo sono tutti i suoi progetti per quel giorno; una cartella da abbinare non lo è mai.
        bool IsDismissed(string date, IReadOnlyList<long> projectIds) =>
            projectIds.Count > 0 && projectIds.All(projectId => dismissed.Contains((date, projectId)));

        // Un gruppo per giorno e insieme di progetti; una cartella da abbinare fa gruppo a sé, con la sua forma di confronto.
        var machine = rows
            .Select(row => (Row: row, Link: resolver.Resolve(row.Folder)))
            .GroupBy(item => (Date: time.LocalDate(item.Row.StartAt), Key: item.Link is null ? $"f:{FolderKey(item.Row.Folder)}" : $"p:{string.Join(',', ProjectIds(item.Link.Projects).Order())}"))
            .Select(group => new MachineGroup(
                group.Key.Date,
                group.First().Link?.Projects ?? [],
                group.First().Row.Folder,
                group.Select(item => item.Row.SessionId).Distinct().Count(),
                UnionSeconds(group.Select(item => item.Row))))
            .ToList();

        var human = (await entries.ListAllAsync(new TimeEntryFilter(from, to), cancellationToken))
            .Where(entry => entry.ProjectId is not null)
            .GroupBy(entry => (Date: time.LocalDate(DateTimeOffset.Parse(entry.Start, CultureInfo.InvariantCulture)), ProjectId: entry.ProjectId!.Value))
            .ToDictionary(group => group.Key, group => (Entry: group.First(), Seconds: group.Sum(entry => entry.DurationSeconds)));

        var lines = new List<MachineComparisonLine>();
        var humanSeconds = new long[machine.Count];
        foreach (var (key, value) in human)
        {
            var target = machine
                .Select((group, index) => (Group: group, Index: index))
                .Where(item => item.Group.Date == key.Date && item.Group.Projects.Any(project => project.ProjectId == key.ProjectId))
                .OrderBy(item => item.Group.Projects.Count)
                .ThenBy(item => GroupName(item.Group.Projects), StringComparer.CurrentCultureIgnoreCase)
                .Select(item => (int?)item.Index)
                .FirstOrDefault();
            if (target is int index)
            {
                humanSeconds[index] += value.Seconds;
            }
            else
            {
                lines.Add(new MachineComparisonLine(
                    key.Date, [key.ProjectId], value.Entry.ProjectName, value.Entry.ClientName, null, 0, 0, 0m, value.Seconds, Durations.ToHours(value.Seconds), false, false,
                    IsDismissed(key.Date, [key.ProjectId])));
            }
        }

        var threshold = minimumMinutes * 60L;
        for (var index = 0; index < machine.Count; index++)
        {
            var group = machine[index];
            var linked = group.Projects.Count > 0;
            var projectIds = ProjectIds(group.Projects);
            var lineDismissed = IsDismissed(group.Date, projectIds);
            // Il segno guarda le ore uomo di ogni progetto del gruppo, anche quelle contate nella riga di un altro gruppo.
            var uncovered = linked
                && !lineDismissed
                && group.Seconds >= threshold
                && !group.Projects.All(project => project.ClientPersonal)
                && !group.Projects.Any(project => human.GetValueOrDefault((group.Date, project.ProjectId)).Seconds > 0);
            lines.Add(new MachineComparisonLine(
                group.Date,
                projectIds,
                GroupName(group.Projects),
                GroupClients(group.Projects),
                linked ? null : group.Folder,
                group.Sessions,
                group.Seconds,
                Durations.ToHours(group.Seconds),
                humanSeconds[index],
                Durations.ToHours(humanSeconds[index]),
                uncovered,
                !linked && IsTemporaryFolder(group.Folder),
                lineDismissed));
        }

        // Filtro per cartella: i progetti della cartella abbinata che la contiene, nessuno se non è abbinata.
        HashSet<long>? folderProjects = null;
        if (!string.IsNullOrWhiteSpace(folder))
        {
            folderProjects = (resolver.Resolve(folder)?.Projects ?? []).Select(project => project.ProjectId).ToHashSet();
        }

        var selected = lines
            .Where(line => folderProjects is null || line.ProjectIds.Any(folderProjects.Contains))
            .Where(line => !onlyUncovered || line.Uncovered)
            .OrderBy(line => line.Date, StringComparer.Ordinal)
            .ThenBy(line => line.ProjectIds.Count == 0)
            .ThenBy(line => line.ProjectName ?? line.Folder, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new MachineComparison(Format(from), Format(to), onlyUncovered, minimumMinutes, selected);
    }

    /// <summary>Cartelle abbinate, in ordine di cartella, ognuna con i suoi progetti.</summary>
    public async Task<IReadOnlyList<MachineFolderLink>> ListLinksAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        return await QueryLinksAsync(connection, null, cancellationToken);
    }

    /// <summary>
    /// Ore macchina per progetto e giorno nel periodo, estremi inclusi, per i soli progetti indicati, più la loro unione per
    /// giorno. I progetti si ricavano dalla cartella come nel confronto (vince l'abbinamento più lungo), che resta invariato.
    /// </summary>
    public async Task<MachineProjectDays> ListProjectDaysAsync(
        DateOnly from, DateOnly to, IReadOnlyCollection<long> projectIds, CancellationToken cancellationToken)
    {
        RequireOrdered(from, to);
        var wanted = projectIds.ToHashSet();
        List<IntervalRow> rows;
        FolderResolver resolver;
        await using (var connection = await database.OpenAsync(cancellationToken))
        {
            resolver = await LoadResolverAsync(connection, cancellationToken);
            rows = await LoadIntervalsAsync(connection, from, to, cancellationToken);
        }

        var attributed = rows
            .Select(row => (Row: row, Date: time.LocalDate(row.StartAt),
                ProjectIds: (resolver.Resolve(row.Folder)?.Projects ?? []).Select(project => project.ProjectId).Where(wanted.Contains).ToList()))
            .Where(item => item.ProjectIds.Count > 0)
            .ToList();
        var projects = attributed
            .SelectMany(item => item.ProjectIds.Select(projectId => (ProjectId: projectId, item.Date, item.Row)))
            .GroupBy(item => item.ProjectId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyDictionary<string, long>)group.GroupBy(item => item.Date).ToDictionary(day => day.Key, day => UnionSeconds(day.Select(item => item.Row))));
        var union = attributed
            .GroupBy(item => item.Date)
            .ToDictionary(day => day.Key, day => UnionSeconds(day.Select(item => item.Row)));
        return new MachineProjectDays(projects, union);
    }

    /// <summary>
    /// Ultimo giorno con ore macchina (AAAA-MM-GG, nel fuso dell'utente) di ogni progetto che ne ha, su tutto lo storico: il
    /// giorno in cui comincia l'ultimo intervallo delle sessioni le cui cartelle sono abbinate al progetto.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, string>> LastMachineDaysAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var resolver = await LoadResolverAsync(connection, cancellationToken);
        var sessions = await connection.QueryAsync<(string Folder, string LastStart)>(new CommandDefinition(
            """
            SELECT s.folder, MAX(i.start_at)
            FROM machine_intervals i JOIN machine_sessions s ON s.session_id = i.session_id
            GROUP BY s.session_id
            """,
            cancellationToken: cancellationToken));
        return sessions
            .SelectMany(session => (resolver.Resolve(session.Folder)?.Projects ?? []).Select(project => (project.ProjectId, session.LastStart)))
            .GroupBy(item => item.ProjectId)
            .ToDictionary(group => group.Key, group => time.LocalDate(group.Select(item => item.LastStart).Max(StringComparer.Ordinal)!));
    }

    /// <summary>
    /// Progetti di una cartella di lavoro: l'abbinamento della cartella più lunga che la contiene, come nel confronto, a parte
    /// maiuscole e barre; null se nessun abbinamento la copre.
    /// </summary>
    public async Task<MachineFolderLink?> ResolveFolderAsync(string folder, CancellationToken cancellationToken)
    {
        var written = RequireFolder(folder);
        await using var connection = await database.OpenAsync(cancellationToken);
        return (await LoadResolverAsync(connection, cancellationToken)).Resolve(written);
    }

    /// <summary>
    /// Aggiunge un progetto agli abbinamenti di una cartella, creandone l'abbinamento se manca; se la cartella, a parte maiuscole
    /// e barre, è già abbinata, il progetto si aggiunge agli altri, e se c'è già non cambia nulla. Vale anche per le sessioni
    /// già registrate e per le cartelle contenute, salvo un abbinamento più specifico. Restituisce la cartella con i suoi progetti.
    /// </summary>
    public async Task<MachineFolderLink> LinkFolderAsync(string folder, long projectId, CancellationToken cancellationToken)
    {
        var written = RequireFolder(folder);
        if (IsTemporaryFolder(written))
        {
            throw new DomainRuleException(texts["Machine_TemporaryFolder"]);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        if (await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM projects WHERE id = @Id", new { Id = projectId }, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts["Project_NotFound", projectId]);
        }

        // machine_folders.project_id si scrive solo alla nascita della cartella: le letture usano machine_folder_projects.
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO machine_folders (folder, folder_key, project_id) VALUES (@Folder, @FolderKey, @ProjectId)
            ON CONFLICT (folder_key) DO UPDATE SET folder = excluded.folder
            RETURNING id
            """,
            new { Folder = written, FolderKey = FolderKey(written), ProjectId = projectId },
            transaction,
            cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO machine_folder_projects (folder_id, project_id) VALUES (@Id, @ProjectId) ON CONFLICT DO NOTHING",
            new { Id = id, ProjectId = projectId },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return (await QueryLinksAsync(connection, id, cancellationToken)).Single();
    }

    /// <summary>
    /// Toglie un progetto dagli abbinamenti di una cartella. Con l'ultimo progetto sparisce l'abbinamento della cartella e le
    /// sue sessioni tornano da abbinare, salvo un abbinamento più generale; nessuna ora si perde.
    /// </summary>
    public async Task UnlinkProjectAsync(long folderId, long projectId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var parameters = new { FolderId = folderId, ProjectId = projectId };
        if (await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM machine_folder_projects WHERE folder_id = @FolderId AND project_id = @ProjectId", parameters, transaction, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts["Machine_ProjectNotLinked", projectId, folderId]);
        }

        // La colonna project_id resta su un progetto ancora abbinato: il suo ON DELETE CASCADE non deve portarsi via la cartella.
        var remaining = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT MIN(project_id) FROM machine_folder_projects WHERE folder_id = @FolderId", parameters, transaction, cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition(
            remaining is null
                ? "DELETE FROM machine_folders WHERE id = @FolderId"
                : "UPDATE machine_folders SET project_id = @Remaining WHERE id = @FolderId AND project_id = @ProjectId",
            new { FolderId = folderId, ProjectId = projectId, Remaining = remaining },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Cancella l'abbinamento di una cartella con tutti i suoi progetti: le sessioni della cartella tornano da abbinare, salvo
    /// un abbinamento più generale.
    /// </summary>
    public async Task DeleteLinkAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        if (await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM machine_folders WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts["Machine_LinkNotFound", id]);
        }
    }

    /// <summary>
    /// Cartelle delle sessioni registrate che nessun abbinamento copre, con il tempo totale (unione degli intervalli), dalla
    /// più recente. Le varianti della stessa cartella (maiuscole, barre) sono una sola riga. Le cartelle temporanee ci sono,
    /// segnate, perché le loro ore restano registrate; con lavoro in più giorni sono un'anomalia da segnalare, salvo che l'utente
    /// l'abbia ignorata (<see cref="DismissFolderAsync"/>). Ogni cartella porta i titoli delle sue sessioni, per riconoscere il
    /// lavoro fatto. Con <paramref name="folder"/> (la cartella di lavoro di chi chiede) restano solo la cartella stessa e
    /// quelle che la contengono o che contiene, a parte maiuscole e barre.
    /// </summary>
    public async Task<IReadOnlyList<UnmatchedFolder>> ListUnmatchedFoldersAsync(string? folder, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var resolver = await LoadResolverAsync(connection, cancellationToken);
        var rows = (await connection.QueryAsync<IntervalRow>(new CommandDefinition(
            $"{IntervalSelect} ORDER BY i.start_at", cancellationToken: cancellationToken))).ToList();
        var dismissed = (await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT folder_key FROM machine_dismissed_folders", cancellationToken: cancellationToken))).ToHashSet(StringComparer.Ordinal);
        var filterKey = string.IsNullOrWhiteSpace(folder) ? null : FolderKey(folder);

        return rows
            .Where(row => resolver.Resolve(row.Folder) is null)
            .GroupBy(row => FolderKey(row.Folder))
            .Where(group => filterKey is null
                || group.Key == filterKey
                || group.Key.StartsWith(filterKey + "/", StringComparison.Ordinal)
                || filterKey.StartsWith(group.Key + "/", StringComparison.Ordinal))
            .Select(group =>
            {
                var seconds = UnionSeconds(group);
                var firstDate = time.LocalDate(group.First().StartAt);
                var lastDate = time.LocalDate(group.Last().StartAt);
                var temporary = IsTemporaryFolder(group.First().Folder);
                var folderDismissed = dismissed.Contains(group.Key);
                // Titoli dalla sessione più recente, cioè da quella il cui ultimo intervallo inizia più tardi.
                var titles = group
                    .GroupBy(row => row.SessionId)
                    .OrderByDescending(session => session.Max(row => row.StartAt), StringComparer.Ordinal)
                    .Select(session => session.First().Title)
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal)
                    .Take(MaxTitlesPerFolder)
                    .ToList();
                return new UnmatchedFolder(
                    group.First().Folder,
                    group.Select(row => row.SessionId).Distinct().Count(),
                    seconds,
                    Durations.ToHours(seconds),
                    firstDate,
                    lastDate,
                    temporary,
                    temporary && firstDate != lastDate && !folderDismissed,
                    folderDismissed,
                    titles);
            })
            .OrderByDescending(folder => folder.LastDate, StringComparer.Ordinal)
            .ThenBy(folder => folder.Folder, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Ignora un giorno scoperto per i progetti indicati, di norma tutti quelli della riga: da qui la riga di quel giorno non è
    /// più scoperta, ma resta nel confronto con il segno. Ignorare di nuovo non cambia nulla. Un progetto inesistente o un
    /// elenco vuoto si rifiutano.
    /// </summary>
    public async Task DismissDayAsync(DateOnly day, IReadOnlyList<long> projectIds, CancellationToken cancellationToken)
    {
        var ids = RequireProjectIds(projectIds);
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireProjectsAsync(connection, ids, cancellationToken);
        var createdAt = TimeConverter.ToStorage(clock.GetUtcNow());
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO machine_dismissed_days (day, project_id, created_at) VALUES (@Day, @ProjectId, @CreatedAt) ON CONFLICT DO NOTHING",
            ids.Select(projectId => new { Day = Format(day), ProjectId = projectId, CreatedAt = createdAt }),
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Torna a segnalare un giorno ignorato per i progetti indicati. Se non era ignorato non cambia nulla; un progetto
    /// inesistente o un elenco vuoto si rifiutano.
    /// </summary>
    public async Task RestoreDayAsync(DateOnly day, IReadOnlyList<long> projectIds, CancellationToken cancellationToken)
    {
        var ids = RequireProjectIds(projectIds);
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireProjectsAsync(connection, ids, cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM machine_dismissed_days WHERE day = @Day AND project_id IN @Ids",
            new { Day = Format(day), Ids = ids },
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Ignora la segnalazione di una cartella, a parte maiuscole e barre: da qui una cartella temporanea usata in più giorni
    /// non è più un'anomalia, ma resta nell'elenco con il segno. Ignorare di nuovo non cambia nulla.
    /// </summary>
    public async Task DismissFolderAsync(string folder, CancellationToken cancellationToken)
    {
        var written = RequireFolder(folder);
        await using var connection = await database.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO machine_dismissed_folders (folder_key, folder, created_at) VALUES (@FolderKey, @Folder, @CreatedAt) ON CONFLICT DO NOTHING",
            new { FolderKey = FolderKey(written), Folder = written, CreatedAt = TimeConverter.ToStorage(clock.GetUtcNow()) },
            cancellationToken: cancellationToken));
    }

    /// <summary>Torna a segnalare una cartella ignorata, a parte maiuscole e barre. Se non era ignorata non cambia nulla.</summary>
    public async Task RestoreFolderAsync(string folder, CancellationToken cancellationToken)
    {
        var written = RequireFolder(folder);
        await using var connection = await database.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM machine_dismissed_folders WHERE folder_key = @FolderKey",
            new { FolderKey = FolderKey(written) },
            cancellationToken: cancellationToken));
    }

    // Progetti di un giorno da ignorare o ripristinare, senza ripetizioni; almeno uno.
    private List<long> RequireProjectIds(IReadOnlyList<long>? projectIds)
    {
        var ids = (projectIds ?? []).Distinct().ToList();
        if (ids.Count == 0)
        {
            throw new DomainRuleException(texts["Projects_Required"]);
        }

        return ids;
    }

    // Rifiuta l'operazione se uno dei progetti non esiste, nominando quelli mancanti: un messaggio per un progetto solo e uno
    // per più progetti, scritti per intero in ogni lingua.
    private async Task RequireProjectsAsync(SqliteConnection connection, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        var existing = (await connection.QueryAsync<long>(new CommandDefinition(
            "SELECT id FROM projects WHERE id IN @Ids", new { Ids = ids }, cancellationToken: cancellationToken))).ToHashSet();
        var missing = ids.Where(id => !existing.Contains(id)).ToList();
        if (missing.Count > 0)
        {
            throw new DomainRuleException(missing.Count == 1
                ? texts["Project_NotFound", missing[0]]
                : texts["Projects_NotFound", string.Join(", ", missing)]);
        }
    }

    /// <summary>
    /// Forma di confronto di una cartella: barre «/», senza barra finale, in minuscolo. Claude Code scrive la stessa cartella
    /// a volte con «d:\» e a volte con «D:\».
    /// </summary>
    public static string FolderKey(string folder) => folder.Trim().Replace('\\', '/').TrimEnd('/').ToLowerInvariant();

    /// <summary>
    /// Dice se una cartella è temporanea: la cartella di appoggio di una sessione di Claude Code (sotto la cartella dei file
    /// temporanei di Windows) o un'area di prova di Claude Desktop aperta senza scegliere una cartella. Le sue ore restano
    /// registrate, ma non si abbina mai a un progetto.
    /// </summary>
    public static bool IsTemporaryFolder(string folder)
    {
        var key = FolderKey(folder) + "/";
        return key.Contains("/appdata/local/temp/", StringComparison.Ordinal) || key.Contains("/scratch-workspaces/", StringComparison.Ordinal);
    }

    private const string IntervalSelect = """
        SELECT s.session_id, s.folder, s.git_branch, s.script_version, s.recorded_at, s.title, i.start_at, i.end_at
        FROM machine_intervals i JOIN machine_sessions s ON s.session_id = i.session_id
        """;

    private async Task<List<IntervalRow>> LoadIntervalsAsync(SqliteConnection connection, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        (await connection.QueryAsync<IntervalRow>(new CommandDefinition(
            $"{IntervalSelect} WHERE i.start_at >= @From AND i.start_at < @To ORDER BY i.start_at",
            new { From = time.StartOfDay(from), To = time.StartOfDay(to.AddDays(1)) },
            cancellationToken: cancellationToken))).ToList();

    private static async Task<FolderResolver> LoadResolverAsync(SqliteConnection connection, CancellationToken cancellationToken) =>
        new(await QueryLinksAsync(connection, null, cancellationToken));

    // Cartelle abbinate con i loro progetti, tutte o solo quella indicata. I progetti vengono solo da machine_folder_projects:
    // machine_folders.project_id serve al vincolo con i progetti e non si legge.
    private static async Task<IReadOnlyList<MachineFolderLink>> QueryLinksAsync(SqliteConnection connection, long? folderId, CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<LinkRow>(new CommandDefinition(
            """
            SELECT f.id AS FolderId, f.folder AS Folder, p.id AS ProjectId, p.name AS ProjectName, c.name AS ClientName,
                COALESCE(c.personal, 0) AS ClientPersonal
            FROM machine_folders f
            JOIN machine_folder_projects fp ON fp.folder_id = f.id
            JOIN projects p ON p.id = fp.project_id
            LEFT JOIN clients c ON c.id = p.client_id
            WHERE @FolderId IS NULL OR f.id = @FolderId
            ORDER BY f.folder_key, f.id
            """,
            new { FolderId = folderId },
            cancellationToken: cancellationToken));
        return rows
            .GroupBy(row => row.FolderId)
            .Select(group => new MachineFolderLink(
                group.Key,
                group.First().Folder,
                group.Select(row => new MachineFolderProject(row.ProjectId, row.ProjectName, row.ClientName, row.ClientPersonal))
                    .OrderBy(project => project.ProjectName, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(project => project.ProjectId)
                    .ToList()))
            .ToList();
    }

    private static List<long> ProjectIds(IEnumerable<MachineFolderProject> projects) => projects.Select(project => project.ProjectId).ToList();

    // Nome di un gruppo: i nomi dei progetti uniti da « + », null senza progetti (cartella da abbinare).
    private static string? GroupName(IReadOnlyList<MachineFolderProject> projects) =>
        projects.Count == 0 ? null : string.Join(" + ", projects.Select(project => project.ProjectName));

    // Clienti di un gruppo senza ripetizioni, uniti da « + »; null se nessun progetto ha un cliente.
    private static string? GroupClients(IReadOnlyList<MachineFolderProject> projects)
    {
        var clients = projects.Select(project => project.ClientName).OfType<string>().Distinct().ToList();
        return clients.Count == 0 ? null : string.Join(" + ", clients);
    }

    // Controlla una sessione e converte gli orari nella forma salvata. Un intervallo deve durare almeno un secondo, perché il
    // database conserva gli orari al secondo.
    private PreparedSession Prepare(MachineSessionDraft draft)
    {
        var sessionId = draft.SessionId?.Trim() ?? "";
        if (sessionId.Length is 0 or > MaxIdLength)
        {
            throw new DomainRuleException(texts["Machine_SessionIdRequired", MaxIdLength]);
        }

        var folder = RequireFolder(draft.Folder);
        var branch = draft.GitBranch?.Trim() ?? "";
        if (branch.Length > MaxBranchLength)
        {
            throw new DomainRuleException(texts["Machine_BranchTooLong", MaxBranchLength]);
        }

        var version = draft.ScriptVersion?.Trim() ?? "";
        if (version.Length is 0 or > MaxVersionLength)
        {
            throw new DomainRuleException(texts["Machine_VersionRequired", MaxVersionLength]);
        }

        var intervals = (draft.Intervals ?? []).Select(interval =>
        {
            var start = TimeConverter.ToStorage(time.ParseInstant(interval.Start));
            var end = TimeConverter.ToStorage(time.ParseInstant(interval.End));
            if (string.CompareOrdinal(end, start) <= 0)
            {
                throw new DomainRuleException(texts["Machine_IntervalTooShort", sessionId, interval.Start, interval.End]);
            }

            return new PreparedInterval(start, end);
        }).ToList();
        return new PreparedSession(sessionId, folder, branch, version, intervals, PrepareTitle(draft.Title));
    }

    // Titolo della sessione: spazi tolti, vuoto vale nessuno; un titolo troppo lungo si taglia invece di rifiutare la sessione,
    // perché le ore contano più del titolo.
    private static string? PrepareTitle(string? title)
    {
        var written = title?.Trim() ?? "";
        if (written.Length > MaxTitleLength)
        {
            written = written[..MaxTitleLength].TrimEnd();
        }

        return written.Length == 0 ? null : written;
    }

    private string RequireFolder(string? folder)
    {
        var written = folder?.Trim() ?? "";
        if (FolderKey(written).Length == 0 || written.Length > MaxFolderLength)
        {
            throw new DomainRuleException(texts["Machine_FolderRequired", MaxFolderLength]);
        }

        return written;
    }

    // Durata dell'unione degli intervalli: le parti sovrapposte (sessioni parallele dello stesso progetto) contano una volta.
    private static long UnionSeconds(IEnumerable<IntervalRow> rows)
    {
        long total = 0;
        DateTimeOffset? openStart = null;
        DateTimeOffset openEnd = default;
        foreach (var row in rows.OrderBy(row => row.StartAt, StringComparer.Ordinal))
        {
            var start = TimeConverter.FromStorage(row.StartAt);
            var end = TimeConverter.FromStorage(row.EndAt);
            if (openStart is null || start > openEnd)
            {
                total += openStart is null ? 0 : (long)(openEnd - openStart.Value).TotalSeconds;
                openStart = start;
                openEnd = end;
            }
            else if (end > openEnd)
            {
                openEnd = end;
            }
        }

        return total + (openStart is null ? 0 : (long)(openEnd - openStart.Value).TotalSeconds);
    }

    private static long Seconds(IntervalRow row) =>
        (long)(TimeConverter.FromStorage(row.EndAt) - TimeConverter.FromStorage(row.StartAt)).TotalSeconds;

    private void RequireOrdered(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw new DomainRuleException(texts["Dates_EndBeforeStart"]);
        }
    }

    // Forma AAAA-MM-GG dei giorni salvati e confrontati: invariante e gregoriana, qualunque sia la lingua della richiesta.
    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Trova i progetti di una cartella: vince l'abbinamento della cartella più lunga che la contiene.</summary>
    private sealed class FolderResolver(IReadOnlyList<MachineFolderLink> links)
    {
        private readonly List<(string Key, MachineFolderLink Link)> ordered = links
            .Select(link => (Key: FolderKey(link.Folder), Link: link))
            .OrderByDescending(item => item.Key.Length)
            .ToList();

        public MachineFolderLink? Resolve(string folder)
        {
            var key = FolderKey(folder);
            foreach (var (linkKey, link) in ordered)
            {
                if (key == linkKey || key.StartsWith(linkKey + "/", StringComparison.Ordinal))
                {
                    return link;
                }
            }

            return null;
        }
    }

    // Ore macchina di un giorno per un gruppo di progetti, o per una cartella da abbinare (Projects vuoto).
    private sealed record MachineGroup(string Date, IReadOnlyList<MachineFolderProject> Projects, string Folder, int Sessions, long Seconds);

    private sealed class LinkRow
    {
        public long FolderId { get; set; }
        public string Folder { get; set; } = "";
        public long ProjectId { get; set; }
        public string ProjectName { get; set; } = "";
        public string? ClientName { get; set; }
        public bool ClientPersonal { get; set; }
    }

    private sealed record PreparedInterval(string StartAt, string EndAt);

    private sealed record PreparedSession(string SessionId, string Folder, string GitBranch, string ScriptVersion, IReadOnlyList<PreparedInterval> Intervals, string? Title);

    private sealed class IntervalRow
    {
        public string SessionId { get; set; } = "";
        public string Folder { get; set; } = "";
        public string GitBranch { get; set; } = "";
        public string ScriptVersion { get; set; } = "";
        public string RecordedAt { get; set; } = "";
        public string? Title { get; set; }
        public string StartAt { get; set; } = "";
        public string EndAt { get; set; } = "";
    }
}
