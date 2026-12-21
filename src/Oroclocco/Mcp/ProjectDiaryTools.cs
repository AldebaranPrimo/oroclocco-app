// Strumento MCP del diario dei progetti: lo stesso contenuto della pagina «Diario» (GET /api/diary), cioè tutte le voci
// concluse di uno o più progetti divise per mese, con stato e totali. Le regole stanno in ProjectDiaryService.
// Nome e descrizione in inglese per ogni lingua.

using System.ComponentModel;
using ModelContextProtocol.Server;
using Oroclocco.Domain;

namespace Oroclocco.Mcp;

/// <summary>Diario dei progetti, esposto ai client MCP.</summary>
[McpServerToolType]
public sealed class ProjectDiaryTools(ProjectDiaryService diary)
{
    // I codici sono quelli di DiaryStatuses; il significato è qui in inglese perché la costante del dominio è in italiano.
    private const string Statuses = "TO_INVOICE (to be invoiced), INVOICED (invoiced), NOT_BILLABLE (not billable)";

    [McpServerTool(Name = "get_project_diary")]
    [Description("Diary of one or more projects, archived ones included: all finished entries (entries with a running timer are left out), from the most recent, split by calendar month (month YYYY-MM, decided by the start day in the user's time zone), with no limit on their number. Each entry has its status (" + Statuses + ": an entry with an invoicing date is invoiced whatever its billable flag) and the full entry, with times, description, internal note, tags, invoicing date and reference. Each month and the whole (totals) have the number of entries and the seconds in all, to be invoiced, invoiced and not billable, plus the amount to be invoiced in euros: the sum of the amounts of the single entries, each rounded to the cent as in the file for the client. The hours to be invoiced of fixed-fee projects (billingType FIXED) are included in toInvoiceSeconds and also counted apart in toInvoiceFixedSeconds, but stay out of the amount. firstDate and lastDate are the day of the oldest and of the most recent entry among those returned.")]
    public Task<ProjectDiary> Diary(
        [Description("Projects, one or more.")] long[] projectIds,
        [Description("Only the entries in this status: TO_INVOICE, INVOICED or NOT_BILLABLE; months and totals count only those. Omitted or empty: all.")] string? status = null,
        CancellationToken cancellationToken = default) =>
        diary.GetAsync(projectIds, status, cancellationToken);
}
