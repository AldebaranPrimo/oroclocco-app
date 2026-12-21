// Strumenti MCP per l'esportazione Excel delle ore, la sua anteprima (la stessa della pagina, tabella e grafico), le fatture
// emesse e il loro riferimento. Le regole stanno in ExportService. Nomi, descrizioni e valori dei filtri in inglese.

using System.ComponentModel;
using ModelContextProtocol.Server;
using Oroclocco.Domain;

namespace Oroclocco.Mcp;

/// <summary>Esportazione per il cliente e sua anteprima, fatture emesse e riferimento della fattura, esposti ai client MCP.</summary>
[McpServerToolType]
public sealed class ExportTools(ExportService exports)
{
    private const string ProjectIdsDescription = "Only these projects; 0 means the entries without a project. Omitted or empty: all.";
    private const string InvoiceDateDescription = "Only the entries invoiced on this day, " + McpDescriptions.Date + "; requires invoiced to be invoiced or all.";
    private const string InvoiceReferenceFilterDescription = "Only the entries invoiced with exactly this reference; empty string: only those without a reference. Requires invoiced to be invoiced or all.";
    private const string TagIdsDescription = "Only the entries with at least one of these tags (ids from list_tags).";
    private const string TextDescription = "Only the entries whose description contains this text.";

    [McpServerTool(Name = "export_hours")]
    [Description("Creates the Excel file of the hours for the client and returns its path. Normally it is only a trial: it changes nothing and can be repeated at will. With forInvoice=true the entries of the file become invoiced: call it first without confirm for the preview, ask the user for the invoice reference (it can also be added later with set_invoice_reference), show the preview and only on their confirmation call it again with confirm=true. Normally what is already invoiced is excluded; to download a past invoice again use invoiced=invoiced with invoiceDate and invoiceReferenceFilter (the values given by list_invoices).")]
    public Task<ExportResult> Export(
        [Description("Only this client.")] long? clientId = null,
        [Description("Only this project; added to projectIds.")] long? projectId = null,
        [Description(ProjectIdsDescription)] long[]? projectIds = null,
        [Description("billable, non_billable or all. Default: billable for an invoice, all for a trial.")] string? billable = null,
        [Description(McpDescriptions.From + " Optional: it can be omitted when billing a whole project.")] string? from = null,
        [Description(McpDescriptions.To + " Optional.")] string? to = null,
        [Description("Invoicing status: uninvoiced (default), invoiced or all. An invoice requires uninvoiced.")] string? invoiced = null,
        [Description(InvoiceDateDescription)] string? invoiceDate = null,
        [Description(InvoiceReferenceFilterDescription)] string? invoiceReferenceFilter = null,
        [Description("true if the export is for an invoice: it needs a client or a project.")] bool forInvoice = false,
        [Description("Invoicing date, " + McpDescriptions.Date + "; default: the last day of the month of the last exported entry.")] string? invoicedOn = null,
        [Description("Invoice reference, optional.")] string? invoiceReference = null,
        [Description("true to really mark the entries of an invoice.")] bool confirm = false,
        [Description(TagIdsDescription)] long[]? tagIds = null,
        [Description(TextDescription)] string? text = null,
        [Description("true adds to the file the column with the tags of each entry (for example CALL). The file has one row per entry anyway. Default false.")] bool includeTags = false,
        [Description("true adds to the file the date column before the description, with the day of each entry (the file has one row per entry). An invoice normally does not have it. Default false.")] bool includeDates = false,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyCollection<long>? projects = projectId is { } single ? [.. projectIds ?? [], single] : projectIds;
        return exports.ExportAsync(
            new ExportRequest(
                clientId,
                projects,
                billable,
                from is null ? null : TimeConverter.ParseDate(from),
                to is null ? null : TimeConverter.ParseDate(to),
                invoiced,
                invoiceDate is null ? null : TimeConverter.ParseDate(invoiceDate),
                invoiceReferenceFilter,
                forInvoice,
                invoicedOn is null ? null : TimeConverter.ParseDate(invoicedOn),
                invoiceReference,
                confirm,
                includeTags,
                tagIds,
                text,
                includeDates),
            cancellationToken);
    }

