// Copia in Oroclocco tutto ciò che Clockify espone: clienti, progetti, attività, etichette e voci, più il JSON originale.
// Si può ripetere fino al passaggio definitivo: clockify_id evita i doppioni, le voci già fatturate qui non si toccano e
// ciò che esiste solo in Oroclocco resta com'è. Clockify viene soltanto letto.

using System.Data.Common;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Oroclocco.Data;
using Oroclocco.Domain;

namespace Oroclocco.Import;

/// <summary>Conteggi di un tipo di elemento: letti da Clockify, creati e aggiornati in Oroclocco.</summary>
public sealed record ImportCounts(int Read, int Created, int Updated);

/// <summary>
/// Esito dell'importazione. SkippedInvoiced conta le voci già fatturate qui e quindi non aggiornate; i campi Missing le
/// voci importate senza un riferimento che Clockify non ha restituito; EntriesGoneFromClockify le voci importate in
/// passato e oggi assenti da Clockify, che non vengono cancellate.
/// </summary>
public sealed record ImportReport(
    string WorkspaceName,
    ImportCounts Clients,
    ImportCounts Projects,
    ImportCounts Tasks,
    ImportCounts Tags,
    ImportCounts Entries,
    int SkippedInvoiced,
    int MissingProjects,
    int MissingTasks,
    int MissingTags,
    int EntriesGoneFromClockify);

