// Strumenti MCP per i rapporti sulle ore. I calcoli stanno in ReportService. Nomi, descrizioni e valori in inglese.

using System.ComponentModel;
using ModelContextProtocol.Server;
using Oroclocco.Domain;

namespace Oroclocco.Mcp;

/// <summary>Riepilogo e dettaglio delle ore, esposti ai client MCP.</summary>
[McpServerToolType]
public sealed class ReportTools(ReportService reports)
{
    [McpServerTool(Name = "get_hours_summary")]
    [Description("Summary of the finished hours in a period. By tag, an entry with several tags appears in several rows: totalSeconds is what counts. hourlyBillable* are only the hours billable by the hour (fixed fees excluded): by date they give the two totals of the calendar.")]
    public Task<SummaryReport> Summary(
        [Description(McpDescriptions.From)] string from,
        [Description(McpDescriptions.To)] string to,
        [Description("client, project, tag or date.")] string groupBy,
        [Description("Only this project.")] long? projectId = null,
        [Description("Only this client.")] long? clientId = null,
        CancellationToken cancellationToken = default) =>
        reports.SummaryAsync(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to), groupBy, projectId, clientId, cancellationToken);

    [McpServerTool(Name = "get_hours_detail")]
    [Description("All the finished entries of a period, without paging, with the total.")]
    public Task<DetailReport> Detail(
        [Description(McpDescriptions.From)] string from,
        [Description(McpDescriptions.To)] string to,
        [Description("Only this project.")] long? projectId = null,
        [Description("Only this client.")] long? clientId = null,
        CancellationToken cancellationToken = default) =>
        reports.DetailAsync(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to), projectId, clientId, cancellationToken);
}
