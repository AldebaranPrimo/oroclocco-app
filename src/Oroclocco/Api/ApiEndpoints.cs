// API usata dal calendario web. Non contiene regole: chiama gli stessi servizi dell'MCP, quindi una voce fatturata resta
// bloccata anche da qui. Gli orari arrivano in ISO 8601; senza fuso valgono nel fuso dell'utente. I pochi messaggi propri
// (campi obbligatori mancanti) seguono la lingua scelta, come quelli dei servizi.

using Microsoft.Extensions.Localization;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Api;

/// <summary>
/// Dati di una voce inviati dal calendario; nelle modifiche un campo assente resta com'è. InternalNote è la nota interna,
/// mai esportata.
/// </summary>
public sealed record EntryBody(
    string? Description,
    string? Start,
    string? End,
    long? ProjectId,
    bool RemoveProject,
    long? TaskId,
    bool RemoveTask,
    long[]? TagIds,
    bool? Billable,
    string? InternalNote = null);

/// <summary>Orario di lavoro inviato dalla pagina «Impostazioni»; un campo assente resta com'è, RemoveBreak toglie la pausa.</summary>
public sealed record WorkScheduleBody(string? Start, string? End, string? BreakStart, string? BreakEnd, bool RemoveBreak, int[]? Days);

/// <summary>Impostazioni inviate dalla pagina «Impostazioni»; un campo assente resta com'è, Country «none» toglie il Paese.</summary>
public sealed record SettingsBody(string? Language, string? Country);

/// <summary>Voci da cui togliere il segno di fatturato.</summary>
public sealed record ClearInvoiceBody(long[] EntryIds);

/// <summary>
/// Dati di un cliente; nelle modifiche un campo assente resta com'è e RemoveHourlyRate toglie la tariffa. Personal segna il
/// cliente personale, falso se assente alla creazione. Color è #RRGGBB; vuoto torna al colore automatico.
/// </summary>
public sealed record ClientBody(
    string? Name, string? FullName, string? Note, string? Email, string? Address, long? HourlyRateCents, bool RemoveHourlyRate, bool? Personal, string? Color);

/// <summary>
/// Dati di un progetto; nelle modifiche un campo assente resta com'è. Senza tariffa propria il progetto eredita quella del
/// cliente; BillingType vale HOURLY o FIXED (forfait), FixedUnit DAYS o HOURS. Color è il colore proprio, #RRGGBB; vuoto
/// torna alla sfumatura del colore del cliente. Phase è un codice di ProjectPhases; RemovePhase la toglie («Fase da
/// assegnare»).
/// </summary>
public sealed record ProjectBody(
    string? Name,
    string? FullName,
    long? ClientId,
    bool RemoveClient,
    string? Color,
    string? Note,
    bool? Billable,
    long? HourlyRateCents,
    bool RemoveHourlyRate,
    string? ContactPerson,
    string? BillingType,
    long? FixedAmountCents,
    double? FixedQuantity,
    bool RemoveFixedQuantity,
    string? FixedUnit,
    string? FixedDescription,
    string? Phase = null,
    bool RemovePhase = false);

/// <summary>Cliente del progetto da derivare e codice facoltativo (senza: il codice del vecchio seguito da «2»).</summary>
public sealed record DeriveProjectBody(long? ClientId, string? Name);

/// <summary>Archivia (true) o ripristina (false) un elemento.</summary>
public sealed record ArchiveBody(bool Archived);

/// <summary>
/// Filtri dell'esportazione, con le date in AAAA-MM-GG; i campi della fattura (ForInvoice, InvoicedOn, InvoiceReference)
/// valgono solo per il file. Il significato dei filtri è descritto in ExportRequest.
/// </summary>
public sealed record ExportBody(
    long? ClientId,
    long[]? ProjectIds,
    string? Billable,
    string? From,
    string? To,
    string? Invoiced,
    string? InvoiceDate,
    string? InvoiceReferenceFilter,
    bool ForInvoice,
    string? InvoicedOn,
    string? InvoiceReference,
    bool IncludeTags = false,
    long[]? TagIds = null,
    string? Text = null,
    bool IncludeDates = false);

/// <summary>Riferimento della fattura da scrivere sulle voci indicate.</summary>
public sealed record InvoiceReferenceBody(long[]? EntryIds, string? Reference);

