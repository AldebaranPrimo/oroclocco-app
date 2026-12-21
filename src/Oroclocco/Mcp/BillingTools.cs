// Strumenti MCP per la fatturazione. Le regole stanno in BillingService. Nomi e descrizioni in inglese per ogni lingua.

using System.ComponentModel;
using ModelContextProtocol.Server;
using Oroclocco.Domain;

namespace Oroclocco.Mcp;

/// <summary>Ore da fatturare e segno di fatturato, esposti ai client MCP.</summary>
[McpServerToolType]
public sealed class BillingTools(BillingService billing)
{
    [McpServerTool(Name = "list_uninvoiced")]
    [Description("Billable hours, finished and not yet invoiced, by project, with first and last date.")]
    public Task<IReadOnlyList<UninvoicedLine>> Uninvoiced(
        [Description("Only this project.")] long? projectId = null, CancellationToken cancellationToken = default) =>
        billing.UninvoicedAsync(projectId, cancellationToken);

    [McpServerTool(Name = "mark_invoiced")]
    [Description("Marks as invoiced the entries of a project in a period. Without confirm=true it only shows the preview and writes nothing: call it like that first and show the result to the user.")]
    public Task<InvoiceMarking> MarkInvoiced(
        long projectId,
        [Description(McpDescriptions.From)] string from,
        [Description(McpDescriptions.To)] string to,
        [Description("Invoicing date, " + McpDescriptions.Date + "; default: the last day of the month in which the period ends.")] string? invoicedOn = null,
        [Description("Invoice reference, for example its number; optional.")] string? invoiceReference = null,
        [Description("true to really write.")] bool confirm = false,
        CancellationToken cancellationToken = default) =>
        billing.MarkInvoicedAsync(
            projectId,
            TimeConverter.ParseDate(from),
            TimeConverter.ParseDate(to),
            invoicedOn is null ? null : TimeConverter.ParseDate(invoicedOn),
            invoiceReference,
            confirm,
            cancellationToken);

    [McpServerTool(Name = "clear_invoiced")]
    [Description("Removes the invoiced mark, with date and reference, from the given entries, which become editable again. Explicit action: use it only when the user asks for it.")]
    public Task<InvoiceCleared> ClearInvoiced(
        [Description("Entries to remove the mark from.")] long[] entryIds, CancellationToken cancellationToken = default) =>
        billing.ClearInvoicedAsync(entryIds, cancellationToken);
}
