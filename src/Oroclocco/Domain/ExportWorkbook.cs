// Costruisce il file Excel consegnato al cliente: un'impostazione simile al «Summary report» di Clockify, con il logo e la
// persona di riferimento. Lo sfondo resta bianco perché il file viene inoltrato e stampato. Nome del foglio, titoli,
// riga di totale e formato delle date vengono dai testi di esportazione (ExportTexts) nella lingua scelta; i numeri sono
// veri numeri e le date vere date di Excel, che le mostra con i separatori di chi apre il file.

using System.Globalization;
using System.Reflection;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;
using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>
/// Riga di un progetto: una per ogni voce, anche quando più voci hanno la stessa descrizione. Id serve all'anteprima per
/// aprire la voce; Start è l'inizio nel fuso dell'utente e dà il giorno della colonna «Data». Amount è l'importo delle sole
/// ore fatturabili della voce, zero per un forfait. Tags sono i nomi delle etichette separati da virgola, vuoti se
/// l'esportazione non le comprende o la voce non ne ha. End, Billable, InvoicedOn (AAAA-MM-GG, null se non fatturata) e
/// InvoiceReference servono solo all'anteprima, per il grafico dei giorni: il file non li usa.
/// </summary>
public sealed record ExportDescriptionLine(
    long Id,
    string Start,
    string Description,
    long Seconds,
    decimal Amount,
    string Tags = "",
    string End = "",
    bool Billable = false,
    string? InvoicedOn = null,
    string? InvoiceReference = null);

/// <summary>
/// Blocco di un progetto, con il nome da mostrare, la persona di riferimento e le righe delle voci; Amount è la somma degli
/// importi delle righe. FixedLabel è la dicitura del
/// forfait, null per un progetto a ore: in quel caso importi e totale del blocco valgono zero e nel file restano vuoti.
/// </summary>
public sealed record ExportProjectBlock(
    string Title, string ContactPerson, long Seconds, decimal Amount, IReadOnlyList<ExportDescriptionLine> Lines, string? FixedLabel = null);

/// <summary>Genera i byte del file .xlsx.</summary>
public static class ExportWorkbook
{
    private const int HeaderRow = 3;
    private const string LogoResource = "oroclocco-logo.png";

    /// <summary>
    /// Crea il foglio con i blocchi indicati, una riga per voce, e una riga finale di totale per il periodo, con i testi
    /// nella lingua di <paramref name="texts"/>. Con includeDates, dopo il progetto c'è la colonna «Data» con il giorno di
    /// ogni voce come data di Excel; con includeTags, dopo la descrizione c'è la colonna «Etichette».
    /// Ogni colonna aggiunta sposta di uno quelle che la seguono. firstDate e lastDate sono in AAAA-MM-GG.
    /// </summary>
    public static byte[] Build(
        IStringLocalizer<ExportTexts> texts,
        IReadOnlyList<ExportProjectBlock> blocks,
        string firstDate,
        string lastDate,
        bool includeTags = false,
        bool includeDates = false)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(texts["Sheet_Name"]);
        var layout = new Layout(includeTags, includeDates, texts["Format_ExcelDate"]);

        WriteHeader(sheet, layout, texts);

        var row = HeaderRow + 1;
        foreach (var block in blocks)
        {
            // Un forfait mostra la sua dicitura e nessun importo: le ore restano per verificare se il forfait era giusto.
            var isFixed = block.FixedLabel is not null;
            WriteRow(sheet, layout, row, block.Title, null, block.FixedLabel ?? "", "", block.ContactPerson, block.Seconds, isFixed ? null : block.Amount);
            var projectRow = sheet.Range(row, 1, row, layout.Columns);
            projectRow.Style.Font.Bold = true;
            projectRow.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF4D6");
            row++;

            foreach (var line in block.Lines)
            {
                // L'inizio della voce comincia con il suo giorno AAAA-MM-GG nel fuso dell'utente.
                WriteRow(sheet, layout, row, "", ParseDay(line.Start[..10]), line.Description, line.Tags, block.ContactPerson, line.Seconds, isFixed ? null : line.Amount);
                row++;
            }
        }

        sheet.Range(HeaderRow, 1, row - 1, layout.Columns).SetAutoFilter();

        var totalSeconds = blocks.Sum(block => block.Seconds);
        var totalAmount = blocks.Sum(block => block.Amount);
        string dateFormat = texts["Format_Date"];
        string total = texts["Total", FormatDay(firstDate, dateFormat), FormatDay(lastDate, dateFormat)];
        WriteRow(sheet, layout, row, total, null, "", "", "", totalSeconds, totalAmount);
        var totalRow = sheet.Range(row, 1, row, layout.Columns);
        totalRow.Style.Font.Bold = true;
        totalRow.Style.Border.TopBorder = XLBorderStyleValues.Medium;

        sheet.Column(1).Width = 42;
        if (includeDates)
        {
            sheet.Column(layout.Date).Width = 27;
        }

        sheet.Column(layout.Description).Width = 78;
        if (includeTags)
        {
            sheet.Column(layout.Tags).Width = 22;
            sheet.Column(layout.Tags).Style.Alignment.WrapText = true;
        }

