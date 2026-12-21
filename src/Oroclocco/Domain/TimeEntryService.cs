// Regole delle voci di tempo e del timer, condivise da tutte le interfacce. Una voce fatturata viene rifiutata qui con
// un messaggio chiaro; i trigger del database restano la difesa finale. Il timer in corso è una voce senza fine. La nota
// interna si legge e si scrive solo qui: l'esportazione ha le sue query e non la legge mai. I messaggi seguono la lingua
// scelta (Resources/DomainTexts*.resx).

using System.Data.Common;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Elenca, crea, modifica e cancella le voci; avvia e ferma il timer. texts dà i messaggi delle regole violate.</summary>
public sealed class TimeEntryService(Database database, TimeConverter time, TimeProvider clock, IStringLocalizer<DomainTexts> texts)
{
    private const int MaxDescriptionLength = 3000;
    private const int MaxPageSize = 1000;

    private const string FromClause = """
        FROM time_entries e
        LEFT JOIN projects p ON p.id = e.project_id
        LEFT JOIN clients c ON c.id = p.client_id
        LEFT JOIN tasks t ON t.id = e.task_id
        """;

    private const string SelectColumns = """
        SELECT e.id, e.clockify_id, e.description, e.internal_note, e.start_at, e.end_at, e.project_id, p.name AS project_name,
               p.client_id, c.name AS client_name, COALESCE(c.personal, 0) AS client_personal, e.task_id, t.name AS task_name, e.billable,
               p.billing_type AS project_billing_type, e.type,
               e.fatturato_il AS invoiced_on, e.invoice_reference
        """;

    private const string OrderClause = "ORDER BY e.start_at DESC, e.id DESC";

    /// <summary>Una pagina di voci, dalla più recente, con il numero totale di quelle che rispettano i filtri.</summary>
    public async Task<TimeEntryPage> ListAsync(TimeEntryFilter filter, int limit, int offset, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaxPageSize)
        {
            throw new DomainRuleException(texts["Entries_LimitRange", MaxPageSize]);
        }

        if (offset < 0)
        {
            throw new DomainRuleException(texts["Entries_NegativeOffset"]);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        var (where, parameters) = BuildWhere(filter);
        var total = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT COUNT(*) {FromClause} {where}", parameters, cancellationToken: cancellationToken));
        var entries = await QueryViewsAsync(connection, where, parameters, limit, offset, cancellationToken);
        return new TimeEntryPage(entries, total, limit, offset);
    }

    /// <summary>Tutte le voci che rispettano i filtri, senza paginazione: serve ai rapporti.</summary>
    public async Task<IReadOnlyList<TimeEntryView>> ListAllAsync(TimeEntryFilter filter, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var (where, parameters) = BuildWhere(filter);
        return await QueryViewsAsync(connection, where, parameters, limit: -1, offset: 0, cancellationToken);
    }

