// Anagrafiche del registro: clienti, progetti, attività ed etichette. Un elemento ancora usato non si cancella: si
// archivia, così lo storico e le voci fatturate restano integri. Nelle modifiche un campo null resta com'è. Un progetto con
// voci fatturate non cambia cliente: le fatture emesse si
// leggono dal cliente attuale, quindi lo spostamento le riscriverebbe; al suo posto se ne deriva uno nuovo sotto il cliente
// scelto. La regola sta qui, così vale per l'API, l'MCP e ogni pagina. I messaggi seguono la lingua scelta
// (Resources/DomainTexts*.resx).

using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>
/// Elenca, crea, modifica, archivia e cancella gli elementi delle anagrafiche; deriva un progetto da un altro. texts dà i
/// messaggi delle regole violate.
/// </summary>
public sealed class CatalogService(Database database, IStringLocalizer<DomainTexts> texts)
{
    private const string ProjectSelect = $"""
        SELECT p.id, p.clockify_id, p.name, p.client_id, c.name AS client_name, COALESCE(c.personal, 0) AS client_personal,
               p.color, c.color AS client_own_color, p.color_position, p.note, p.archived, p.billable,
               p.hourly_rate_cents, COALESCE(p.hourly_rate_cents, c.hourly_rate_cents) AS effective_hourly_rate_cents,
               c.hourly_rate_cents AS client_hourly_rate_cents, p.contact_person, p.full_name,
               p.billing_type, p.fixed_amount_cents, p.fixed_quantity, p.fixed_unit, p.fixed_description,
               p.phase, p.status_text, p.next_step, p.status_updated_at
        FROM {ProjectColors.ProjectsWithPosition} p LEFT JOIN clients c ON c.id = p.client_id
        """;

    /// <summary>Clienti in ordine di nome; gli archiviati solo se richiesti.</summary>
    public async Task<IReadOnlyList<Client>> ListClientsAsync(bool includeArchived, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var clients = await connection.QueryAsync<Client>(new CommandDefinition(
            "SELECT * FROM clients WHERE archived = 0 OR @IncludeArchived ORDER BY name",
            new { IncludeArchived = includeArchived },
            cancellationToken: cancellationToken));
        return clients.ToList();
    }

