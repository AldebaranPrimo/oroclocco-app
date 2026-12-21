// Strumenti MCP delle ore macchina: registrazione delle sessioni di Claude Code, confronto con le ore uomo, elenco e
// cancellazione delle sessioni, abbinamenti fra cartelle di lavoro e progetti, segnalazioni ignorate e ripristinate (giorni
// scoperti, cartelle temporanee). Le regole stanno in MachineHoursService;
// le stesse funzioni sono nell'API delle pagine (MachineHoursEndpoints).
// Nomi e descrizioni in inglese per ogni lingua; le conferme restituite all'utente seguono la lingua scelta (McpTexts).

using System.ComponentModel;
using Microsoft.Extensions.Localization;
using ModelContextProtocol.Server;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Mcp;

/// <summary>Ore macchina esposte ai client MCP.</summary>
[McpServerToolType]
public sealed class MachineHoursTools(MachineHoursService machineHours)
{
    // Il testo segue la cultura dell'interfaccia del momento in cui si legge, quindi un localizzatore unico basta; non passa
    // dal costruttore, come negli altri strumenti che le prove creano con «new».
    private static readonly IStringLocalizer<McpTexts> Messages = Localizers.Create<McpTexts>();

    private const string LinkedFolderIdDescription = "Id of the linked folder, from list_folder_links.";
    private const string FolderAsListedDescription = "Folder, as list_unlinked_folders shows it.";

    [McpServerTool(Name = "record_machine_session")]
    [Description("Records the machine hours of a Claude Code session: the given intervals replace those already recorded for the same session, so repeating the recording creates no duplicates. Normally the script strumenti/ore-macchina/ore_macchina.py does it.")]
    public Task<MachineSessionsRecorded> Record(
        [Description("Id of the Claude Code session.")] string sessionId,
        [Description("Folder where the session was opened, as Claude Code writes it.")] string folder,
        [Description("Work intervals, with ISO 8601 times with an offset, for example 2026-11-19T08:30:00Z; each lasts at least one second.")] MachineInterval[] intervals,
        [Description("Version of the script that measured the intervals.")] string scriptVersion,
        [Description("Prevailing git branch of the session.")] string? gitBranch = null,
        [Description("Title of the session read from the transcript (never the text of the messages); cut beyond 200 characters. Without a title the one already recorded stays.")] string? title = null,
        CancellationToken cancellationToken = default) =>
        machineHours.RecordAsync([new MachineSessionDraft(sessionId, folder, gitBranch, intervals, scriptVersion, title)], cancellationToken);