/// <summary>Legge i dati da Clockify e li scrive in un'unica transazione: o entra tutto, o non cambia nulla.</summary>
public sealed class ClockifyImporter(Database database, ClockifyClient clockify, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Esegue l'importazione sullo spazio di lavoro attivo dell'utente a cui appartiene la chiave.</summary>
    public async Task<ImportReport> ImportAsync(CancellationToken cancellationToken)
    {
        // Tutta la rete prima della transazione, per non tenere bloccato il database durante le chiamate.
        var user = await clockify.GetAsync("/user", cancellationToken);
        var userId = user.GetProperty("id").GetString()!;
        var workspaceId = user.GetProperty("activeWorkspace").GetString()!;
        var workspace = await clockify.GetAsync($"/workspaces/{workspaceId}", cancellationToken);
        var root = $"/workspaces/{workspaceId}";

        var clientItems = await GetBothAsync($"{root}/clients", "archived=true", cancellationToken);
        var projectItems = await clockify.GetAllPagesAsync($"{root}/projects", null, cancellationToken);
        var tagItems = await GetBothAsync($"{root}/tags", "archived=true", cancellationToken);
        var taskItems = new List<JsonElement>();
        foreach (var project in projectItems)
        {
            taskItems.AddRange(await GetBothAsync($"{root}/projects/{Id(project)}/tasks", "is-active=false", cancellationToken));
        }

        var entryItems = await clockify.GetAllPagesAsync($"{root}/user/{userId}/time-entries", null, cancellationToken);

        var entries = entryItems.Select(item => item.Deserialize<ClockifyEntry>(Json)!).ToList();

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var now = TimeConverter.ToStorage(clock.GetUtcNow());
        await SaveRawAsync(connection, transaction, "user", [user], now, cancellationToken);
        await SaveRawAsync(connection, transaction, "workspace", [workspace], now, cancellationToken);
        await SaveRawAsync(connection, transaction, "client", clientItems, now, cancellationToken);
        await SaveRawAsync(connection, transaction, "project", projectItems, now, cancellationToken);
        await SaveRawAsync(connection, transaction, "task", taskItems, now, cancellationToken);
        await SaveRawAsync(connection, transaction, "tag", tagItems, now, cancellationToken);
        await SaveRawAsync(connection, transaction, "time_entry", entryItems, now, cancellationToken);

        var (clientIds, clientCounts) = await UpsertAsync(
            connection, transaction, "clients", clientItems.Select(item => item.Deserialize<ClockifyClientRecord>(Json)!), client => client.Id,
            client => new { ClockifyId = client.Id, client.Name, client.Archived, Currency = client.CurrencyCode ?? "EUR", Note = client.Note ?? "", Email = client.Email ?? "", Address = client.Address ?? "" },
            // Denominazione completa, tariffa, segno di cliente personale e colore non esistono su Clockify: restano fuori, così
            // quelli indicati qui non si perdono.
            """
            INSERT INTO clients (clockify_id, name, archived, currency, note, email, address)
            VALUES (@ClockifyId, @Name, @Archived, @Currency, @Note, @Email, @Address)
            ON CONFLICT(clockify_id) DO UPDATE SET name = excluded.name, archived = excluded.archived, currency = excluded.currency,
                note = excluded.note, email = excluded.email, address = excluded.address
            RETURNING id
            """,
            cancellationToken);

        // Clockify tiene la tariffa sulle voci e lascia 0 sui progetti: il progetto prende la tariffa più alta delle sue voci.
        var projectRates = entries
            .Where(entry => entry.ProjectId is not null && entry.HourlyRate is { Amount: > 0 })
            .GroupBy(entry => entry.ProjectId!)
            .ToDictionary(group => group.Key, group => group.Max(entry => entry.HourlyRate!.Amount));

        // Tariffe dei clienti già impostate qui: un progetto nuovo con la stessa tariffa del cliente la eredita, invece di
        // nascere sganciato.
        var clientRates = (await connection.QueryAsync<(long Id, long? Rate)>(new CommandDefinition(
            "SELECT id, hourly_rate_cents FROM clients", transaction: transaction, cancellationToken: cancellationToken)))
            .ToDictionary(client => client.Id, client => client.Rate);

        var (projectIds, projectCounts) = await UpsertAsync(
            connection, transaction, "projects", projectItems.Select(item => item.Deserialize<ClockifyProject>(Json)!), project => project.Id,
            project =>
            {
                long? clientId = project.ClientId is not null && clientIds.TryGetValue(project.ClientId, out var client) ? client : null;
                long? rate = projectRates.TryGetValue(project.Id, out var found) ? found : null;
                long? clientRate = clientId is { } id ? clientRates.GetValueOrDefault(id) : null;
                return new
                {
                    ClockifyId = project.Id,
                    project.Name,
                    ClientId = clientId,
                    Note = project.Note ?? "",
                    project.Archived,
                    project.Billable,
                    HourlyRateCents = rate == clientRate ? null : rate,
                };
            },
            // La tariffa si scrive solo alla creazione: dopo è di Oroclocco, che decide se il progetto la eredita dal cliente
            // o ne ha una propria. Persona di riferimento, denominazione completa e forfait non esistono su Clockify. Il colore
            // di Clockify non si copia: i colori seguono lo schema di Oroclocco, cliente e sfumature.
            """
            INSERT INTO projects (clockify_id, name, client_id, note, archived, billable, hourly_rate_cents)
            VALUES (@ClockifyId, @Name, @ClientId, @Note, @Archived, @Billable, @HourlyRateCents)
            ON CONFLICT(clockify_id) DO UPDATE SET name = excluded.name, client_id = excluded.client_id,
                note = excluded.note, archived = excluded.archived, billable = excluded.billable
            RETURNING id
            """,
            cancellationToken);

        var (taskIds, taskCounts) = await UpsertAsync(
            connection, transaction, "tasks", taskItems.Select(item => item.Deserialize<ClockifyTask>(Json)!), task => task.Id,
            task => new { ClockifyId = task.Id, task.Name, ProjectId = projectIds[task.ProjectId], task.Status, task.Billable },
            """
            INSERT INTO tasks (clockify_id, name, project_id, status, billable)
            VALUES (@ClockifyId, @Name, @ProjectId, @Status, @Billable)
            ON CONFLICT(clockify_id) DO UPDATE SET name = excluded.name, project_id = excluded.project_id, status = excluded.status, billable = excluded.billable
            RETURNING id
            """,
            cancellationToken);

        var (tagIds, tagCounts) = await UpsertAsync(
            connection, transaction, "tags", tagItems.Select(item => item.Deserialize<ClockifyTag>(Json)!), tag => tag.Id,
            tag => new { ClockifyId = tag.Id, tag.Name, tag.Archived },
            """
            INSERT INTO tags (clockify_id, name, archived) VALUES (@ClockifyId, @Name, @Archived)
            ON CONFLICT(clockify_id) DO UPDATE SET name = excluded.name, archived = excluded.archived
            RETURNING id
            """,
            cancellationToken);

        var entryResult = await UpsertEntriesAsync(connection, transaction, entries, projectIds, taskIds, tagIds, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new ImportReport(
            workspace.GetProperty("name").GetString() ?? "",
            clientCounts,
            projectCounts,
            taskCounts,
            tagCounts,
            entryResult.Counts,
            entryResult.SkippedInvoiced,
            entryResult.MissingProjects,
            entryResult.MissingTasks,
            entryResult.MissingTags,
            entryResult.Gone);
    }

    /// <summary>Unisce per id l'elenco normale e quello filtrato, perché la specifica non garantisce che il primo comprenda gli archiviati.</summary>
    private async Task<IReadOnlyList<JsonElement>> GetBothAsync(string path, string filter, CancellationToken cancellationToken)
    {
        var plain = await clockify.GetAllPagesAsync(path, null, cancellationToken);
        var filtered = await clockify.GetAllPagesAsync(path, filter, cancellationToken);
        return plain.Concat(filtered).DistinctBy(Id).ToList();
    }

    private static string Id(JsonElement item) => item.GetProperty("id").GetString()!;

    private static Task SaveRawAsync(
        SqliteConnection connection, DbTransaction transaction, string entity, IEnumerable<JsonElement> items, string importedAt, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO clockify_raw (entity, clockify_id, json, imported_at) VALUES (@Entity, @ClockifyId, @Json, @ImportedAt)
            ON CONFLICT(entity, clockify_id) DO UPDATE SET json = excluded.json, imported_at = excluded.imported_at
            """,
            items.Select(item => new { Entity = entity, ClockifyId = Id(item), Json = item.GetRawText(), ImportedAt = importedAt }).ToList(),
            transaction,
            cancellationToken: cancellationToken));

    private static async Task<(Dictionary<string, long> Ids, ImportCounts Counts)> UpsertAsync<T>(
        SqliteConnection connection,
        DbTransaction transaction,
        string table,
        IEnumerable<T> items,
        Func<T, string> clockifyId,
        Func<T, object> parameters,
        string sql,
        CancellationToken cancellationToken)
    {
        var existing = await ExistingClockifyIdsAsync(connection, transaction, table, cancellationToken);
        var ids = new Dictionary<string, long>();
        var created = 0;
        foreach (var item in items)
        {
            var key = clockifyId(item);
            ids[key] = await connection.ExecuteScalarAsync<long>(new CommandDefinition(sql, parameters(item), transaction, cancellationToken: cancellationToken));
            if (!existing.Contains(key))
            {
                created++;
            }
        }

        return (ids, new ImportCounts(ids.Count, created, ids.Count - created));
    }

    private static async Task<HashSet<string>> ExistingClockifyIdsAsync(
        SqliteConnection connection, DbTransaction transaction, string table, CancellationToken cancellationToken) =>
        (await connection.QueryAsync<string>(new CommandDefinition(
            $"SELECT clockify_id FROM {table} WHERE clockify_id IS NOT NULL", transaction: transaction, cancellationToken: cancellationToken))).ToHashSet();

    private static async Task<EntryResult> UpsertEntriesAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        IReadOnlyList<ClockifyEntry> entries,
        IReadOnlyDictionary<string, long> projectIds,
        IReadOnlyDictionary<string, long> taskIds,
        IReadOnlyDictionary<string, long> tagIds,
        CancellationToken cancellationToken)
    {
        var existing = await ExistingClockifyIdsAsync(connection, transaction, "time_entries", cancellationToken);
        int created = 0, updated = 0, skipped = 0, missingProjects = 0, missingTasks = 0, missingTags = 0;

        foreach (var entry in entries)
        {
            long? projectId = null;
            if (entry.ProjectId is not null && !TryLookup(projectIds, entry.ProjectId, out projectId))
            {
                missingProjects++;
            }

            long? taskId = null;
            if (entry.TaskId is not null && !TryLookup(taskIds, entry.TaskId, out taskId))
            {
                missingTasks++;
            }

            // Il WHERE lascia intatte le voci già fatturate qui: in quel caso RETURNING non produce righe.
            var id = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                """
                INSERT INTO time_entries (clockify_id, description, start_at, end_at, project_id, task_id, billable, type)
                VALUES (@ClockifyId, @Description, @StartAt, @EndAt, @ProjectId, @TaskId, @Billable, @Type)
                ON CONFLICT(clockify_id) DO UPDATE SET description = excluded.description, start_at = excluded.start_at, end_at = excluded.end_at,
                    project_id = excluded.project_id, task_id = excluded.task_id, billable = excluded.billable, type = excluded.type
                WHERE time_entries.fatturato_il IS NULL
                RETURNING id
                """,
                new
                {
                    ClockifyId = entry.Id,
                    Description = entry.Description ?? "",
                    StartAt = TimeConverter.ToStorage(entry.TimeInterval.Start),
                    EndAt = entry.TimeInterval.End is { } end ? TimeConverter.ToStorage(end) : null,
                    ProjectId = projectId,
                    TaskId = taskId,
                    entry.Billable,
                    Type = entry.Type ?? "REGULAR",
                },
                transaction,
                cancellationToken: cancellationToken));

            if (id is not { } entryId)
            {
                skipped++;
                continue;
            }

            if (existing.Contains(entry.Id))
            {
                updated++;
            }
            else
            {
                created++;
            }

            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM time_entry_tags WHERE time_entry_id = @EntryId", new { EntryId = entryId }, transaction, cancellationToken: cancellationToken));

            var known = (entry.TagIds ?? []).Distinct().Where(tagIds.ContainsKey).ToList();
            missingTags += (entry.TagIds ?? []).Distinct().Count() - known.Count;
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO time_entry_tags (time_entry_id, tag_id) VALUES (@EntryId, @TagId)",
                known.Select(tag => new { EntryId = entryId, TagId = tagIds[tag] }).ToList(),
                transaction,
                cancellationToken: cancellationToken));
        }

        var gone = existing.Except(entries.Select(entry => entry.Id)).Count();
        return new EntryResult(new ImportCounts(entries.Count, created, updated), skipped, missingProjects, missingTasks, missingTags, gone);
    }

    private static bool TryLookup(IReadOnlyDictionary<string, long> map, string key, out long? value)
    {
        var found = map.TryGetValue(key, out var id);
        value = found ? id : null;
        return found;
    }

    private sealed record EntryResult(ImportCounts Counts, int SkippedInvoiced, int MissingProjects, int MissingTasks, int MissingTags, int Gone);

    private sealed record ClockifyClientRecord(string Id, string Name, bool Archived, string? CurrencyCode, string? Note, string? Email, string? Address);

    private sealed record ClockifyProject(string Id, string Name, string? ClientId, string? Note, bool Archived, bool Billable);

    private sealed record ClockifyTask(string Id, string Name, string ProjectId, string Status, bool Billable);

    private sealed record ClockifyTag(string Id, string Name, bool Archived);

    private sealed record ClockifyInterval(DateTimeOffset Start, DateTimeOffset? End);

    private sealed record ClockifyMoney(long Amount);

    private sealed record ClockifyEntry(
        string Id, string? Description, ClockifyInterval TimeInterval, string? ProjectId, string? TaskId, string[]? TagIds, bool Billable, string? Type, ClockifyMoney? HourlyRate);
}
