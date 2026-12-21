// Strumenti MCP per clienti, progetti, attività ed etichette. Le regole stanno in CatalogService.
// Nomi e descrizioni in inglese per ogni lingua; le conferme restituite all'utente seguono la lingua scelta (McpTexts).

using System.ComponentModel;
using Microsoft.Extensions.Localization;
using ModelContextProtocol.Server;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Mcp;

/// <summary>Anagrafiche del registro, esposte ai client MCP.</summary>
[McpServerToolType]
public sealed class CatalogTools(CatalogService catalog)
{
    // Il testo segue la cultura dell'interfaccia del momento in cui si legge, quindi un localizzatore unico basta; non passa
    // dal costruttore perché le prove creano gli strumenti con «new».
    private static readonly IStringLocalizer<McpTexts> Messages = Localizers.Create<McpTexts>();

    private const string ArchivedDescription = "true to archive, false to restore.";
    private const string KeepDescription = "Omitted fields stay as they are.";
    private const string ClientFullNameDescription = "Full legal name of the client, shown in exports instead of the short code.";
    private const string ClientRateDescription = "Hourly rate of the client in cents, inherited by its projects that have no rate of their own.";
    private const string ClientPersonalDescription = "Personal client: its projects are the user's own projects, highlighted in the interface; new entries on them are created non-billable.";
    private const string ClientColorDescription = "Client color, #RRGGBB: it is the band of the entries in the calendar and the base of the shades of its projects; empty string to go back to the automatic one.";
    private const string ProjectColorDescription = "Project's own color, #RRGGBB; if omitted or empty the project takes a shade of the client's color.";
    private const string ProjectRateDescription = "Project's own hourly rate in cents; if omitted the project inherits the client's rate.";
    private const string BillingTypeDescription = "How the project is billed: HOURLY (by the hour, with the rate) or FIXED (fixed fee: a fixed amount, kept out of the export totals).";
    private const string FixedAmountDescription = "Amount of the fixed fee in cents, greater than zero; required for a FIXED project.";
    private const string FixedQuantityDescription = "Number of days or hours of the fixed fee, decimals allowed; optional, greater than zero.";
    private const string FixedUnitDescription = "Unit of the fixed-fee quantity: DAYS (default) or HOURS.";
    private const string FixedDescriptionDescription = "Short description of the fixed fee, shown in exports after the standard wording.";
    private const string ContactPersonDescription = "Person to notify or to deliver the hours to.";
    private const string ProjectFullNameDescription = "Full name, shown in exports instead of the short code.";
    private const string PhaseDescription = "Progress phase of the project, one of these codes: " + McpDescriptions.Phases + ". Without a phase the project is «phase to be assigned».";

    [McpServerTool(Name = "list_clients")]
    [Description("Lists the clients.")]
    public Task<IReadOnlyList<Client>> ListClients(
        [Description("Include archived clients.")] bool includeArchived = false, CancellationToken cancellationToken = default) =>
        catalog.ListClientsAsync(includeArchived, cancellationToken);

    [McpServerTool(Name = "add_client")]
    [Description("Adds a client.")]
    public Task<Client> AddClient(
        [Description("Short code of the client.")] string name,
        [Description("Currency, default EUR.")] string? currency = null,
        string? note = null,
        string? email = null,
        string? address = null,
        [Description(ClientFullNameDescription)] string? fullName = null,
        [Description(ClientRateDescription)] long? hourlyRateCents = null,
        [Description(ClientPersonalDescription + " Default false.")] bool? personal = null,
        [Description(ClientColorDescription)] string? color = null,
        CancellationToken cancellationToken = default) =>
        catalog.AddClientAsync(new ClientDraft(name, currency, note, email, address, fullName, hourlyRateCents, personal, color), cancellationToken);

    [McpServerTool(Name = "update_client")]
    [Description($"Updates a client. {KeepDescription}")]
    public Task<Client> UpdateClient(
        long id,
        string? name = null,
        string? currency = null,
        string? note = null,
        string? email = null,
        string? address = null,
        [Description(ClientFullNameDescription)] string? fullName = null,
        [Description(ClientRateDescription)] long? hourlyRateCents = null,
        [Description("true to remove the client's rate: takes precedence over hourlyRateCents.")] bool removeHourlyRate = false,
        [Description(ClientPersonalDescription)] bool? personal = null,
        [Description(ClientColorDescription)] string? color = null,
        CancellationToken cancellationToken = default) =>
        catalog.UpdateClientAsync(id, new ClientPatch(name, currency, note, email, address, fullName, hourlyRateCents, removeHourlyRate, personal, color), cancellationToken);