/// <summary>Registra gli endpoint sotto /api; l'accesso è controllato da chi li ospita.</summary>
public static class ApiEndpoints
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Aggiunge gli endpoint del calendario all'applicazione.</summary>
    public static void MapCalendarApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/entries", (string from, string to, TimeEntryService entries, CancellationToken cancellationToken) =>
            entries.ListAllAsync(new TimeEntryFilter(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to)), cancellationToken));

        api.MapPost("/entries", (EntryBody body, TimeEntryService entries, IStringLocalizer<DomainTexts> texts, CancellationToken cancellationToken) =>
            entries.AddAsync(
                new TimeEntryDraft(body.Description, body.ProjectId, body.TaskId, body.TagIds, body.Billable, body.InternalNote),
                body.Start ?? throw new DomainRuleException(texts["Entry_StartRequired"]),
                body.End ?? throw new DomainRuleException(texts["Entry_EndRequired"]),
                cancellationToken));

        api.MapPatch("/entries/{id:long}", (long id, EntryBody body, TimeEntryService entries, CancellationToken cancellationToken) =>
            entries.UpdateAsync(
                id,
                new TimeEntryPatch(body.Description, body.Start, body.End, body.ProjectId, body.RemoveProject, body.TaskId, body.RemoveTask, body.TagIds, body.Billable, body.InternalNote),
                cancellationToken));

        api.MapDelete("/entries/{id:long}", async (long id, TimeEntryService entries, CancellationToken cancellationToken) =>
        {
            await entries.DeleteAsync(id, cancellationToken);
            return Results.NoContent();
        });

        // Il timer si avvia e si ferma solo dall'MCP: l'interfaccia ne legge lo stato per il segno sull'icona e per gli avvisi.
        api.MapGet("/timer", (TimeEntryService entries, CancellationToken cancellationToken) =>
            entries.GetTimerAsync(cancellationToken));

        api.MapGet("/work-schedule", (WorkScheduleService schedule, CancellationToken cancellationToken) =>
            schedule.GetAsync(cancellationToken));

        api.MapPut("/work-schedule", (WorkScheduleBody body, WorkScheduleService schedule, CancellationToken cancellationToken) =>
            schedule.UpdateAsync(new WorkSchedulePatch(body.Start, body.End, body.BreakStart, body.BreakEnd, body.RemoveBreak, body.Days), cancellationToken));

        // Festività del Paese scelto nel periodo, che il calendario mostra sui giorni; si calcolano, non stanno nel database.
        api.MapGet("/holidays", (string from, string to, HolidayService holidays, CancellationToken cancellationToken) =>
            holidays.BetweenAsync(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to), cancellationToken));

        // Lingua e Paese dell'installazione, con gli elenchi delle scelte e il fuso orario del servizio.
        api.MapGet("/settings", (SettingsService settings, CancellationToken cancellationToken) =>
            settings.GetAsync(cancellationToken));

        api.MapPatch("/settings", (SettingsBody body, SettingsService settings, CancellationToken cancellationToken) =>
            settings.UpdateAsync(new SettingsPatch(body.Language, body.Country), cancellationToken));

        api.MapPost("/entries/clear-invoice", (ClearInvoiceBody body, BillingService billing, CancellationToken cancellationToken) =>
            billing.ClearInvoicedAsync(body.EntryIds, cancellationToken));

        api.MapGet("/clients", (bool? includeArchived, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.ListClientsAsync(includeArchived ?? false, cancellationToken));

        api.MapPost("/clients", (ClientBody body, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.AddClientAsync(
                new ClientDraft(
                    body.Name ?? "", Note: body.Note, Email: body.Email, Address: body.Address, FullName: body.FullName, HourlyRateCents: body.HourlyRateCents,
                    Personal: body.Personal, Color: body.Color),
                cancellationToken));

        api.MapPatch("/clients/{id:long}", (long id, ClientBody body, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.UpdateClientAsync(
                id,
                new ClientPatch(body.Name, null, body.Note, body.Email, body.Address, body.FullName, body.HourlyRateCents, body.RemoveHourlyRate, body.Personal, body.Color),
                cancellationToken));

        api.MapPost("/clients/{id:long}/archive", (long id, ArchiveBody body, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.ArchiveClientAsync(id, body.Archived, cancellationToken));

        api.MapGet("/projects", (bool? includeArchived, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.ListProjectsAsync(null, includeArchived ?? false, cancellationToken));

        api.MapPost("/projects", (ProjectBody body, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.AddProjectAsync(
                new ProjectDraft(
                    body.Name ?? "", body.ClientId, body.Color, body.Note, body.Billable, body.HourlyRateCents, body.ContactPerson, body.FullName,
                    body.BillingType, body.FixedAmountCents, body.FixedQuantity, body.FixedUnit, body.FixedDescription, body.Phase),
                cancellationToken));

        api.MapPatch("/projects/{id:long}", (long id, ProjectBody body, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.UpdateProjectAsync(
                id,
                new ProjectPatch(
                    body.Name, body.ClientId, body.RemoveClient, body.Color, body.Note, body.Billable, body.HourlyRateCents, body.RemoveHourlyRate,
                    body.ContactPerson, body.FullName, body.BillingType, body.FixedAmountCents, body.FixedQuantity, body.RemoveFixedQuantity,
                    body.FixedUnit, body.FixedDescription, body.Phase, body.RemovePhase),
                cancellationToken));

        api.MapPost("/projects/{id:long}/derive", (long id, DeriveProjectBody body, CatalogService catalog, IStringLocalizer<DomainTexts> texts, CancellationToken cancellationToken) =>
            catalog.DeriveProjectAsync(
                id,
                body.ClientId ?? throw new DomainRuleException(texts["Derive_ClientRequired"]),
                body.Name,
                cancellationToken));

        api.MapGet("/project-overview", (string? billingClass, ProjectOverviewService overview, CancellationToken cancellationToken) =>
            overview.GetAsync(billingClass, cancellationToken));

        // Diario della pagina omonima: projectIds si ripete nell'indirizzo, uno per progetto (?projectIds=1&projectIds=2).
        api.MapGet("/diary", (long[]? projectIds, string? status, ProjectDiaryService diary, CancellationToken cancellationToken) =>
            diary.GetAsync(projectIds ?? [], status, cancellationToken));

        api.MapPost("/projects/{id:long}/archive", (long id, ArchiveBody body, CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.ArchiveProjectAsync(id, body.Archived, cancellationToken));

        api.MapGet("/tasks", (CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.ListTasksAsync(null, false, cancellationToken));

        api.MapGet("/tags", (CatalogService catalog, CancellationToken cancellationToken) =>
            catalog.ListTagsAsync(false, cancellationToken));

        api.MapPost("/export/preview", (ExportBody body, ExportService exports, CancellationToken cancellationToken) =>
            exports.PreviewAsync(ToRequest(body) with { ForInvoice = false }, cancellationToken));

        // La pagina chiede da sé la conferma della fattura, quindi qui la richiesta è sempre confermata.
        api.MapPost("/export/file", async (ExportBody body, ExportService exports, IStringLocalizer<DomainTexts> texts, CancellationToken cancellationToken) =>
        {
            var result = await exports.ExportAsync(ToRequest(body) with { Confirm = true }, cancellationToken);
            return result.Content is null
                ? throw new DomainRuleException(texts["Export_NothingToExport"])
                : Results.File(result.Content, XlsxContentType, result.FileName);
        });

        api.MapGet("/invoices", (ExportService exports, CancellationToken cancellationToken) =>
            exports.ListInvoicesAsync(cancellationToken));

        api.MapPost("/invoices/reference", (InvoiceReferenceBody body, ExportService exports, CancellationToken cancellationToken) =>
            exports.SetInvoiceReferenceOnEntriesAsync(body.EntryIds ?? [], body.Reference ?? "", cancellationToken));
    }

    /// <summary>
    /// Aggiunge GET /manifest.webmanifest, il manifest dell'app installabile (nome, icone, colori), con descrizione e lingua
    /// in quella scelta. Sta fuori da /api perché il browser lo chiede senza intestazioni di origine.
    /// </summary>
    public static void MapManifest(this WebApplication app) =>
        app.MapGet("/manifest.webmanifest", async (SettingsService settings, IStringLocalizer<Texts> texts, CancellationToken cancellationToken) =>
        {
            var stored = await settings.GetStoredAsync(cancellationToken);
            var manifest = new
            {
                name = "Oroclocco",
                short_name = "Oroclocco",
                description = texts["Manifest_Description"].Value,
                lang = stored.Language,
                start_url = "/",
                scope = "/",
                display = "standalone",
                background_color = "#1e2430",
                theme_color = "#161a24",
                icons = new[]
                {
                    new { src = "/icone/oroclocco-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                    new { src = "/icone/oroclocco-512.png", sizes = "512x512", type = "image/png", purpose = "any" },
                    new { src = "/icone/oroclocco-maskable-512.png", sizes = "512x512", type = "image/png", purpose = "maskable" },
                },
            };
            return Results.Json(manifest, contentType: "application/manifest+json");
        });

    // Una data vuota vale come assente, perché un campo data svuotato nel browser arriva come stringa vuota.
    private static ExportRequest ToRequest(ExportBody body) =>
        new(
            body.ClientId,
            body.ProjectIds,
            body.Billable,
            OptionalDate(body.From),
            OptionalDate(body.To),
            body.Invoiced,
            OptionalDate(body.InvoiceDate),
            body.InvoiceReferenceFilter,
            body.ForInvoice,
            OptionalDate(body.InvoicedOn),
            body.InvoiceReference,
            IncludeTags: body.IncludeTags,
            TagIds: body.TagIds,
            Text: body.Text,
            IncludeDates: body.IncludeDates);

    private static DateOnly? OptionalDate(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : TimeConverter.ParseDate(text);
}
