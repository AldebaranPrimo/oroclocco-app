// Strumenti MCP della pagina «Progetti»: la panoramica dei progetti (fase, fatturazione, ultima attività, ore delle ultime
// otto settimane, riga di stato) e la scrittura della riga di stato, che le sessioni di lavoro mandano alla loro chiusura.
// Le regole stanno in ProjectOverviewService; la panoramica è la stessa dell'API GET /api/project-overview. Fase e cliente si
// cambiano con update_project, il progetto «versione 2» con derive_project (CatalogTools).
// Nomi e descrizioni in inglese per ogni lingua.

using System.ComponentModel;
using ModelContextProtocol.Server;
using Oroclocco.Domain;

namespace Oroclocco.Mcp;

/// <summary>Panoramica e avanzamento dei progetti, esposti ai client MCP.</summary>
[McpServerToolType]
public sealed class ProjectOverviewTools(ProjectOverviewService overview)
{
    [McpServerTool(Name = "get_project_overview")]
    [Description("Overview of the projects that are not archived, in order of code: for each one client (with the client's personal mark), billable, billing type and billing class (billingClass: HOURLY by the hour, FIXED fixed fee, NOT_BILLABLE not billable; missingRate true for an hourly project without a rate), phase (" + McpDescriptions.Phases + "; null = «phase to be assigned»), linked working folders, last activity (day and source: ENTRIES time entries, MACHINE machine hours; null if never worked on), machine hours and human hours of the last eight weeks (two distinct series, never to be added up; weeks gives the Mondays, from the oldest week to the current one), machineSharedWith (the non-archived projects that share at least one folder with it, hence the same machine hours), status line, next step and the UTC instant when they were written. The totals per week count shared machine hours only once.")]
    public Task<ProjectOverview> Overview(
        [Description("Only the projects of this billing class: HOURLY (billable by the hour), FIXED (billable with a fixed fee), NOT_BILLABLE (not billable). Omitted or empty: all.")] string? billingClass = null,
        CancellationToken cancellationToken = default) =>
        overview.GetAsync(billingClass, cancellationToken);

    [McpServerTool(Name = "record_project_status")]
    [Description("Writes the status line and the next step of a project, overwriting the previous ones; the service sets date and time. Usually called at the end of a work session with the session's working folder, taking the two texts from the project's freshly updated status file (for example STATUS.md). With folder the project is found from the folder's link, as for machine hours; among the folder's projects those closed (CLOSED) or archived are ignored. If more than one remains the error lists the candidates: call again with projectId. A folder that is not linked gives an error and writes nothing.")]
    public Task<ProjectStatusRecorded> RecordStatus(
        [Description("Status line: where the project has got to, up to 300 characters.")] string statusText,
        [Description("Next step, up to 300 characters; empty if there is none.")] string nextStep,
        [Description("Working folder of the session, for example C:\\Projects\\my-app.")] string? folder = null,
        [Description("Project; required if the folder has more than one open project. With folder, it must be one of the folder's projects.")] long? projectId = null,
        CancellationToken cancellationToken = default) =>
        overview.RecordStatusAsync(statusText, nextStep, folder, projectId, cancellationToken);
}