    [McpServerTool(Name = "archive_client")]
    [Description("Archives or restores a client.")]
    public Task<Client> ArchiveClient(long id, [Description(ArchivedDescription)] bool archived = true, CancellationToken cancellationToken = default) =>
        catalog.ArchiveClientAsync(id, archived, cancellationToken);

    [McpServerTool(Name = "delete_client")]
    [Description("Deletes a client that has no projects.")]
    public async Task<string> DeleteClient(long id, CancellationToken cancellationToken = default)
    {
        await catalog.DeleteClientAsync(id, cancellationToken);
        return Messages["Client_Deleted", id];
    }

    [McpServerTool(Name = "list_projects")]
    [Description("Lists the projects.")]
    public Task<IReadOnlyList<Project>> ListProjects(
        [Description("Only this client.")] long? clientId = null,
        [Description("Include archived projects.")] bool includeArchived = false,
        CancellationToken cancellationToken = default) =>
        catalog.ListProjectsAsync(clientId, includeArchived, cancellationToken);

    [McpServerTool(Name = "add_project")]
    [Description("Adds a project.")]
    public Task<Project> AddProject(
        [Description("Short code of the project.")] string name,
        [Description("Client, optional.")] long? clientId = null,
        [Description(ProjectColorDescription)] string? color = null,
        string? note = null,
        [Description("Billable, default true.")] bool? billable = null,
        [Description(ProjectRateDescription)] long? hourlyRateCents = null,
        [Description(ContactPersonDescription)] string? contactPerson = null,
        [Description(ProjectFullNameDescription)] string? fullName = null,
        [Description(BillingTypeDescription + " Default HOURLY.")] string? billingType = null,
        [Description(FixedAmountDescription)] long? fixedAmountCents = null,
        [Description(FixedQuantityDescription)] double? fixedQuantity = null,
        [Description(FixedUnitDescription)] string? fixedUnit = null,
        [Description(FixedDescriptionDescription)] string? fixedDescription = null,
        [Description(PhaseDescription)] string? phase = null,
        CancellationToken cancellationToken = default) =>
        catalog.AddProjectAsync(
            new ProjectDraft(name, clientId, color, note, billable, hourlyRateCents, contactPerson, fullName, billingType, fixedAmountCents, fixedQuantity, fixedUnit, fixedDescription, phase),
            cancellationToken);

    [McpServerTool(Name = "update_project")]
    [Description($"Updates a project. {KeepDescription} A project with invoiced entries cannot change client (not even to no client): the whole update is refused, no field is written, and derive_project is the way instead. A project without invoiced entries changes client freely.")]
    public Task<Project> UpdateProject(
        long id,
        string? name = null,
        long? clientId = null,
        [Description("true to remove the client: takes precedence over clientId.")] bool removeClient = false,
        [Description(ProjectColorDescription)] string? color = null,
        string? note = null,
        bool? billable = null,
        [Description(ProjectRateDescription)] long? hourlyRateCents = null,
        [Description("true to remove the project's own rate, so that it inherits the client's rate again: takes precedence over hourlyRateCents.")] bool removeHourlyRate = false,
        [Description(ContactPersonDescription)] string? contactPerson = null,
        [Description(ProjectFullNameDescription)] string? fullName = null,
        [Description(BillingTypeDescription)] string? billingType = null,
        [Description(FixedAmountDescription)] long? fixedAmountCents = null,
        [Description(FixedQuantityDescription)] double? fixedQuantity = null,
        [Description("true to remove the fixed-fee quantity: takes precedence over fixedQuantity.")] bool removeFixedQuantity = false,
        [Description(FixedUnitDescription)] string? fixedUnit = null,
        [Description(FixedDescriptionDescription)] string? fixedDescription = null,
        [Description(PhaseDescription)] string? phase = null,
        [Description("true to remove the phase, so that the project is back to «phase to be assigned»: takes precedence over phase.")] bool removePhase = false,
        CancellationToken cancellationToken = default) =>
        catalog.UpdateProjectAsync(
            id,
            new ProjectPatch(
                name, clientId, removeClient, color, note, billable, hourlyRateCents, removeHourlyRate, contactPerson, fullName,
                billingType, fixedAmountCents, fixedQuantity, removeFixedQuantity, fixedUnit, fixedDescription, phase, removePhase),
            cancellationToken);