    /// <summary>
    /// Aggiunge una voce conclusa. Se il fatturabile non è indicato eredita quello del progetto, ma è falso sui progetti di un
    /// cliente personale.
    /// </summary>
    public async Task<TimeEntryView> AddAsync(TimeEntryDraft draft, string start, string end, CancellationToken cancellationToken)
    {
        var startAt = time.ParseInstant(start);
        var endAt = time.ParseInstant(end);
        RequireOrdered(startAt, endAt);
        RequireTexts(draft.Description, draft.InternalNote);

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var id = await InsertAsync(connection, transaction, draft, startAt, endAt, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(connection, id, cancellationToken);
    }

    /// <summary>Modifica una voce non fatturata. Cambiando progetto senza indicare l'attività, l'attività si azzera.</summary>
    public async Task<TimeEntryView> UpdateAsync(long id, TimeEntryPatch patch, CancellationToken cancellationToken)
    {
        RequireTexts(patch.Description, patch.InternalNote);

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var current = await LoadEditableAsync(connection, transaction, id, cancellationToken);

        var startAt = patch.Start is null ? TimeConverter.FromStorage(current.StartAt) : time.ParseInstant(patch.Start);
        DateTimeOffset? endAt = patch.End is null
            ? current.EndAt is null ? null : TimeConverter.FromStorage(current.EndAt)
            : time.ParseInstant(patch.End);
        if (endAt is { } end)
        {
            RequireOrdered(startAt, end);
        }

        var projectId = patch.RemoveProject ? null : patch.ProjectId ?? current.ProjectId;
        var taskId = patch.RemoveTask
            ? null
            : patch.TaskId ?? (projectId == current.ProjectId ? current.TaskId : null);
        await RequireReferencesAsync(connection, transaction, projectId, taskId, patch.TagIds, cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE time_entries
            SET description = @Description, internal_note = @InternalNote, start_at = @StartAt, end_at = @EndAt,
                project_id = @ProjectId, task_id = @TaskId, billable = @Billable
            WHERE id = @Id
            """,
            new
            {
                Id = id,
                Description = patch.Description ?? current.Description,
                InternalNote = patch.InternalNote ?? current.InternalNote,
                StartAt = TimeConverter.ToStorage(startAt),
                EndAt = endAt is { } value ? TimeConverter.ToStorage(value) : null,
                ProjectId = projectId,
                TaskId = taskId,
                Billable = patch.Billable ?? current.Billable,
            },
            transaction,
            cancellationToken: cancellationToken));

        if (patch.TagIds is not null)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM time_entry_tags WHERE time_entry_id = @Id", new { Id = id }, transaction, cancellationToken: cancellationToken));
            await InsertTagsAsync(connection, transaction, id, patch.TagIds, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(connection, id, cancellationToken);
    }

    /// <summary>Cancella una voce non fatturata.</summary>
    public async Task DeleteAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await LoadEditableAsync(connection, transaction, id, cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM time_entries WHERE id = @Id", new { Id = id }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Avvia un timer adesso. Come in Clockify, un timer già in corso viene fermato nello stesso momento. Il fatturabile non
    /// indicato si sceglie come in <see cref="AddAsync"/>.
    /// </summary>
    public async Task<TimerStarted> StartTimerAsync(TimeEntryDraft draft, CancellationToken cancellationToken)
    {
        RequireTexts(draft.Description, draft.InternalNote);
        var now = clock.GetUtcNow();

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var stoppedId = await StopRunningAsync(connection, transaction, now, cancellationToken);
        var startedId = await InsertAsync(connection, transaction, draft, now, end: null, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var stopped = stoppedId is { } id ? await GetAsync(connection, id, cancellationToken) : null;
        return new TimerStarted(await GetAsync(connection, startedId, cancellationToken), stopped);
    }

    /// <summary>Ferma il timer in corso adesso; se non ce n'è uno è un errore.</summary>
    public async Task<TimeEntryView> StopTimerAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var stoppedId = await StopRunningAsync(connection, transaction, clock.GetUtcNow(), cancellationToken)
            ?? throw new DomainRuleException(texts["Timer_NoneRunning"]);
        await transaction.CommitAsync(cancellationToken);
        return await GetAsync(connection, stoppedId, cancellationToken);
    }

    /// <summary>Stato attuale del timer.</summary>
    public async Task<TimerStatus> GetTimerAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var entries = await QueryViewsAsync(connection, "WHERE e.end_at IS NULL", new DynamicParameters(), limit: 1, offset: 0, cancellationToken);
        return entries.Count == 0 ? new TimerStatus(false, null) : new TimerStatus(true, entries[0]);
    }

    private (string Where, DynamicParameters Parameters) BuildWhere(TimeEntryFilter filter)
    {
        var conditions = new List<string>();
        var parameters = new DynamicParameters();

        if (filter.From is { } from)
        {
            conditions.Add("e.start_at >= @From");
            parameters.Add("From", time.StartOfDay(from));
        }

        if (filter.To is { } to)
        {
            conditions.Add("e.start_at < @To");
            parameters.Add("To", time.StartOfDay(to.AddDays(1)));
        }

        if (filter.ProjectId is { } projectId)
        {
            conditions.Add("e.project_id = @ProjectId");
            parameters.Add("ProjectId", projectId);
        }

        if (filter.ProjectIds is { Count: > 0 } projectIds)
        {
            conditions.Add("e.project_id IN @ProjectIds");
            parameters.Add("ProjectIds", projectIds.Distinct().ToList());
        }

        if (filter.ClientId is { } clientId)
        {
            conditions.Add("p.client_id = @ClientId");
            parameters.Add("ClientId", clientId);
        }

        if (filter.TagId is { } tagId)
        {
            conditions.Add("EXISTS (SELECT 1 FROM time_entry_tags x WHERE x.time_entry_id = e.id AND x.tag_id = @TagId)");
            parameters.Add("TagId", tagId);
        }

        if (filter.Invoiced is { } invoiced)
        {
            conditions.Add(invoiced ? "e.fatturato_il IS NOT NULL" : "e.fatturato_il IS NULL");
        }

        if (!string.IsNullOrWhiteSpace(filter.Text))
        {
            conditions.Add("e.description LIKE '%' || @Text || '%'");
            parameters.Add("Text", filter.Text);
        }

        if (filter.OnlyEnded)
        {
            conditions.Add("e.end_at IS NOT NULL");
        }

        return (conditions.Count == 0 ? "" : $"WHERE {string.Join(" AND ", conditions)}", parameters);
    }

    private async Task<IReadOnlyList<TimeEntryView>> QueryViewsAsync(
        SqliteConnection connection, string where, DynamicParameters parameters, int limit, int offset, CancellationToken cancellationToken)
    {
        // SQLite tratta LIMIT -1 come «nessun limite». Le etichette si leggono con la stessa selezione delle voci.
        parameters.Add("Limit", limit);
        parameters.Add("Offset", offset);
        const string Page = "LIMIT @Limit OFFSET @Offset";

        var rows = await connection.QueryAsync<TimeEntryRow>(new CommandDefinition(
            $"{SelectColumns} {FromClause} {where} {OrderClause} {Page}", parameters, cancellationToken: cancellationToken));
        var tags = await connection.QueryAsync<TagRow>(new CommandDefinition(
            $"""
            SELECT l.time_entry_id, g.id AS tag_id, g.name
            FROM time_entry_tags l JOIN tags g ON g.id = l.tag_id
            WHERE l.time_entry_id IN (SELECT e.id {FromClause} {where} {OrderClause} {Page})
            ORDER BY g.name
            """,
            parameters,
            cancellationToken: cancellationToken));

        var tagsByEntry = tags.ToLookup(tag => tag.TimeEntryId, tag => new TagReference(tag.TagId, tag.Name));
        var now = clock.GetUtcNow();
        return rows.Select(row => ToView(row, tagsByEntry[row.Id].ToList(), now)).ToList();
    }

    private async Task<TimeEntryView> GetAsync(SqliteConnection connection, long id, CancellationToken cancellationToken)
    {
        var parameters = new DynamicParameters();
        parameters.Add("Id", id);
        var entries = await QueryViewsAsync(connection, "WHERE e.id = @Id", parameters, limit: 1, offset: 0, cancellationToken);
        return entries.Count == 1 ? entries[0] : throw new DomainRuleException(texts["Entry_NotFound", id]);
    }

    private TimeEntryView ToView(TimeEntryRow row, IReadOnlyList<TagReference> tags, DateTimeOffset now)
    {
        var start = TimeConverter.FromStorage(row.StartAt);
        var end = row.EndAt is null ? now : TimeConverter.FromStorage(row.EndAt);
        var seconds = Math.Max(0, (long)(end - start).TotalSeconds);
        return new TimeEntryView(
            row.Id,
            row.ClockifyId,
            row.Description,
            row.InternalNote,
            time.ToDisplay(row.StartAt),
            row.EndAt is null ? null : time.ToDisplay(row.EndAt),
            row.EndAt is null,
            seconds,
            Durations.ToHours(seconds),
            row.ProjectId,
            row.ProjectName,
            row.ClientId,
            row.ClientName,
            row.ClientPersonal,
            row.TaskId,
            row.TaskName,
            tags,
            row.Billable,
            row.Billable && row.ProjectBillingType != BillingTypes.Fixed,
            row.Type,
            row.InvoicedOn,
            row.InvoiceReference);
    }

    // Voce da modificare o cancellare: deve esistere e non essere fatturata. Il blocco delle voci fatturate sta qui.
    private async Task<TimeEntryRow> LoadEditableAsync(
        SqliteConnection connection, DbTransaction transaction, long id, CancellationToken cancellationToken)
    {
        var row = await connection.QuerySingleOrDefaultAsync<TimeEntryRow>(new CommandDefinition(
            $"{SelectColumns} {FromClause} WHERE e.id = @Id", new { Id = id }, transaction, cancellationToken: cancellationToken))
            ?? throw new DomainRuleException(texts["Entry_NotFound", id]);

        if (row.InvoicedOn is not null)
        {
            throw new DomainRuleException(texts["Entry_Invoiced", id, row.InvoicedOn]);
        }

        return row;
    }

    private async Task<long> InsertAsync(
        SqliteConnection connection, DbTransaction transaction, TimeEntryDraft draft, DateTimeOffset start, DateTimeOffset? end, CancellationToken cancellationToken)
    {
        await RequireReferencesAsync(connection, transaction, draft.ProjectId, draft.TaskId, draft.TagIds, cancellationToken);
        var billable = draft.Billable ?? await DefaultBillableAsync(connection, transaction, draft.ProjectId, cancellationToken);

        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO time_entries (description, internal_note, start_at, end_at, project_id, task_id, billable)
            VALUES (@Description, @InternalNote, @StartAt, @EndAt, @ProjectId, @TaskId, @Billable)
            RETURNING id
            """,
            new
            {
                Description = draft.Description ?? "",
                InternalNote = draft.InternalNote ?? "",
                StartAt = TimeConverter.ToStorage(start),
                EndAt = end is { } value ? TimeConverter.ToStorage(value) : null,
                draft.ProjectId,
                draft.TaskId,
                Billable = billable,
            },
            transaction,
            cancellationToken: cancellationToken));

        if (draft.TagIds is not null)
        {
            await InsertTagsAsync(connection, transaction, id, draft.TagIds, cancellationToken);
        }

        return id;
    }

