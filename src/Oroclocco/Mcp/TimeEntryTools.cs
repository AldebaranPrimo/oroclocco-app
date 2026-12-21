// Strumenti MCP per le voci di tempo e il timer. Traducono i parametri e chiamano TimeEntryService, dove stanno le regole.
// Nomi e descrizioni in inglese per ogni lingua; le conferme restituite all'utente seguono la lingua scelta (McpTexts).

using System.ComponentModel;
using Microsoft.Extensions.Localization;
using ModelContextProtocol.Server;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Mcp;

/// <summary>Voci di tempo e timer, esposti ai client MCP.</summary>
[McpServerToolType]
public sealed class TimeEntryTools(TimeEntryService entries)
{
    // Il testo segue la cultura dell'interfaccia del momento in cui si legge, quindi un localizzatore unico basta; non passa
    // dal costruttore perché le prove creano gli strumenti con «new».
    private static readonly IStringLocalizer<McpTexts> Messages = Localizers.Create<McpTexts>();

    private const string TimeFormat = "ISO 8601 time, for example 2026-11-09T09:30; without an offset it is in the user's time zone.";
    // Il forfait non toglie la fatturabilità: un client potrebbe dedurre da solo che una voce a forfait non è fatturabile,
    // quindi l'avvertenza sta dove ogni client la legge.
    private const string ForfaitBillableNote =
        " On fixed-fee projects (billingType FIXED) entries are billable: they are billed with the fixed fee, not by the hour; false only if the user explicitly asks for it.";
    private const string NewBillableDescription = "Billable; if omitted it is inherited from the project, but it is false on the projects of a personal client." + ForfaitBillableNote;
    private const string UpdateBillableDescription = "Billable." + ForfaitBillableNote;
    // La nota interna è per l'utente: il client deve sapere che non arriva al cliente, e che i dati per il cliente vanno nella descrizione.
    private const string InternalNoteDescription =
        "Internal note, up to 3000 characters: for the user only, visible here and in the calendar, never in exports or in files for the client. What the client must read goes in the description.";

    [McpServerTool(Name = "list_entries")]
    [Description("Lists time entries from the most recent, in pages. The total field says how many there are in all. For all the entries of one or more projects split by month, with status and totals, use get_project_diary.")]
    public Task<TimeEntryPage> List(
        [Description(McpDescriptions.From)] string? from = null,
        [Description(McpDescriptions.To)] string? to = null,
        [Description("Only this project.")] long? projectId = null,
        [Description("Only this client.")] long? clientId = null,
        [Description("Only this tag.")] long? tagId = null,
        [Description("true only invoiced entries, false only entries not invoiced.")] bool? invoiced = null,
        [Description("Text to search for in the description.")] string? text = null,
        [Description("Entries per page, from 1 to 1000.")] int limit = 100,
        [Description("Entries to skip.")] int offset = 0,
        [Description("Only the entries of any of these projects; together with projectId both filters apply.")] long[]? projectIds = null,
        CancellationToken cancellationToken = default) =>
        entries.ListAsync(
            new TimeEntryFilter(ParseOptionalDate(from), ParseOptionalDate(to), projectId, clientId, tagId, invoiced, text, ProjectIds: projectIds),
            limit,
            offset,
            cancellationToken);

    [McpServerTool(Name = "add_entry")]
    [Description("Adds a finished time entry. Overlaps are allowed.")]
    public Task<TimeEntryView> Add(
        [Description(TimeFormat)] string start,
        [Description(TimeFormat)] string end,
        [Description("Description, up to 3000 characters.")] string? description = null,
        [Description("Project.")] long? projectId = null,
        [Description("Task, of the given project.")] long? taskId = null,
        [Description("Tags.")] long[]? tagIds = null,
        [Description(NewBillableDescription)] bool? billable = null,
        [Description(InternalNoteDescription)] string? internalNote = null,
        CancellationToken cancellationToken = default) =>
        entries.AddAsync(new TimeEntryDraft(description, projectId, taskId, tagIds, billable, internalNote), start, end, cancellationToken);

    [McpServerTool(Name = "update_entry")]
    [Description("Updates an entry that is not invoiced: omitted fields stay as they are. Changing project without giving the task clears the task.")]
    public Task<TimeEntryView> Update(
        [Description("Entry to update.")] long id,
        [Description("New description; empty string to clear it.")] string? description = null,
        [Description(TimeFormat)] string? start = null,
        [Description(TimeFormat)] string? end = null,
        [Description("New project.")] long? projectId = null,
        [Description("true to remove the project: takes precedence over projectId.")] bool removeProject = false,
        [Description("New task.")] long? taskId = null,
        [Description("true to remove the task: takes precedence over taskId.")] bool removeTask = false,
        [Description("Tags, replacing the previous ones; empty list to remove them all.")] long[]? tagIds = null,
        [Description(UpdateBillableDescription)] bool? billable = null,
        [Description(InternalNoteDescription + " Empty string to clear it.")] string? internalNote = null,
        CancellationToken cancellationToken = default) =>
        entries.UpdateAsync(id, new TimeEntryPatch(description, start, end, projectId, removeProject, taskId, removeTask, tagIds, billable, internalNote), cancellationToken);

    [McpServerTool(Name = "delete_entry")]
    [Description("Deletes an entry that is not invoiced.")]
    public async Task<string> Delete([Description("Entry to delete.")] long id, CancellationToken cancellationToken = default)
    {
        await entries.DeleteAsync(id, cancellationToken);
        return Messages["Entry_Deleted", id];
    }

    [McpServerTool(Name = "start_timer")]
    [Description("Starts a timer now. A timer already running is stopped and returned in stopped.")]
    public Task<TimerStarted> StartTimer(
        [Description("Description.")] string? description = null,
        [Description("Project.")] long? projectId = null,
        [Description("Task, of the given project.")] long? taskId = null,
        [Description("Tags.")] long[]? tagIds = null,
        [Description(NewBillableDescription)] bool? billable = null,
        [Description(InternalNoteDescription)] string? internalNote = null,
        CancellationToken cancellationToken = default) =>
        entries.StartTimerAsync(new TimeEntryDraft(description, projectId, taskId, tagIds, billable, internalNote), cancellationToken);

    [McpServerTool(Name = "stop_timer")]
    [Description("Stops the running timer now and returns the finished entry.")]
    public Task<TimeEntryView> StopTimer(CancellationToken cancellationToken = default) =>
        entries.StopTimerAsync(cancellationToken);

    [McpServerTool(Name = "get_timer")]
    [Description("Tells whether a timer is running, and which one.")]
    public Task<TimerStatus> GetTimer(CancellationToken cancellationToken = default) =>
        entries.GetTimerAsync(cancellationToken);

    private static DateOnly? ParseOptionalDate(string? text) => text is null ? null : TimeConverter.ParseDate(text);
}