    [McpServerTool(Name = "compare_machine_hours")]
    [Description("Compares machine hours and human hours by day and group of projects: the group is the projects of the session's folder (projectIds, names joined by « + »), usually just one. Machine hours are the union of the intervals of the group's sessions (parallel sessions do not add up); human hours are the entries of its projects, billable or not, each counted in a single row of the day. Folders without a link appear without projects (empty projectIds), with temporary true if the folder is temporary and so not to be linked. A day is uncovered if the group has machine hours above the threshold, none of its projects has human hours, at least one is not personal and the row is not dismissed: personal projects are never uncovered. dismissed true marks a day the user asked not to see any more (dismiss_uncovered_day): it stays in the list but is not uncovered and must not be reported. In a work session on a project always pass folder, the session's working folder, so that only the rows of that project remain: the view of all projects is asked for only when the user explicitly wants it.")]
    public Task<MachineComparison> Compare(
        [Description(McpDescriptions.From)] string from,
        [Description(McpDescriptions.To)] string to,
        [Description("true to keep only the uncovered days.")] bool onlyUncovered = false,
        [Description("Threshold in minutes of machine hours for a day without human hours to be uncovered.")] int minimumMinutes = MachineHoursService.DefaultMinimumMinutes,
        [Description("Working folder of the current session: only the rows of the projects of the linked folder that contains it remain, none if it is not linked. Without it, all projects.")] string? folder = null,
        CancellationToken cancellationToken = default) =>
        machineHours.CompareAsync(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to), onlyUncovered, minimumMinutes, folder, cancellationToken);

    [McpServerTool(Name = "dismiss_uncovered_day")]
    [Description("Dismisses an uncovered day: to use when the user says they no longer want to see the warning of that day for a project (for example «stop flagging ACME_WEB on 14 November»). Pass all the projectIds of the comparison row: the row stays in the comparison with dismissed true, but it is no longer uncovered. Dismissing again changes nothing; restore_uncovered_day brings it back.")]
    public async Task<string> DismissDay(
        [Description("Day, " + McpDescriptions.Date + ".")] string date,
        [Description("Projects of the comparison row (projectIds), all of them.")] long[] projectIds,
        CancellationToken cancellationToken = default)
    {
        await machineHours.DismissDayAsync(TimeConverter.ParseDate(date), projectIds, cancellationToken);
        return Messages["Day_Dismissed", date, string.Join(", ", projectIds)];
    }

    [McpServerTool(Name = "restore_uncovered_day")]
    [Description("Flags again a day dismissed with dismiss_uncovered_day, for the given projects: to use when the user wants to see that warning again. If the day was not dismissed nothing changes.")]
    public async Task<string> RestoreDay(
        [Description("Day, " + McpDescriptions.Date + ".")] string date,
        [Description("Projects of the comparison row (projectIds).")] long[] projectIds,
        CancellationToken cancellationToken = default)
    {
        await machineHours.RestoreDayAsync(TimeConverter.ParseDate(date), projectIds, cancellationToken);
        return Messages["Day_Restored", date, string.Join(", ", projectIds)];
    }

    [McpServerTool(Name = "dismiss_temporary_folder")]
    [Description("Dismisses the warning of a temporary folder used on several days: to use when the user says they no longer want to see it. The folder stays in list_unlinked_folders with dismissed true and anomaly false; letter case and slashes do not matter. Dismissing again changes nothing; restore_temporary_folder brings it back.")]
    public async Task<string> DismissFolder(
        [Description(FolderAsListedDescription)] string folder,
        CancellationToken cancellationToken = default)
    {
        await machineHours.DismissFolderAsync(folder, cancellationToken);
        return Messages["Folder_Dismissed", folder];
    }

    [McpServerTool(Name = "restore_temporary_folder")]
    [Description("Flags again a folder dismissed with dismiss_temporary_folder: to use when the user wants to see that warning again. If the folder was not dismissed nothing changes.")]
    public async Task<string> RestoreFolder(
        [Description(FolderAsListedDescription)] string folder,
        CancellationToken cancellationToken = default)
    {
        await machineHours.RestoreFolderAsync(folder, cancellationToken);
        return Messages["Folder_Restored", folder];
    }

    [McpServerTool(Name = "list_machine_sessions")]
    [Description("Lists the sessions with machine hours in the period, from the most recent, each with only the intervals that start in the period and the projects derived from the folder (projectIds).")]
    public Task<IReadOnlyList<MachineSessionView>> ListSessions(
        [Description(McpDescriptions.From)] string from,
        [Description(McpDescriptions.To)] string to,
        [Description("Only the sessions whose folder is linked to this project too.")] long? projectId = null,
        CancellationToken cancellationToken = default) =>
        machineHours.ListSessionsAsync(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to), projectId, cancellationToken);

    [McpServerTool(Name = "delete_machine_session")]
    [Description("Deletes a session and its machine hours. If the transcript still exists on the computer, the next run of the script records it again.")]
    public async Task<string> DeleteSession([Description("Id of the session.")] string sessionId, CancellationToken cancellationToken = default)
    {
        await machineHours.DeleteSessionAsync(sessionId, cancellationToken);
        return Messages["Session_Deleted", sessionId];
    }

    [McpServerTool(Name = "list_folder_links")]
    [Description("Lists the linked working folders, each with its id and its projects (one or more, on an equal footing).")]
    public Task<IReadOnlyList<MachineFolderLink>> ListLinks(CancellationToken cancellationToken = default) =>
        machineHours.ListLinksAsync(cancellationToken);

    [McpServerTool(Name = "link_folder")]
    [Description("Adds a project to the links of a working folder, also for the sessions already recorded. It applies to the folder and to those it contains, unless a more specific link exists; letter case and slashes do not matter. If the folder is already linked, the project is added to the others without replacing them: the folder's machine hours go to the group of its projects (for example a project and its fixed fee). To replace a project: unlink_folder_project and then link_folder. Temporary folders (under AppData\\Local\\Temp or the scratch-workspaces of Claude Desktop) are never linked: the request is refused.")]
    public Task<MachineFolderLink> LinkFolder(
        [Description("Folder, for example C:\\Projects\\my-app.")] string folder,
        [Description("Project to add.")] long projectId,
        CancellationToken cancellationToken = default) =>
        machineHours.LinkFolderAsync(folder, projectId, cancellationToken);

    [McpServerTool(Name = "unlink_folder_project")]
    [Description("Removes a project from the links of a working folder. With the last project the link disappears and the folder's sessions go back to unlinked, unless a more general link exists; no hours are lost.")]
    public async Task<string> UnlinkProject(
        [Description(LinkedFolderIdDescription)] long id,
        [Description("Project to remove.")] long projectId,
        CancellationToken cancellationToken = default)
    {
        await machineHours.UnlinkProjectAsync(id, projectId, cancellationToken);
        return Messages["FolderProject_Removed", projectId, id];
    }

    [McpServerTool(Name = "delete_folder_link")]
    [Description("Deletes the link of a working folder with all its projects: its sessions go back to unlinked, unless a more general link exists.")]
    public async Task<string> DeleteLink([Description(LinkedFolderIdDescription)] long id, CancellationToken cancellationToken = default)
    {
        await machineHours.DeleteLinkAsync(id, cancellationToken);
        return Messages["FolderLink_Deleted", id];
    }

    [McpServerTool(Name = "list_unlinked_folders")]
    [Description("Lists the folders with machine hours that no link covers, with the total time, from the most recent. temporary marks a temporary folder (scratch folder of a session or test area of Claude Desktop): its hours stay, but it is never linked. anomaly marks a temporary folder used on several days and not dismissed: it is becoming the folder of a real project and the work should move to a real folder. dismissed true marks a folder the user asked not to see any more (dismiss_temporary_folder): it must not be reported. titles are the titles of the folder's sessions, from the most recent (at most 5): they tell the user which work was done there. In a work session always pass folder, the session's working folder: the list of all folders is asked for only when the user explicitly wants it.")]
    public Task<IReadOnlyList<UnmatchedFolder>> ListUnmatched(
        [Description("Working folder of the current session: only the folder itself and those that contain it or that it contains remain, regardless of letter case and slashes. Without it, all folders.")] string? folder = null,
        CancellationToken cancellationToken = default) =>
        machineHours.ListUnmatchedFoldersAsync(folder, cancellationToken);
}