    [McpServerTool(Name = "derive_project")]
    [Description("Derives a «version 2» of a project under another client: it is the way to move to another client a project with invoiced entries, which update_project refuses. The new project copies full name, note, contact person, billable, billing type, own rate, fixed-fee data and own color, and is added to the working folders of the old one, next to it (the machine hours of those folders go to the group of the two, and the uncovered days dismissed for the old one stay dismissed). The old project moves to phase CLOSED and keeps all its entries, invoiced or not. The client can also be the same: for example a billable project that becomes non-billable gets a «version 2» under the same client. Returns the two projects (old, new).")]
    public Task<ProjectDerivation> DeriveProject(
        [Description("Starting project.")] long id,
        [Description("Client of the new project.")] long clientId,
        [Description("Code of the new project; if omitted, the old code followed by «2». It must not exist yet.")] string? name = null,
        CancellationToken cancellationToken = default) =>
        catalog.DeriveProjectAsync(id, clientId, name, cancellationToken);

    [McpServerTool(Name = "archive_project")]
    [Description("Archives or restores a project.")]
    public Task<Project> ArchiveProject(long id, [Description(ArchivedDescription)] bool archived = true, CancellationToken cancellationToken = default) =>
        catalog.ArchiveProjectAsync(id, archived, cancellationToken);

    [McpServerTool(Name = "delete_project")]
    [Description("Deletes a project that has no entries and no tasks.")]
    public async Task<string> DeleteProject(long id, CancellationToken cancellationToken = default)
    {
        await catalog.DeleteProjectAsync(id, cancellationToken);
        return Messages["Project_Deleted", id];
    }

    [McpServerTool(Name = "list_tasks")]
    [Description("Lists the tasks.")]
    public Task<IReadOnlyList<ProjectTask>> ListTasks(
        [Description("Only this project.")] long? projectId = null,
        [Description("Include archived tasks (status DONE).")] bool includeArchived = false,
        CancellationToken cancellationToken = default) =>
        catalog.ListTasksAsync(projectId, includeArchived, cancellationToken);

    [McpServerTool(Name = "add_task")]
    [Description("Adds a task to a project.")]
    public Task<ProjectTask> AddTask(string name, long projectId, [Description("Billable, default true.")] bool? billable = null, CancellationToken cancellationToken = default) =>
        catalog.AddTaskAsync(name, projectId, billable, cancellationToken);

    [McpServerTool(Name = "update_task")]
    [Description($"Updates a task. {KeepDescription}")]
    public Task<ProjectTask> UpdateTask(long id, string? name = null, bool? billable = null, CancellationToken cancellationToken = default) =>
        catalog.UpdateTaskAsync(id, name, billable, cancellationToken);

    [McpServerTool(Name = "archive_task")]
    [Description("Archives or restores a task.")]
    public Task<ProjectTask> ArchiveTask(long id, [Description(ArchivedDescription)] bool archived = true, CancellationToken cancellationToken = default) =>
        catalog.ArchiveTaskAsync(id, archived, cancellationToken);

    [McpServerTool(Name = "delete_task")]
    [Description("Deletes a task that has no entries.")]
    public async Task<string> DeleteTask(long id, CancellationToken cancellationToken = default)
    {
        await catalog.DeleteTaskAsync(id, cancellationToken);
        return Messages["Task_Deleted", id];
    }

    [McpServerTool(Name = "list_tags")]
    [Description("Lists the tags.")]
    public Task<IReadOnlyList<Tag>> ListTags(
        [Description("Include archived tags.")] bool includeArchived = false, CancellationToken cancellationToken = default) =>
        catalog.ListTagsAsync(includeArchived, cancellationToken);

    [McpServerTool(Name = "add_tag")]
    [Description("Adds a tag.")]
    public Task<Tag> AddTag(string name, CancellationToken cancellationToken = default) =>
        catalog.AddTagAsync(name, cancellationToken);

    [McpServerTool(Name = "update_tag")]
    [Description("Renames a tag.")]
    public Task<Tag> UpdateTag(long id, string name, CancellationToken cancellationToken = default) =>
        catalog.UpdateTagAsync(id, name, cancellationToken);

    [McpServerTool(Name = "archive_tag")]
    [Description("Archives or restores a tag.")]
    public Task<Tag> ArchiveTag(long id, [Description(ArchivedDescription)] bool archived = true, CancellationToken cancellationToken = default) =>
        catalog.ArchiveTagAsync(id, archived, cancellationToken);

    [McpServerTool(Name = "delete_tag")]
    [Description("Deletes a tag not used by any entry.")]
    public async Task<string> DeleteTag(long id, CancellationToken cancellationToken = default)
    {
        await catalog.DeleteTagAsync(id, cancellationToken);
        return Messages["Tag_Deleted", id];
    }
}