    /// <summary>Crea un cliente; senza indicazioni non è personale e ha il colore automatico.</summary>
    public async Task<Client> AddClientAsync(ClientDraft draft, CancellationToken cancellationToken)
    {
        RequireName(draft.Name);
        var color = ProjectColors.Normalize(draft.Color);
        await using var connection = await database.OpenAsync(cancellationToken);
        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO clients (name, currency, note, email, address, full_name, hourly_rate_cents, personal, color)
            VALUES (@Name, COALESCE(@Currency, 'EUR'), COALESCE(@Note, ''), COALESCE(@Email, ''), COALESCE(@Address, ''), COALESCE(@FullName, ''), @HourlyRateCents,
                COALESCE(@Personal, 0), COALESCE(@Color, ''))
            RETURNING id
            """,
            draft with { Color = color },
            cancellationToken: cancellationToken));
        return await GetClientAsync(connection, id, cancellationToken);
    }

    /// <summary>
    /// Modifica i campi indicati di un cliente; la tariffa vale anche per i suoi progetti senza tariffa propria, il colore per
    /// le sfumature dei suoi progetti senza colore proprio.
    /// </summary>
    public async Task<Client> UpdateClientAsync(long id, ClientPatch patch, CancellationToken cancellationToken)
    {
        RequireNameIfPresent(patch.Name);
        var color = ProjectColors.Normalize(patch.Color);
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireChangedAsync(connection, "Client_NotFound", id,
            """
            UPDATE clients SET name = COALESCE(@Name, name), currency = COALESCE(@Currency, currency), note = COALESCE(@Note, note),
                email = COALESCE(@Email, email), address = COALESCE(@Address, address), full_name = COALESCE(@FullName, full_name),
                hourly_rate_cents = CASE WHEN @RemoveHourlyRate THEN NULL ELSE COALESCE(@HourlyRateCents, hourly_rate_cents) END,
                personal = COALESCE(@Personal, personal), color = COALESCE(@Color, color)
            WHERE id = @Id
            """,
            new { Id = id, patch.Name, patch.Currency, patch.Note, patch.Email, patch.Address, patch.FullName, patch.HourlyRateCents, patch.RemoveHourlyRate, patch.Personal, Color = color },
            cancellationToken);
        return await GetClientAsync(connection, id, cancellationToken);
    }

    /// <summary>Archivia un cliente, o lo ripristina con <paramref name="archived"/> falso.</summary>
    public async Task<Client> ArchiveClientAsync(long id, bool archived, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireChangedAsync(connection, "Client_NotFound", id, "UPDATE clients SET archived = @Archived WHERE id = @Id", new { Id = id, Archived = archived }, cancellationToken);
        return await GetClientAsync(connection, id, cancellationToken);
    }

    /// <summary>Cancella un cliente senza progetti.</summary>
    public async Task DeleteClientAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireUnusedAsync(connection, id, "SELECT COUNT(*) FROM projects WHERE client_id = @Id", "Client_HasProjects", cancellationToken);
        await RequireChangedAsync(connection, "Client_NotFound", id, "DELETE FROM clients WHERE id = @Id", new { Id = id }, cancellationToken);
    }

    /// <summary>Progetti in ordine di nome, eventualmente di un solo cliente; gli archiviati solo se richiesti.</summary>
    public async Task<IReadOnlyList<Project>> ListProjectsAsync(long? clientId, bool includeArchived, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var projects = await connection.QueryAsync<Project>(new CommandDefinition(
            $"{ProjectSelect} WHERE (p.archived = 0 OR @IncludeArchived) AND (@ClientId IS NULL OR p.client_id = @ClientId) ORDER BY p.name",
            new { IncludeArchived = includeArchived, ClientId = clientId },
            cancellationToken: cancellationToken));
        return projects.ToList();
    }

    /// <summary>
    /// Crea un progetto; se il fatturabile non è indicato il progetto è fatturabile, se il modo di fatturare non è indicato è a
    /// ore, senza tariffa propria eredita quella del cliente e senza colore proprio prende una sfumatura di quello del cliente.
    /// </summary>
    public async Task<Project> AddProjectAsync(ProjectDraft draft, CancellationToken cancellationToken)
    {
        RequireName(draft.Name);
        RequireValidBilling(draft.BillingType, draft.FixedAmountCents, draft.FixedQuantity, draft.FixedUnit);
        RequireFixedAmount(draft.BillingType ?? BillingTypes.Hourly, draft.FixedAmountCents);
        RequireValidPhase(draft.Phase);
        draft = draft with { Color = ProjectColors.Normalize(draft.Color) };
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireClientAsync(connection, draft.ClientId, cancellationToken);
        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO projects (name, client_id, color, note, billable, hourly_rate_cents, contact_person, full_name,
                billing_type, fixed_amount_cents, fixed_quantity, fixed_unit, fixed_description, phase)
            VALUES (@Name, @ClientId, COALESCE(@Color, ''), COALESCE(@Note, ''), COALESCE(@Billable, 1), @HourlyRateCents, COALESCE(@ContactPerson, ''), COALESCE(@FullName, ''),
                COALESCE(@BillingType, 'HOURLY'), @FixedAmountCents, @FixedQuantity, COALESCE(@FixedUnit, 'DAYS'), COALESCE(@FixedDescription, ''), @Phase)
            RETURNING id
            """,
            draft,
            cancellationToken: cancellationToken));
        return await GetProjectAsync(connection, id, cancellationToken);
    }

    /// <summary>
    /// Modifica i campi indicati di un progetto; gli indicatori «Remove» svuotano cliente, tariffa propria, quantità del
    /// forfait e fase. Un progetto che risulta a forfait deve avere l'importo, anche se il modo di fatturare cambia in questa
    /// modifica. Un colore vuoto riporta il progetto alla sfumatura del cliente. Il cambio di cliente, anche verso «nessun
    /// cliente», si rifiuta tutto, senza scrivere alcun campo, se il progetto ha voci fatturate: se ne deriva uno
    /// nuovo con <see cref="DeriveProjectAsync"/>.
    /// </summary>
    public async Task<Project> UpdateProjectAsync(long id, ProjectPatch patch, CancellationToken cancellationToken)
    {
        RequireNameIfPresent(patch.Name);
        RequireValidBilling(patch.BillingType, patch.FixedAmountCents, patch.FixedQuantity, patch.FixedUnit);
        RequireValidPhase(patch.Phase);
        var color = ProjectColors.Normalize(patch.Color);
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireClientAsync(connection, patch.ClientId, cancellationToken);

        // I controlli valgono sul progetto come risulterà, unendo la modifica a ciò che c'è; se il progetto non esiste lo dice
        // l'aggiornamento qui sotto.
        var stored = await connection.QuerySingleOrDefaultAsync<Project>(new CommandDefinition(
            "SELECT billing_type, fixed_amount_cents, client_id FROM projects WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));
        if (stored is not null)
        {
            RequireFixedAmount(patch.BillingType ?? stored.BillingType, patch.FixedAmountCents ?? stored.FixedAmountCents);
            var newClientId = patch.RemoveClient ? null : patch.ClientId ?? stored.ClientId;
            if (newClientId != stored.ClientId)
            {
                await RequireNoInvoicedEntriesAsync(connection, id, cancellationToken);
            }
        }

        await RequireChangedAsync(connection, "Project_NotFound", id,
            """
            UPDATE projects SET name = COALESCE(@Name, name),
                client_id = CASE WHEN @RemoveClient THEN NULL ELSE COALESCE(@ClientId, client_id) END,
                color = COALESCE(@Color, color), note = COALESCE(@Note, note), billable = COALESCE(@Billable, billable),
                hourly_rate_cents = CASE WHEN @RemoveHourlyRate THEN NULL ELSE COALESCE(@HourlyRateCents, hourly_rate_cents) END,
                contact_person = COALESCE(@ContactPerson, contact_person), full_name = COALESCE(@FullName, full_name),
                billing_type = COALESCE(@BillingType, billing_type), fixed_amount_cents = COALESCE(@FixedAmountCents, fixed_amount_cents),
                fixed_quantity = CASE WHEN @RemoveFixedQuantity THEN NULL ELSE COALESCE(@FixedQuantity, fixed_quantity) END,
                fixed_unit = COALESCE(@FixedUnit, fixed_unit), fixed_description = COALESCE(@FixedDescription, fixed_description),
                phase = CASE WHEN @RemovePhase THEN NULL ELSE COALESCE(@Phase, phase) END
            WHERE id = @Id
            """,
            new
            {
                Id = id,
                patch.Name,
                patch.ClientId,
                patch.RemoveClient,
                Color = color,
                patch.Note,
                patch.Billable,
                patch.HourlyRateCents,
                patch.RemoveHourlyRate,
                patch.ContactPerson,
                patch.FullName,
                patch.BillingType,
                patch.FixedAmountCents,
                patch.FixedQuantity,
                patch.RemoveFixedQuantity,
                patch.FixedUnit,
                patch.FixedDescription,
                patch.Phase,
                patch.RemovePhase,
            },
            cancellationToken);
        return await GetProjectAsync(connection, id, cancellationToken);
    }

    /// <summary>
    /// Deriva da un progetto una «versione 2» sotto il cliente indicato, in una sola transazione: il nuovo copia
    /// denominazione completa, nota, persona di riferimento, fatturabile, modo di fatturare, tariffa propria, dati del forfait
    /// e colore proprio (senza, prende la sfumatura del cliente nuovo), e si aggiunge alle cartelle di lavoro del vecchio,
    /// accanto a lui, così le ore macchina di quelle cartelle vanno al gruppo dei due; i giorni scoperti ignorati del vecchio
    /// restano ignorati anche per il nuovo. Il vecchio passa in fase «Chiuso»; le sue voci, fatturate o no, restano dove sono.
    /// Il cliente può anche essere lo stesso (per esempio un progetto fatturabile che diventa non fatturabile). Il codice del nuovo è <paramref name="name"/> o, se manca, il codice del
    /// vecchio seguito da «2»; non deve esistere già (maiuscole e minuscole non contano).
    /// </summary>
    public async Task<ProjectDerivation> DeriveProjectAsync(long id, long clientId, string? name, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var old = await connection.QuerySingleOrDefaultAsync<Project>(new CommandDefinition(
            "SELECT * FROM projects WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken))
            ?? throw new DomainRuleException(texts["Project_NotFound", id]);
        await RequireClientAsync(connection, clientId, cancellationToken);
        var newName = name?.Trim() is { Length: > 0 } given ? given : old.Name + "2";
        if (await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM projects WHERE name = @Name COLLATE NOCASE", new { Name = newName }, cancellationToken: cancellationToken)) > 0)
        {
            throw new DomainRuleException(texts["Project_CodeExists", newName]);
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var newId = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO projects (name, client_id, color, note, billable, hourly_rate_cents, contact_person, full_name,
                billing_type, fixed_amount_cents, fixed_quantity, fixed_unit, fixed_description)
            SELECT @Name, @ClientId, color, note, billable, hourly_rate_cents, contact_person, full_name,
                billing_type, fixed_amount_cents, fixed_quantity, fixed_unit, fixed_description
            FROM projects WHERE id = @Id
            RETURNING id
            """,
            new { Id = id, Name = newName, ClientId = clientId },
            transaction,
            cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO machine_folder_projects (folder_id, project_id) SELECT folder_id, @NewId FROM machine_folder_projects WHERE project_id = @Id",
            new { Id = id, NewId = newId },
            transaction,
            cancellationToken: cancellationToken));

        // Un giorno è ignorato solo se lo è per tutti i progetti della riga: senza questa copia, un giorno scoperto che l'utente
        // aveva ignorato tornerebbe scoperto appena la riga diventa «VECCHIO + NUOVO».
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO machine_dismissed_days (day, project_id, created_at) SELECT day, @NewId, created_at FROM machine_dismissed_days WHERE project_id = @Id",
            new { Id = id, NewId = newId },
            transaction,
            cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE projects SET phase = @Closed WHERE id = @Id",
            new { Id = id, Closed = ProjectPhases.Closed },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return new ProjectDerivation(await GetProjectAsync(connection, id, cancellationToken), await GetProjectAsync(connection, newId, cancellationToken));
    }

    /// <summary>Archivia un progetto, o lo ripristina con <paramref name="archived"/> falso.</summary>
    public async Task<Project> ArchiveProjectAsync(long id, bool archived, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireChangedAsync(connection, "Project_NotFound", id, "UPDATE projects SET archived = @Archived WHERE id = @Id", new { Id = id, Archived = archived }, cancellationToken);
        return await GetProjectAsync(connection, id, cancellationToken);
    }

    /// <summary>Cancella un progetto senza voci né attività.</summary>
    public async Task DeleteProjectAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireUnusedAsync(connection, id, "SELECT COUNT(*) FROM time_entries WHERE project_id = @Id", "Project_HasEntries", cancellationToken);
        await RequireUnusedAsync(connection, id, "SELECT COUNT(*) FROM tasks WHERE project_id = @Id", "Project_HasTasks", cancellationToken);
        await RequireChangedAsync(connection, "Project_NotFound", id, "DELETE FROM projects WHERE id = @Id", new { Id = id }, cancellationToken);
    }

    /// <summary>Attività in ordine di nome, eventualmente di un solo progetto; quelle concluse solo se richieste.</summary>
    public async Task<IReadOnlyList<ProjectTask>> ListTasksAsync(long? projectId, bool includeDone, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var tasks = await connection.QueryAsync<ProjectTask>(new CommandDefinition(
            "SELECT * FROM tasks WHERE (status = 'ACTIVE' OR @IncludeDone) AND (@ProjectId IS NULL OR project_id = @ProjectId) ORDER BY name",
            new { IncludeDone = includeDone, ProjectId = projectId },
            cancellationToken: cancellationToken));
        return tasks.ToList();
    }

    /// <summary>Crea un'attività in un progetto esistente.</summary>
    public async Task<ProjectTask> AddTaskAsync(string name, long projectId, bool? billable, CancellationToken cancellationToken)
    {
        RequireName(name);
        await using var connection = await database.OpenAsync(cancellationToken);
        if (await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM projects WHERE id = @Id", new { Id = projectId }, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts["Project_NotFound", projectId]);
        }

        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "INSERT INTO tasks (name, project_id, billable) VALUES (@Name, @ProjectId, COALESCE(@Billable, 1)) RETURNING id",
            new { Name = name, ProjectId = projectId, Billable = billable },
            cancellationToken: cancellationToken));
        return await GetTaskAsync(connection, id, cancellationToken);
    }

    /// <summary>Modifica nome e fatturabile di un'attività.</summary>
    public async Task<ProjectTask> UpdateTaskAsync(long id, string? name, bool? billable, CancellationToken cancellationToken)
    {
        RequireNameIfPresent(name);
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireChangedAsync(connection, "Task_NotFound", id,
            "UPDATE tasks SET name = COALESCE(@Name, name), billable = COALESCE(@Billable, billable) WHERE id = @Id",
            new { Id = id, Name = name, Billable = billable },
            cancellationToken);
        return await GetTaskAsync(connection, id, cancellationToken);
    }

    /// <summary>Segna un'attività come conclusa, o la riapre con <paramref name="archived"/> falso.</summary>
    public async Task<ProjectTask> ArchiveTaskAsync(long id, bool archived, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireChangedAsync(connection, "Task_NotFound", id, "UPDATE tasks SET status = @Status WHERE id = @Id", new { Id = id, Status = archived ? "DONE" : "ACTIVE" }, cancellationToken);
        return await GetTaskAsync(connection, id, cancellationToken);
    }

    /// <summary>Cancella un'attività senza voci.</summary>
    public async Task DeleteTaskAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireUnusedAsync(connection, id, "SELECT COUNT(*) FROM time_entries WHERE task_id = @Id", "Task_HasEntries", cancellationToken);
        await RequireChangedAsync(connection, "Task_NotFound", id, "DELETE FROM tasks WHERE id = @Id", new { Id = id }, cancellationToken);
    }

    /// <summary>Etichette in ordine di nome; le archiviate solo se richieste.</summary>
    public async Task<IReadOnlyList<Tag>> ListTagsAsync(bool includeArchived, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var tags = await connection.QueryAsync<Tag>(new CommandDefinition(
            "SELECT * FROM tags WHERE archived = 0 OR @IncludeArchived ORDER BY name",
            new { IncludeArchived = includeArchived },
            cancellationToken: cancellationToken));
        return tags.ToList();
    }

    /// <summary>Crea un'etichetta.</summary>
    public async Task<Tag> AddTagAsync(string name, CancellationToken cancellationToken)
    {
        RequireName(name);
        await using var connection = await database.OpenAsync(cancellationToken);
        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "INSERT INTO tags (name) VALUES (@Name) RETURNING id", new { Name = name }, cancellationToken: cancellationToken));
        return await GetTagAsync(connection, id, cancellationToken);
    }

    /// <summary>Rinomina un'etichetta.</summary>
    public async Task<Tag> UpdateTagAsync(long id, string name, CancellationToken cancellationToken)
    {
        RequireName(name);
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireChangedAsync(connection, "Tag_NotFound", id, "UPDATE tags SET name = @Name WHERE id = @Id", new { Id = id, Name = name }, cancellationToken);
        return await GetTagAsync(connection, id, cancellationToken);
    }

    /// <summary>Archivia un'etichetta, o la ripristina con <paramref name="archived"/> falso.</summary>
    public async Task<Tag> ArchiveTagAsync(long id, bool archived, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireChangedAsync(connection, "Tag_NotFound", id, "UPDATE tags SET archived = @Archived WHERE id = @Id", new { Id = id, Archived = archived }, cancellationToken);
        return await GetTagAsync(connection, id, cancellationToken);
    }

    /// <summary>Cancella un'etichetta non usata da alcuna voce.</summary>
    public async Task DeleteTagAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await RequireUnusedAsync(connection, id, "SELECT COUNT(*) FROM time_entry_tags WHERE tag_id = @Id", "Tag_InUse", cancellationToken);
        await RequireChangedAsync(connection, "Tag_NotFound", id, "DELETE FROM tags WHERE id = @Id", new { Id = id }, cancellationToken);
    }

    private static Task<Client> GetClientAsync(SqliteConnection connection, long id, CancellationToken cancellationToken) =>
        connection.QuerySingleAsync<Client>(new CommandDefinition("SELECT * FROM clients WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));

    private static Task<Project> GetProjectAsync(SqliteConnection connection, long id, CancellationToken cancellationToken) =>
        connection.QuerySingleAsync<Project>(new CommandDefinition($"{ProjectSelect} WHERE p.id = @Id", new { Id = id }, cancellationToken: cancellationToken));

    private static Task<ProjectTask> GetTaskAsync(SqliteConnection connection, long id, CancellationToken cancellationToken) =>
        connection.QuerySingleAsync<ProjectTask>(new CommandDefinition("SELECT * FROM tasks WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));

    private static Task<Tag> GetTagAsync(SqliteConnection connection, long id, CancellationToken cancellationToken) =>
        connection.QuerySingleAsync<Tag>(new CommandDefinition("SELECT * FROM tags WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));

    private async Task RequireClientAsync(SqliteConnection connection, long? clientId, CancellationToken cancellationToken)
    {
        if (clientId is { } id && await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM clients WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts["Client_NotFound", id]);
        }
    }

    // Un progetto con voci fatturate non cambia cliente, perché le fatture emesse si leggono dal cliente attuale.
    // Il messaggio ha una forma per «una voce» e una per «più voci»: ogni lingua le scrive per intero nel suo file.
    private async Task RequireNoInvoicedEntriesAsync(SqliteConnection connection, long projectId, CancellationToken cancellationToken)
    {
        var invoiced = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM time_entries WHERE project_id = @Id AND fatturato_il IS NOT NULL", new { Id = projectId }, cancellationToken: cancellationToken));
        if (invoiced > 0)
        {
            throw new ClientChangeRefusedException(texts[invoiced == 1 ? "Project_ClientChangeOne" : "Project_ClientChangeMany", invoiced]);
        }
    }

    private void RequireValidPhase(string? phase)
    {
        if (phase is not null && !ProjectPhases.All.Any(item => item.Code == phase))
        {
            throw new DomainRuleException(texts["Project_InvalidPhase", phase]);
        }
    }

    // Rifiuta la cancellazione se la query conta almeno un elemento che usa quello da cancellare; messageKey è il messaggio.
    private async Task RequireUnusedAsync(SqliteConnection connection, long id, string countSql, string messageKey, CancellationToken cancellationToken)
    {
        if (await connection.ExecuteScalarAsync<int>(new CommandDefinition(countSql, new { Id = id }, cancellationToken: cancellationToken)) > 0)
        {
            throw new DomainRuleException(texts[messageKey]);
        }
    }

    // Esegue la scrittura e, se non tocca alcuna riga, rifiuta con il messaggio «inesistente» indicato da notFoundKey.
    private async Task RequireChangedAsync(SqliteConnection connection, string notFoundKey, long id, string sql, object parameters, CancellationToken cancellationToken)
    {
        if (await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken)) == 0)
        {
            throw new DomainRuleException(texts[notFoundKey, id]);
        }
    }

    private void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainRuleException(texts["Name_Required"]);
        }
    }

    private void RequireNameIfPresent(string? name)
    {
        if (name is not null)
        {
            RequireName(name);
        }
    }

    // Controlla i valori indicati, uno per uno: i nomi ammessi e importo e quantità del forfait maggiori di zero.
    private void RequireValidBilling(string? billingType, long? fixedAmountCents, double? fixedQuantity, string? fixedUnit)
    {
        if (billingType is not (null or BillingTypes.Hourly or BillingTypes.Fixed))
        {
            throw new DomainRuleException(texts["Project_InvalidBillingType", billingType]);
        }

        if (fixedUnit is not (null or FixedUnits.Days or FixedUnits.Hours))
        {
            throw new DomainRuleException(texts["Project_InvalidFixedUnit", fixedUnit]);
        }

        if (fixedAmountCents is <= 0)
        {
            throw new DomainRuleException(texts["Project_FixedAmountNotPositive"]);
        }

        if (fixedQuantity is { } quantity && !(quantity > 0))
        {
            throw new DomainRuleException(texts["Project_FixedQuantityNotPositive"]);
        }
    }

    private void RequireFixedAmount(string billingType, long? fixedAmountCents)
    {
        if (billingType == BillingTypes.Fixed && fixedAmountCents is null)
        {
            throw new DomainRuleException(texts["Project_FixedNeedsAmount"]);
        }
    }
}