    [McpServerTool(Name = "preview_export")]
    [Description("Preview of the export, the same as the «Export» page (table and chart of the days): it creates no file and changes nothing. For client and project it gives hours, billable hours, rate, amount, color, and one row per entry from the most recent with id, start, end, description, seconds, amount, billable, invoicing date and reference; at the top the totals (hours, billable hours, amount). The same filters as export_hours. To move an entry to another day use update_entry.")]
    public Task<ExportPreview> Preview(
        [Description("Only this client.")] long? clientId = null,
        [Description("Only this project; added to projectIds.")] long? projectId = null,
        [Description(ProjectIdsDescription)] long[]? projectIds = null,
        [Description("billable, non_billable or all. Default: all.")] string? billable = null,
        [Description(McpDescriptions.From)] string? from = null,
        [Description(McpDescriptions.To)] string? to = null,
        [Description("Invoicing status: uninvoiced (default), invoiced or all.")] string? invoiced = null,
        [Description(InvoiceDateDescription)] string? invoiceDate = null,
        [Description(InvoiceReferenceFilterDescription)] string? invoiceReferenceFilter = null,
        [Description(TagIdsDescription)] long[]? tagIds = null,
        [Description(TextDescription)] string? text = null,
        [Description("true fills in the tags of each row, like the column of the file. Default false.")] bool includeTags = false,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyCollection<long>? projects = projectId is { } single ? [.. projectIds ?? [], single] : projectIds;
        return exports.PreviewAsync(
            new ExportRequest(
                clientId,
                projects,
                billable,
                from is null ? null : TimeConverter.ParseDate(from),
                to is null ? null : TimeConverter.ParseDate(to),
                invoiced,
                invoiceDate is null ? null : TimeConverter.ParseDate(invoiceDate),
                invoiceReferenceFilter,
                IncludeTags: includeTags,
                TagIds: tagIds,
                Text: text),
            cancellationToken);
    }

    [McpServerTool(Name = "list_invoices")]
    [Description("List of the issued invoices: invoiced entries grouped by invoicing date, reference and client, from the most recent, with projects, hours, amount and entry ids. With the date, reference and projectIds of a row, export_hours downloads the same file again.")]
    public Task<IReadOnlyList<InvoiceGroup>> ListInvoices(CancellationToken cancellationToken = default) =>
        exports.ListInvoicesAsync(cancellationToken);

    [McpServerTool(Name = "set_invoice_reference")]
    [Description("Adds the invoice reference to the entries invoiced on a given date, optionally of one client or project. A different reference already present stays as it is, unless replace=true.")]
    public Task<InvoiceReferenceSet> SetReference(
        [Description("Invoicing date of the entries, " + McpDescriptions.Date + ".")] string invoicedOn,
        [Description("Invoice reference.")] string reference,
        [Description("Only this client.")] long? clientId = null,
        [Description("Only this project.")] long? projectId = null,
        [Description("true to replace a reference already present.")] bool replace = false,
        CancellationToken cancellationToken = default) =>
        exports.SetInvoiceReferenceAsync(TimeConverter.ParseDate(invoicedOn), reference, clientId, projectId, replace, cancellationToken);

    [McpServerTool(Name = "set_entries_invoice_reference")]
    [Description("Writes or replaces the invoice reference on the given entries, for example the entryIds of a row of list_invoices. Entries that are not invoiced stay as they are.")]
    public Task<InvoiceReferenceUpdated> SetReferenceOnEntries(
        [Description("Invoiced entries to give the reference to.")] long[] entryIds,
        [Description("Invoice reference.")] string reference,
        CancellationToken cancellationToken = default) =>
        exports.SetInvoiceReferenceOnEntriesAsync(entryIds, reference, cancellationToken);
}