    private static Task InsertTagsAsync(
        SqliteConnection connection, DbTransaction transaction, long entryId, IReadOnlyCollection<long> tagIds, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO time_entry_tags (time_entry_id, tag_id) VALUES (@EntryId, @TagId)",
            tagIds.Distinct().Select(tagId => new { EntryId = entryId, TagId = tagId }),
            transaction,
            cancellationToken: cancellationToken));

    private static async Task<long?> StopRunningAsync(
        SqliteConnection connection, DbTransaction transaction, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var running = await connection.QuerySingleOrDefaultAsync<RunningRow>(new CommandDefinition(
            "SELECT id, start_at FROM time_entries WHERE end_at IS NULL", transaction: transaction, cancellationToken: cancellationToken));
        if (running is null)
        {
            return null;
        }

        // Un inizio messo nel futuro non deve produrre una fine precedente all'inizio.
        var start = TimeConverter.FromStorage(running.StartAt);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE time_entries SET end_at = @EndAt WHERE id = @Id",
            new { running.Id, EndAt = TimeConverter.ToStorage(now > start ? now : start) },
            transaction,
            cancellationToken: cancellationToken));
        return running.Id;
    }

    private async Task RequireReferencesAsync(
        SqliteConnection connection, DbTransaction transaction, long? projectId, long? taskId, IReadOnlyCollection<long>? tagIds, CancellationToken cancellationToken)
    {
        if (projectId is { } project && await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM projects WHERE id = @Id", new { Id = project }, transaction, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts["Project_NotFound", project]);
        }

        if (taskId is { } task)
        {
            var taskProject = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                "SELECT project_id FROM tasks WHERE id = @Id", new { Id = task }, transaction, cancellationToken: cancellationToken))
                ?? throw new DomainRuleException(texts["Task_NotFound", task]);
            if (taskProject != projectId)
            {
                throw new DomainRuleException(texts["Task_OtherProject", task, taskProject]);
            }
        }

        if (tagIds is { Count: > 0 })
        {
            var distinct = tagIds.Distinct().ToList();
            var found = (await connection.QueryAsync<long>(new CommandDefinition(
                "SELECT id FROM tags WHERE id IN @Ids", new { Ids = distinct }, transaction, cancellationToken: cancellationToken))).ToHashSet();
            var missing = distinct.Where(id => !found.Contains(id)).ToList();
            if (missing.Count > 0)
            {
                throw new DomainRuleException(texts["Tags_NotFound", string.Join(", ", missing)]);
            }
        }
    }

    // Fatturabile di una voce nuova quando non è indicato: quello del progetto, ma mai sui progetti di un cliente personale.
    private static async Task<bool> DefaultBillableAsync(
        SqliteConnection connection, DbTransaction transaction, long? projectId, CancellationToken cancellationToken) =>
        projectId is { } id && await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            """
            SELECT p.billable AND NOT COALESCE(c.personal, 0)
            FROM projects p LEFT JOIN clients c ON c.id = p.client_id
            WHERE p.id = @Id
            """,
            new { Id = id },
            transaction,
            cancellationToken: cancellationToken));

    private void RequireOrdered(DateTimeOffset start, DateTimeOffset end)
    {
        if (end < start)
        {
            throw new DomainRuleException(texts["Entry_EndBeforeStart"]);
        }
    }

    private void RequireTexts(string? description, string? internalNote)
    {
        if (description is { Length: > MaxDescriptionLength })
        {
            throw new DomainRuleException(texts["Entry_DescriptionTooLong", MaxDescriptionLength]);
        }

        if (internalNote is { Length: > MaxDescriptionLength })
        {
            throw new DomainRuleException(texts["Entry_InternalNoteTooLong", MaxDescriptionLength]);
        }
    }

    private sealed class TimeEntryRow
    {
        public long Id { get; set; }
        public string? ClockifyId { get; set; }
        public string Description { get; set; } = "";
        public string InternalNote { get; set; } = "";
        public string StartAt { get; set; } = "";
        public string? EndAt { get; set; }
        public long? ProjectId { get; set; }
        public string? ProjectName { get; set; }
        public long? ClientId { get; set; }
        public string? ClientName { get; set; }
        public bool ClientPersonal { get; set; }
        public long? TaskId { get; set; }
        public string? TaskName { get; set; }
        public bool Billable { get; set; }
        public string? ProjectBillingType { get; set; }
        public string Type { get; set; } = "";
        public string? InvoicedOn { get; set; }
        public string? InvoiceReference { get; set; }
    }

    private sealed class TagRow
    {
        public long TimeEntryId { get; set; }
        public long TagId { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class RunningRow
    {
        public long Id { get; set; }
        public string StartAt { get; set; } = "";
    }
}