        sheet.Column(layout.Contact).Width = 29;
        sheet.Column(layout.Duration).Width = 13;
        sheet.Column(layout.Hours).Width = 19;
        sheet.Column(layout.Amount).Width = 16;
        sheet.Column(layout.Description).Style.Alignment.WrapText = true;
        sheet.Range(HeaderRow + 1, 1, row, layout.Columns).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        sheet.Range(HeaderRow + 1, layout.Duration, row, layout.Duration).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;

        // I titoli restano a sinistra: a destra li coprirebbe il pulsante del filtro.
        sheet.Range(HeaderRow, 1, HeaderRow, layout.Columns).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        sheet.SheetView.FreezeRows(HeaderRow);
        sheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        sheet.PageSetup.FitToPages(1, 0);

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static void WriteHeader(IXLWorksheet sheet, Layout layout, IStringLocalizer<ExportTexts> texts)
    {
        sheet.Row(1).Height = 52;
        using (var logo = Assembly.GetExecutingAssembly().GetManifestResourceStream(LogoResource)
            ?? throw new InvalidOperationException($"Risorsa {LogoResource} mancante."))
        {
            sheet.AddPicture(logo, XLPictureFormat.Png, "Logo Oroclocco").MoveTo(sheet.Cell(1, 1), 6, 8).WithSize(216, 54);
        }

        sheet.Cell(HeaderRow, 1).Value = texts["Header_Project"].Value;
        if (layout.IncludeDates)
        {
            sheet.Cell(HeaderRow, layout.Date).Value = texts["Header_Date"].Value;
        }

        sheet.Cell(HeaderRow, layout.Description).Value = texts["Header_Description"].Value;
        if (layout.IncludeTags)
        {
            sheet.Cell(HeaderRow, layout.Tags).Value = texts["Header_Tags"].Value;
        }

        sheet.Cell(HeaderRow, layout.Contact).Value = texts["Header_ContactPerson"].Value;
        sheet.Cell(HeaderRow, layout.Duration).Value = texts["Header_Duration"].Value;
        sheet.Cell(HeaderRow, layout.Hours).Value = texts["Header_Hours"].Value;
        sheet.Cell(HeaderRow, layout.Amount).Value = texts["Header_Amount"].Value;

        var header = sheet.Range(HeaderRow, 1, HeaderRow, layout.Columns);
        header.Style.Font.Bold = true;
        header.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
    }

    // Un importo null lascia la cella vuota, come per le righe di un forfait; così una data null, come sulla riga del
    // progetto e su quella del totale. Data ed etichette si scrivono solo se c'è la colonna.
    private static void WriteRow(
        IXLWorksheet sheet, Layout layout, int row, string project, DateOnly? date, string description, string tags, string contactPerson, long seconds, decimal? amount)
    {
        sheet.Cell(row, 1).Value = project;
        if (layout.IncludeDates && date is { } day)
        {
            sheet.Cell(row, layout.Date).Value = day.ToDateTime(TimeOnly.MinValue);
            sheet.Cell(row, layout.Date).Style.DateFormat.Format = layout.ExcelDateFormat;
        }

        sheet.Cell(row, layout.Description).Value = description;
        if (layout.IncludeTags)
        {
            sheet.Cell(row, layout.Tags).Value = tags;
        }

        sheet.Cell(row, layout.Contact).Value = contactPerson;
        sheet.Cell(row, layout.Duration).Value = FormatDuration(seconds);
        sheet.Cell(row, layout.Hours).Value = Durations.ToHours(seconds);
        sheet.Cell(row, layout.Hours).Style.NumberFormat.Format = "0.00";
        if (amount is { } value)
        {
            sheet.Cell(row, layout.Amount).Value = value;
        }

        sheet.Cell(row, layout.Amount).Style.NumberFormat.Format = "#,##0.00";
    }

    // Posizione delle colonne: la data, se c'è, sta subito dopo il progetto; le etichette, se ci sono, subito dopo la
    // descrizione. Ciascuna sposta di uno le colonne che seguono. ExcelDateFormat è il formato delle celle della data.
    private sealed record Layout(bool IncludeTags, bool IncludeDates, string ExcelDateFormat)
    {
        public int Date => 2;

        public int Description => IncludeDates ? 3 : 2;

        public int Tags => Description + 1;

        public int Contact => Description + (IncludeTags ? 2 : 1);

        public int Duration => Contact + 1;

        public int Hours => Contact + 2;

        public int Amount => Contact + 3;

        public int Columns => Amount;
    }

    private static string FormatDuration(long seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600:00}:{seconds % 3600 / 60:00}:{seconds % 60:00}");

    private static DateOnly ParseDay(string isoDate) => DateOnly.ParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    // Giorno scritto come testo nel formato della lingua; la cultura invariante tiene «/» come separatore, qualunque sia
    // la lingua della macchina.
    private static string FormatDay(string isoDate, string format) => ParseDay(isoDate).ToString(format, CultureInfo.InvariantCulture);
}
