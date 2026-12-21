// Prove dell'esportazione Excel: filtri, contenuto del file, una riga per voce dalla più recente, importi arrotondati per
// voce con totali uguali alla somma delle righe, colonna della data a richiesta,
// differenza fra prova e fattura, riferimento aggiunto dopo,
// anteprima per cliente e progetto con gli stessi totali del file, elenco delle fatture emesse e loro nuovo scaricamento;
// righe dell'anteprima con fine, fatturabile e fattura e totali delle ore fatturabili, per il grafico dei giorni; strumento
// MCP dell'anteprima uguale alla pagina; fase e riga di stato del progetto non entrano mai nel file né nell'anteprima;
// testi e nomi dei file in inglese, valori italiani dei filtri ancora accettati, nessuna voce fatturata se un testo è guasto.

using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

public sealed class ExportTests : IAsyncLifetime
{
    private static readonly DateOnly November1 = new(2026, 11, 1);
    private static readonly DateOnly November30 = new(2026, 11, 30);

    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private async Task<(Client Client, Project Web, Project App)> SeedAsync(string? clientFullName = null)
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ALFA", FullName: clientFullName), env.Token);
        var web = await env.Catalog.AddProjectAsync(
            new ProjectDraft("ALFA_WEB", client.Id, HourlyRateCents: 5000, ContactPerson: "Anna", FullName: "Negozio Aurora"), env.Token);
        var app = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_APP", client.Id, HourlyRateCents: 5000), env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id), "2026-11-03T09:00", "2026-11-03T10:30", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id), "2026-11-04T09:00", "2026-11-04T10:00", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("riunione interna", web.Id, Billable: false), "2026-11-05T09:00", "2026-11-05T10:00", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("modulo contatti", app.Id), "2026-11-06T09:00", "2026-11-06T11:00", env.Token);
        return (client, web, app);
    }

    private Task<ExportResult> ExportAsync(ExportRequest request) => env.Exports.ExportAsync(request, env.Token);

    private async Task<int> InvoicedCountAsync()
    {
        await using var connection = await env.Database.OpenAsync(env.Token);
        return await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM time_entries WHERE fatturato_il IS NOT NULL");
    }

    [Fact]
    public async Task File_has_full_name_contact_person_totals_and_logo()
    {
        var (client, _, _) = await SeedAsync();

        var result = await ExportAsync(new ExportRequest(client.Id, Billable: "billable", From: November1, To: November30));

        using var workbook = new XLWorkbook(result.FilePath!);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("Riepilogo ore", sheet.Name);
        Assert.Single(sheet.Pictures);
        Assert.True(sheet.Cell(1, 2).IsEmpty());
        Assert.Equal("Persona di riferimento", sheet.Cell(3, 3).GetString());

        // Un titolo allineato a destra finirebbe sotto il pulsante del filtro.
        Assert.All(Enumerable.Range(1, 6), column => Assert.Equal(XLAlignmentHorizontalValues.Left, sheet.Cell(3, column).Style.Alignment.Horizontal));
        Assert.Equal(XLAlignmentHorizontalValues.Right, sheet.Cell(4, 4).Style.Alignment.Horizontal);

        // I progetti sono in ordine di nome: prima la sigla senza denominazione, poi la denominazione completa.
        Assert.Equal("ALFA_APP - ALFA", sheet.Cell(4, 1).GetString());
        Assert.Equal("Negozio Aurora - ALFA", sheet.Cell(6, 1).GetString());
        Assert.Equal("Anna", sheet.Cell(6, 3).GetString());
        Assert.Equal("02:30:00", sheet.Cell(6, 4).GetString());
        Assert.Equal(125m, sheet.Cell(6, 6).GetValue<decimal>());

        // Ogni voce è una riga, anche con la stessa descrizione di un'altra, e ogni riga dice a chi è destinata.
        Assert.Equal(["analisi", "analisi"], Enumerable.Range(7, 2).Select(row => sheet.Cell(row, 2).GetString()));
        Assert.Equal("Anna", sheet.Cell(7, 3).GetString());
        Assert.Equal([1m, 1.5m], Enumerable.Range(7, 2).Select(row => sheet.Cell(row, 5).GetValue<decimal>()));
        Assert.Equal([50m, 75m], Enumerable.Range(7, 2).Select(row => sheet.Cell(row, 6).GetValue<decimal>()));

        Assert.Equal("Totale (03/11/2026 - 06/11/2026)", sheet.Cell(9, 1).GetString());
        Assert.Equal(225m, sheet.Cell(9, 6).GetValue<decimal>());
        Assert.Equal(0, await InvoicedCountAsync());
    }

    [Fact]
    public async Task Tags_column_is_optional_and_does_not_change_the_lines()
    {
        var (client, web, _) = await SeedAsync();
        var call = await env.Catalog.AddTagAsync("CALL", env.Token);
        var debug = await env.Catalog.AddTagAsync("DEBUG", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id, TagIds: [debug.Id, call.Id]), "2026-11-07T09:00", "2026-11-07T09:30", env.Token);
        var request = new ExportRequest(client.Id, Billable: "billable", From: November1, To: November30);

        // Senza etichette il file ha sei colonne e una riga per ognuna delle tre voci «analisi», dalla più recente.
        using (var plain = new XLWorkbook((await ExportAsync(request)).FilePath!))
        {
            var sheet = plain.Worksheet(1);
            Assert.Equal("Persona di riferimento", sheet.Cell(3, 3).GetString());
            Assert.True(sheet.Cell(3, 7).IsEmpty());
            Assert.Equal([0.5m, 1m, 1.5m], Enumerable.Range(7, 3).Select(row => sheet.Cell(row, 5).GetValue<decimal>()));
        }

        // Con le etichette la colonna sta dopo la descrizione e porta quelle di ogni voce; le righe restano le stesse.
        var tagged = await ExportAsync(request with { IncludeTags = true });
        using (var workbook = new XLWorkbook(tagged.FilePath!))
        {
            var sheet = workbook.Worksheet(1);
            Assert.Equal(["Progetto", "Descrizione", "Etichette", "Persona di riferimento", "Ore", "Ore (decimale)", "Importo (€)"],
                Enumerable.Range(1, 7).Select(column => sheet.Cell(3, column).GetString()));
            Assert.Equal(("analisi", "CALL, DEBUG", 0.5m), (sheet.Cell(7, 2).GetString(), sheet.Cell(7, 3).GetString(), sheet.Cell(7, 6).GetValue<decimal>()));
            Assert.Equal(("analisi", "", 1m), (sheet.Cell(8, 2).GetString(), sheet.Cell(8, 3).GetString(), sheet.Cell(8, 6).GetValue<decimal>()));
            Assert.Equal(("analisi", "", 1.5m), (sheet.Cell(9, 2).GetString(), sheet.Cell(9, 3).GetString(), sheet.Cell(9, 6).GetValue<decimal>()));
            Assert.Equal("Anna", sheet.Cell(8, 4).GetString());
            Assert.Equal(250m, sheet.Cell(10, 7).GetValue<decimal>());
        }

        // L'anteprima mostra le stesse righe del file.
        var preview = await env.Exports.PreviewAsync(request with { IncludeTags = true }, env.Token);
        var lines = preview.Clients.Single().Projects.Single(project => project.ProjectId == web.Id).Lines;
        Assert.Equal([("analisi", "CALL, DEBUG"), ("analisi", ""), ("analisi", "")], lines.Select(line => (line.Description, line.Tags)));
    }

    [Fact]
    public async Task Every_entry_is_a_line_from_the_most_recent()
    {
        var (client, web, _) = await SeedAsync();
        await env.Entries.AddAsync(new TimeEntryDraft("bozza", web.Id), "2026-11-04T12:00", "2026-11-04T12:30", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id), "2026-11-06T15:00", "2026-11-06T15:30", env.Token);
        var request = new ExportRequest(client.Id, From: November1, To: November30);

        // Le tre voci «analisi» restano tre righe, ognuna al posto del suo inizio, fra la riunione del 5 e la bozza del 4.
        var preview = await env.Exports.PreviewAsync(request, env.Token);
        var lines = preview.Clients.Single().Projects.Single(project => project.ProjectId == web.Id).Lines;
        Assert.Equal(["analisi", "riunione interna", "bozza", "analisi", "analisi"], lines.Select(line => line.Description));
        Assert.Equal(
            ["2026-11-06T15:00", "2026-11-05T09:00", "2026-11-04T12:00", "2026-11-04T09:00", "2026-11-03T09:00"],
            lines.Select(line => line.Start[..16]));
        Assert.Equal([1800L, 3600L, 1800L, 3600L, 5400L], lines.Select(line => line.Seconds));
        Assert.Equal([25m, 0m, 25m, 50m, 75m], lines.Select(line => line.Amount));

        // Gli id sono quelli delle voci, per aprirle dall'anteprima.
        var listed = await env.Entries.ListAllAsync(new TimeEntryFilter(November1, November30, ProjectId: web.Id), env.Token);
        Assert.Equal(listed.Select(entry => entry.Id).Order(), lines.Select(line => line.Id).Order());

        // Il file ha lo stesso ordine: la riga del progetto, poi una riga per voce dalla più recente.
        using var workbook = new XLWorkbook((await ExportAsync(request)).FilePath!);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("Negozio Aurora - ALFA", sheet.Cell(6, 1).GetString());
        Assert.Equal(["analisi", "riunione interna", "bozza", "analisi", "analisi"], Enumerable.Range(7, 5).Select(row => sheet.Cell(row, 2).GetString()));
    }

    [Fact]
    public async Task Entries_starting_together_keep_a_stable_order_by_id()
    {
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_WEB", HourlyRateCents: 5000), env.Token);
        var first = await env.Entries.AddAsync(new TimeEntryDraft("analisi", project.Id), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        var second = await env.Entries.AddAsync(new TimeEntryDraft("analisi", project.Id), "2026-11-03T09:00", "2026-11-03T09:30", env.Token);

        var preview = await env.Exports.PreviewAsync(new ExportRequest(ProjectIds: [project.Id]), env.Token);

        Assert.Equal([second.Id, first.Id], Assert.Single(preview.Clients).Projects.Single().Lines.Select(line => line.Id));
    }

    [Fact]
    public async Task Dates_column_is_only_on_request_and_shows_the_day_of_each_entry()
    {
        var (client, _, _) = await SeedAsync();
        var request = new ExportRequest(client.Id, From: November1, To: November30);

        // Senza date il file ha le colonne di sempre.
        using (var plain = new XLWorkbook((await ExportAsync(request)).FilePath!))
        {
            var sheet = plain.Worksheet(1);
            Assert.Equal(["Progetto", "Descrizione", "Persona di riferimento", "Ore", "Ore (decimale)", "Importo (€)"],
                Enumerable.Range(1, 6).Select(column => sheet.Cell(3, column).GetString()));
            Assert.True(sheet.Cell(3, 7).IsEmpty());
            Assert.DoesNotContain(sheet.CellsUsed(), cell => cell.GetString().StartsWith("dal ", StringComparison.Ordinal));
        }

        // Con le date la colonna sta dopo il progetto, con il giorno della voce come vera data di Excel (formato gg/mm/aaaa);
        // vuota sulla riga del progetto. Le due voci «analisi» hanno ciascuna il suo giorno.
        using (var dated = new XLWorkbook((await ExportAsync(request with { IncludeDates = true })).FilePath!))
        {
            var sheet = dated.Worksheet(1);
            Assert.Equal(["Progetto", "Data", "Descrizione", "Persona di riferimento", "Ore", "Ore (decimale)", "Importo (€)"],
                Enumerable.Range(1, 7).Select(column => sheet.Cell(3, column).GetString()));
            Assert.Equal(("ALFA_APP - ALFA", ""), (sheet.Cell(4, 1).GetString(), sheet.Cell(4, 2).GetString()));
            Assert.Equal((new DateTime(2026, 11, 6), "modulo contatti"), (sheet.Cell(5, 2).GetDateTime(), sheet.Cell(5, 3).GetString()));
            Assert.Equal(("", "Negozio Aurora - ALFA"), (sheet.Cell(6, 2).GetString(), sheet.Cell(6, 1).GetString()));
            Assert.Equal((new DateTime(2026, 11, 5), "riunione interna"), (sheet.Cell(7, 2).GetDateTime(), sheet.Cell(7, 3).GetString()));
            Assert.Equal((new DateTime(2026, 11, 4), "analisi", "Anna"), (sheet.Cell(8, 2).GetDateTime(), sheet.Cell(8, 3).GetString(), sheet.Cell(8, 4).GetString()));
            Assert.Equal((new DateTime(2026, 11, 3), "analisi"), (sheet.Cell(9, 2).GetDateTime(), sheet.Cell(9, 3).GetString()));
            Assert.All(new[] { 5, 7, 8, 9 }, row =>
            {
                Assert.Equal(XLDataType.DateTime, sheet.Cell(row, 2).DataType);
                Assert.Equal("dd/mm/yyyy", sheet.Cell(row, 2).Style.DateFormat.Format);
            });
            Assert.DoesNotContain(sheet.CellsUsed(), cell => cell.GetString().StartsWith("dal ", StringComparison.Ordinal));
            Assert.Equal(225m, sheet.Cell(10, 7).GetValue<decimal>());
        }

        // Con date ed etichette: prima la data, poi la descrizione e subito dopo le etichette.
        using (var both = new XLWorkbook((await ExportAsync(request with { IncludeDates = true, IncludeTags = true })).FilePath!))
        {
            var sheet = both.Worksheet(1);
            Assert.Equal(["Progetto", "Data", "Descrizione", "Etichette", "Persona di riferimento", "Ore", "Ore (decimale)", "Importo (€)"],
                Enumerable.Range(1, 8).Select(column => sheet.Cell(3, column).GetString()));
            Assert.Equal(225m, sheet.Cell(10, 8).GetValue<decimal>());
        }

        // La data non cambia le voci esportate né la fattura.
        var invoice = await ExportAsync(request with { IncludeDates = true, ForInvoice = true, Confirm = true });
        Assert.Equal((3, true), (invoice.Entries, invoice.Marked));
    }

    [Fact]
    public async Task Internal_note_never_reaches_the_file_nor_the_preview()
    {
        var (client, web, _) = await SeedAsync();
        const string Note = "NOTA-SEGRETA da non mandare al cliente";
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id, InternalNote: Note), "2026-11-07T09:00", "2026-11-07T10:00", env.Token);
        var request = new ExportRequest(client.Id, From: November1, To: November30, IncludeTags: true);

        // Il testo cercato vale solo per la descrizione: la nota non fa entrare voci nell'esportazione.
        Assert.Equal(0, (await env.Exports.PreviewAsync(request with { Text = "NOTA-SEGRETA" }, env.Token)).Entries);

        var preview = await env.Exports.PreviewAsync(request, env.Token);
        Assert.DoesNotContain("NOTA-SEGRETA", JsonSerializer.Serialize(preview));

        var result = await ExportAsync(request);
        using var workbook = new XLWorkbook(result.FilePath!);
        Assert.DoesNotContain(workbook.Worksheet(1).CellsUsed(), cell => cell.GetString().Contains("NOTA-SEGRETA"));
    }

    [Fact]
    public async Task Preview_lines_carry_end_billable_and_invoice_for_the_chart()
    {
        var (client, web, app) = await SeedAsync();
        await ExportAsync(new ExportRequest(ProjectIds: [app.Id], ForInvoice: true, InvoicedOn: November30, InvoiceReference: "F-1", Confirm: true));

        var preview = await env.Exports.PreviewAsync(new ExportRequest(client.Id, Billable: "all", Invoiced: "all", From: November1, To: November30), env.Token);

        // Totali: tutte le ore e le sole fatturabili (la riunione interna resta fuori dalle seconde).
        Assert.Equal((19800L, 16200L), (preview.Seconds, preview.BillableSeconds));
        var projects = preview.Clients.Single().Projects;
        var shop = projects.Single(project => project.ProjectId == web.Id);
        var configurator = projects.Single(project => project.ProjectId == app.Id);
        Assert.Equal((12600L, 9000L), (shop.Seconds, shop.BillableSeconds));
        Assert.Equal((7200L, 7200L), (configurator.Seconds, configurator.BillableSeconds));

        // Ogni riga porta la fine nel fuso dell'utente, il fatturabile e, se fatturata, data e riferimento della fattura.
        var meeting = shop.Lines.Single(line => line.Description == "riunione interna");
        Assert.Equal(("2026-11-05T09:00:00+01:00", "2026-11-05T10:00:00+01:00", false), (meeting.Start, meeting.End, meeting.Billable));
        Assert.All(shop.Lines, line => Assert.Null(line.InvoicedOn));
        var invoiced = Assert.Single(configurator.Lines);
        Assert.Equal(("2026-11-06T11:00:00+01:00", true, "2026-11-30", "F-1"), (invoiced.End, invoiced.Billable, invoiced.InvoicedOn, invoiced.InvoiceReference));
    }

    [Fact]
    public async Task Mcp_preview_is_the_same_preview_of_the_page_and_hides_the_internal_note()
    {
        var (client, web, _) = await SeedAsync();
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id, InternalNote: "NOTA-SEGRETA"), "2026-11-07T09:00", "2026-11-07T10:00", env.Token);
        var request = new ExportRequest(client.Id, Billable: "all", From: November1, To: November30);

        var page = await env.Exports.PreviewAsync(request, env.Token);
        var tool = await new Oroclocco.Mcp.ExportTools(env.Exports).Preview(clientId: client.Id, billable: "all", from: "2026-11-01", to: "2026-11-30", cancellationToken: env.Token);

        Assert.Equal(JsonSerializer.Serialize(page), JsonSerializer.Serialize(tool));
        Assert.DoesNotContain("NOTA-SEGRETA", JsonSerializer.Serialize(tool));
        Assert.Equal(5, tool.Entries);
    }

    [Fact]
    public async Task Tags_and_text_restrict_the_exported_entries()
    {
        var (client, web, app) = await SeedAsync();
        var call = await env.Catalog.AddTagAsync("CALL", env.Token);
        var debug = await env.Catalog.AddTagAsync("DEBUG", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("call di avvio", web.Id, TagIds: [call.Id]), "2026-11-07T09:00", "2026-11-07T09:30", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("Analisi del modulo contatti", app.Id, TagIds: [debug.Id]), "2026-11-08T09:00", "2026-11-08T10:00", env.Token);
        var request = new ExportRequest(client.Id, From: November1, To: November30);

        // Basta una delle etichette scelte; le voci senza etichette restano fuori.
        Assert.Equal(1, (await env.Exports.PreviewAsync(request with { TagIds = [call.Id] }, env.Token)).Entries);
        Assert.Equal(2, (await env.Exports.PreviewAsync(request with { TagIds = [call.Id, debug.Id] }, env.Token)).Entries);

        // Il testo si cerca nella descrizione senza badare alle maiuscole, anche insieme alle etichette.
        Assert.Equal(3, (await env.Exports.PreviewAsync(request with { Text = "  ANALISI " }, env.Token)).Entries);
        var both = await ExportAsync(request with { Text = "analisi", TagIds = [debug.Id] });
        Assert.Equal((1, 3600L), (both.Entries, both.Seconds));
    }

    [Fact]
    public async Task Client_full_name_replaces_the_short_name_in_the_titles_but_not_in_the_file_name()
    {
        var (client, _, _) = await SeedAsync("Alfa Servizi S.r.l.");

        var result = await ExportAsync(new ExportRequest(client.Id, Billable: "billable", From: November1, To: November30));
        var preview = await env.Exports.PreviewAsync(new ExportRequest(client.Id, Billable: "billable", From: November1, To: November30), env.Token);

        using var workbook = new XLWorkbook(result.FilePath!);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("ALFA_APP - Alfa Servizi S.r.l.", sheet.Cell(4, 1).GetString());
        Assert.Equal("Negozio Aurora - Alfa Servizi S.r.l.", sheet.Cell(6, 1).GetString());
        Assert.StartsWith("Oroclocco_ore_ALFA_", result.FileName);

        var group = Assert.Single(preview.Clients);
        Assert.Equal(("ALFA", "Alfa Servizi S.r.l."), (group.ClientName, group.ClientFullName));
        Assert.Equal(["ALFA_APP - Alfa Servizi S.r.l.", "Negozio Aurora - Alfa Servizi S.r.l."], group.Projects.Select(project => project.Title));
    }

    [Fact]
    public async Task Filters_select_billable_and_single_project_without_period()
    {
        var (client, web, app) = await SeedAsync();

        var nonBillable = await ExportAsync(new ExportRequest(client.Id, Billable: "non_billable"));
        var single = await ExportAsync(new ExportRequest(ProjectIds: [app.Id]));
        var all = await ExportAsync(new ExportRequest(client.Id));

        Assert.Equal(1, nonBillable.Entries);
        Assert.Equal(0m, nonBillable.Amount);
        Assert.Equal("ALFA_APP - ALFA", Assert.Single(single.Projects).Title);
        Assert.Equal(4, all.Entries);
        Assert.Equal(web.FullName + " - ALFA", all.Projects[1].Title);
    }

    [Fact]
    public async Task Invoice_without_a_date_closes_on_the_last_day_of_the_month_of_the_last_entry()
    {
        var (client, _, _) = await SeedAsync();

        // L'orologio di prova è al 9 novembre: la data non è «oggi» ma la fine del mese delle voci.
        var done = await ExportAsync(new ExportRequest(client.Id, ForInvoice: true, Confirm: true));

        Assert.Equal("2026-11-30", done.InvoicedOn);
        var entries = (await env.Entries.ListAsync(new TimeEntryFilter(Invoiced: true), 10, 0, env.Token)).Entries;
        Assert.All(entries, entry => Assert.Equal("2026-11-30", entry.InvoicedOn));
    }

    [Fact]
    public async Task Amount_is_rounded_per_entry_and_totals_are_the_sum_of_the_lines()
    {
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_WEB", HourlyRateCents: 5000), env.Token);
        foreach (var hour in new[] { 9, 10, 11 })
        {
            await env.Entries.AddAsync(new TimeEntryDraft("analisi", project.Id), $"2026-11-03T{hour:00}:00", $"2026-11-03T{hour:00}:20", env.Token);
        }

        var request = new ExportRequest(ProjectIds: [project.Id]);
        var preview = await env.Exports.PreviewAsync(request, env.Token);
        var result = await ExportAsync(request);

        // Tre voci da venti minuti sono tre righe da 16,67 €: il totale è la loro somma, 50,01 €, uguale in anteprima e nel file.
        var shown = Assert.Single(Assert.Single(preview.Clients).Projects);
        Assert.Equal([16.67m, 16.67m, 16.67m], shown.Lines.Select(line => line.Amount));
        Assert.Equal((50.01m, 50.01m, 50.01m), (shown.Amount, preview.Amount, result.Amount));
        using var workbook = new XLWorkbook(result.FilePath!);
        Assert.Equal(50.01m, workbook.Worksheet(1).LastRowUsed()!.Cell(6).GetValue<decimal>());

        // La fattura emessa ha lo stesso importo del file.
        await ExportAsync(request with { ForInvoice = true, Confirm = true });
        Assert.Equal(50.01m, Assert.Single(await env.Exports.ListInvoicesAsync(env.Token)).Amount);
    }

    [Fact]
    public async Task Projects_with_the_same_short_name_stay_separate()
    {
        var first = await env.Catalog.AddClientAsync(new ClientDraft("ALFA"), env.Token);
        var second = await env.Catalog.AddClientAsync(new ClientDraft("BETA"), env.Token);
        var one = await env.Catalog.AddProjectAsync(new ProjectDraft("SITO", first.Id, HourlyRateCents: 5000, ContactPerson: "Anna"), env.Token);
        var two = await env.Catalog.AddProjectAsync(new ProjectDraft("SITO", second.Id, HourlyRateCents: 6000, ContactPerson: "Carlo"), env.Token);
        await env.AddHourAsync(one.Id);
        await env.AddHourAsync(two.Id, startHour: 11);

        var result = await ExportAsync(new ExportRequest());

        Assert.Equal(["SITO - ALFA", "SITO - BETA"], result.Projects.Select(project => project.Title));
        Assert.Equal(["Anna", "Carlo"], result.Projects.Select(project => project.ContactPerson));
        Assert.Equal([50m, 60m], result.Projects.Select(project => project.Amount));
    }

    [Fact]
    public async Task Test_export_can_be_repeated_and_warns_about_missing_data()
    {
        var (client, _, _) = await SeedAsync();

        var first = await ExportAsync(new ExportRequest(client.Id));
        env.Clock.Now = env.Clock.Now.AddSeconds(1);
        var second = await ExportAsync(new ExportRequest(client.Id));

        Assert.NotEqual(first.FilePath, second.FilePath);
        Assert.False(second.Marked);
        Assert.Contains(second.Warnings, warning => warning.Contains("denominazione") && warning.Contains("ALFA_APP"));
        Assert.Contains(second.Warnings, warning => warning.Contains("persona di riferimento") && warning.Contains("ALFA_APP"));
    }

    [Fact]
    public async Task Invoice_preview_writes_nothing_and_confirm_marks_exactly_what_is_exported()
    {
        var (client, _, _) = await SeedAsync();
        var request = new ExportRequest(client.Id, From: November1, To: November30, ForInvoice: true, InvoicedOn: new DateOnly(2026, 11, 30));

        var preview = await ExportAsync(request);
        Assert.Null(preview.FilePath);
        Assert.False(preview.Marked);
        Assert.Equal("billable", preview.BillableFilter);
        Assert.Equal(3, preview.Entries);
        Assert.Equal(0, await InvoicedCountAsync());

        var done = await ExportAsync(request with { Confirm = true });
        Assert.True(done.Marked);
        Assert.True(File.Exists(done.FilePath));
        Assert.Equal(3, await InvoicedCountAsync());

        // Le ore già fatturate non rientrano in una nuova fattura, e la voce non fatturabile è rimasta fuori.
        var again = await ExportAsync(request with { Confirm = true });
        Assert.Equal(0, again.Entries);
        Assert.Null(again.FilePath);
    }

    [Fact]
    public async Task Test_export_can_include_what_is_already_invoiced()
    {
        var (client, _, _) = await SeedAsync();
        await ExportAsync(new ExportRequest(client.Id, ForInvoice: true, Confirm: true));

        var withoutInvoiced = await ExportAsync(new ExportRequest(client.Id));
        var withInvoiced = await ExportAsync(new ExportRequest(client.Id, Invoiced: "all"));

        Assert.Equal(1, withoutInvoiced.Entries);
        Assert.Equal(4, withInvoiced.Entries);
    }

    [Theory]
    [InlineData(null, null, null, true, "cliente o un progetto")]
    [InlineData("all", 1L, null, true, "già fatturate")]
    [InlineData("invoiced", 1L, null, true, "già fatturate")]
    [InlineData(null, 1L, "colore", false, "Filtro fatturabile")]
    [InlineData("pagate", 1L, null, false, "stato di fatturazione")]
    public async Task Invalid_requests_are_refused(string? invoiced, long? clientId, string? billable, bool forInvoice, string message)
    {
        var request = new ExportRequest(ClientId: clientId, Billable: billable, Invoiced: invoiced, ForInvoice: forInvoice);

        var error = await Assert.ThrowsAsync<DomainRuleException>(() => ExportAsync(request));
        var previewError = await Assert.ThrowsAsync<DomainRuleException>(() => env.Exports.PreviewAsync(request, env.Token));

        Assert.Contains(message, error.Message);
        Assert.Equal(error.Message, previewError.Message);
    }

    [Fact]
    public async Task Reference_can_be_added_later_without_overwriting_another()
    {
        var (client, web, app) = await SeedAsync();
        var invoiceDate = new DateOnly(2026, 11, 30);
        await ExportAsync(new ExportRequest(ProjectIds: [web.Id], ForInvoice: true, InvoicedOn: invoiceDate, InvoiceReference: "11/2026", Confirm: true));
        await ExportAsync(new ExportRequest(ProjectIds: [app.Id], ForInvoice: true, InvoicedOn: invoiceDate, Confirm: true));

        var result = await env.Exports.SetInvoiceReferenceAsync(invoiceDate, "12/2026", client.Id, null, false, env.Token);

        Assert.Equal(1, result.Updated);
        Assert.Equal(2, result.SkippedWithOtherReference);
        var entries = (await env.Entries.ListAsync(new TimeEntryFilter(Invoiced: true), 10, 0, env.Token)).Entries;
        Assert.Equal("12/2026", entries.Single(entry => entry.ProjectId == app.Id).InvoiceReference);
        Assert.All(entries.Where(entry => entry.ProjectId == web.Id), entry => Assert.Equal("11/2026", entry.InvoiceReference));
    }

    [Fact]
    public async Task Preview_has_the_file_totals_and_writes_nothing()
    {
        var (_, web, _) = await SeedAsync();
        var internal_ = await env.Catalog.AddProjectAsync(new ProjectDraft("INTERNO"), env.Token);
        await env.AddHourAsync(internal_.Id, startHour: 14, billable: true);
        await env.AddHourAsync(null, startHour: 16);

        var preview = await env.Exports.PreviewAsync(new ExportRequest(), env.Token);

        Assert.False(Directory.Exists(env.ExportDirectory));
        Assert.Equal(0, await InvoicedCountAsync());

        // Prima il cliente, poi ciò che non ne ha; dentro, i progetti in ordine di titolo come nel file.
        Assert.Equal(["ALFA", null], preview.Clients.Select(client => client.ClientName));
        Assert.Equal(["", ""], preview.Clients.Select(client => client.ClientFullName));
        var alfa = preview.Clients[0];
        Assert.Equal(["ALFA_APP - ALFA", "Negozio Aurora - ALFA"], alfa.Projects.Select(project => project.Title));
        Assert.Equal(225m, alfa.Amount);
        var shop = alfa.Projects[1];
        Assert.Equal(web.Id, shop.ProjectId);
        Assert.Equal(3, shop.Entries);
        Assert.Equal(5000, shop.HourlyRateCents);
        Assert.False(shop.MissingFullName || shop.MissingContactPerson || shop.MissingRate);
        // Una riga per voce, dalla più recente: la riunione del 5 novembre, poi l'analisi del 4 e quella del 3.
        Assert.Equal(["riunione interna", "analisi", "analisi"], shop.Lines.Select(line => line.Description));
        Assert.Equal([0m, 50m, 75m], shop.Lines.Select(line => line.Amount));
        Assert.True(alfa.Projects[0].MissingFullName && alfa.Projects[0].MissingContactPerson);

        var others = preview.Clients[1].Projects;
        Assert.Equal(["INTERNO", "Senza progetto"], others.Select(project => project.Title));
        Assert.True(others[0].MissingRate);
        Assert.Equal((0L, "Senza progetto"), (others[1].ProjectId, others[1].Name));
        Assert.False(others[1].MissingFullName || others[1].MissingContactPerson || others[1].MissingRate);

        var file = await ExportAsync(new ExportRequest());
        Assert.Equal((file.Entries, file.Seconds, file.Amount), (preview.Entries, preview.Seconds, preview.Amount));
        Assert.Equal(file.Amount, preview.Clients.SelectMany(client => client.Projects).Sum(project => project.Amount));
        Assert.Equal(file.Warnings, preview.Warnings);
        using var workbook = new XLWorkbook(file.FilePath!);
        Assert.Equal(preview.Amount, workbook.Worksheet(1).LastRowUsed()!.Cell(6).GetValue<decimal>());
    }

    [Fact]
    public async Task File_bytes_and_name_are_returned_but_stay_out_of_the_json()
    {
        var (client, _, _) = await SeedAsync();

        var result = await ExportAsync(new ExportRequest(client.Id));

        Assert.Equal(await File.ReadAllBytesAsync(result.FilePath!, env.Token), result.Content);
        Assert.Equal(Path.GetFileName(result.FilePath), result.FileName);
        var json = JsonSerializer.Serialize(result, JsonSerializerOptions.Web);
        Assert.Contains("\"fileName\"", json);
        Assert.DoesNotContain("\"content\"", json);
    }

    [Fact]
    public async Task Several_projects_can_be_chosen_and_0_means_without_project()
    {
        var (_, web, app) = await SeedAsync();
        await env.AddHourAsync(null, startHour: 16);

        var both = await ExportAsync(new ExportRequest(ProjectIds: [web.Id, app.Id]));
        var withoutProject = await ExportAsync(new ExportRequest(ProjectIds: [0]));
        var mixed = await env.Exports.PreviewAsync(new ExportRequest(ProjectIds: [web.Id, 0]), env.Token);

        Assert.Equal(4, both.Entries);
        Assert.Equal(1, withoutProject.Entries);
        Assert.Equal("Senza progetto", Assert.Single(withoutProject.Projects).Title);
        Assert.Equal(4, mixed.Entries);
        Assert.Equal([web.Id, 0L], mixed.Clients.SelectMany(client => client.Projects).Select(project => project.ProjectId));
    }

    [Fact]
    public async Task Invoiced_filter_has_three_values()
    {
        var (client, web, _) = await SeedAsync();
        await ExportAsync(new ExportRequest(ProjectIds: [web.Id], ForInvoice: true, Confirm: true));

        async Task<int> CountAsync(string? invoiced) =>
            (await env.Exports.PreviewAsync(new ExportRequest(client.Id, Invoiced: invoiced), env.Token)).Entries;

        Assert.Equal(2, await CountAsync(null));
        Assert.Equal(2, await CountAsync("uninvoiced"));
        Assert.Equal(2, await CountAsync("invoiced"));
        Assert.Equal(4, await CountAsync("all"));
    }

    [Fact]
    public async Task Invoice_date_and_reference_select_exactly_a_past_invoice()
    {
        var (_, web, app) = await SeedAsync();
        var invoiceDate = new DateOnly(2026, 11, 30);
        await ExportAsync(new ExportRequest(ProjectIds: [web.Id], ForInvoice: true, InvoicedOn: invoiceDate, InvoiceReference: "A1", Confirm: true));
        await ExportAsync(new ExportRequest(ProjectIds: [app.Id], ForInvoice: true, InvoicedOn: invoiceDate, Confirm: true));

        async Task<ExportPreview> PreviewAsync(DateOnly date, string? reference) =>
            await env.Exports.PreviewAsync(new ExportRequest(Invoiced: "invoiced", InvoiceDate: date, InvoiceReferenceFilter: reference), env.Token);

        Assert.Equal(2, (await PreviewAsync(invoiceDate, "A1")).Entries);
        Assert.Equal(1, (await PreviewAsync(invoiceDate, "")).Entries);
        Assert.Equal(3, (await PreviewAsync(invoiceDate, null)).Entries);
        Assert.Equal(0, (await PreviewAsync(invoiceDate.AddDays(1), null)).Entries);

        // Ogni fattura dell'elenco si riscarica con le sue sole voci e lo stesso importo.
        foreach (var invoice in await env.Exports.ListInvoicesAsync(env.Token))
        {
            var again = await ExportAsync(new ExportRequest(
                ProjectIds: invoice.ProjectIds,
                Invoiced: "invoiced",
                InvoiceDate: TimeConverter.ParseDate(invoice.InvoicedOn),
                InvoiceReferenceFilter: invoice.Reference ?? ""));
            Assert.Equal((invoice.Entries, invoice.Seconds, invoice.Amount), (again.Entries, again.Seconds, again.Amount));
            Assert.False(again.Marked);
        }

        var error = await Assert.ThrowsAsync<DomainRuleException>(() => ExportAsync(new ExportRequest(InvoiceDate: invoiceDate)));
        Assert.Contains("voci fatturate", error.Message);
    }

    [Fact]
    public async Task Invoices_issued_are_grouped_by_date_reference_and_client()
    {
        var (_, web, app) = await SeedAsync();
        var other = await env.Catalog.AddClientAsync(new ClientDraft("BETA", FullName: "Beta Impianti S.p.A."), env.Token);
        var site = await env.Catalog.AddProjectAsync(new ProjectDraft("SITO", other.Id, HourlyRateCents: 6000, ContactPerson: "Carlo"), env.Token);
        await env.AddHourAsync(site.Id, startHour: 14);
        var november30 = new DateOnly(2026, 11, 30);
        await ExportAsync(new ExportRequest(ProjectIds: [web.Id], ForInvoice: true, InvoicedOn: november30, InvoiceReference: "A1", Confirm: true));
        await ExportAsync(new ExportRequest(ProjectIds: [app.Id], ForInvoice: true, InvoicedOn: november30, Confirm: true));
        await ExportAsync(new ExportRequest(other.Id, ForInvoice: true, InvoicedOn: new DateOnly(2026, 12, 1), InvoiceReference: "B1", Confirm: true));

        var invoices = await env.Exports.ListInvoicesAsync(env.Token);

        Assert.Equal(["2026-12-01", "2026-11-30", "2026-11-30"], invoices.Select(invoice => invoice.InvoicedOn));
        Assert.Equal(["B1", null, "A1"], invoices.Select(invoice => invoice.Reference));
        Assert.Equal(["BETA", "ALFA", "ALFA"], invoices.Select(invoice => invoice.ClientName));
        Assert.Equal(["Beta Impianti S.p.A.", "", ""], invoices.Select(invoice => invoice.ClientFullName));
        Assert.Equal([60m, 100m, 125m], invoices.Select(invoice => invoice.Amount));
        Assert.Equal([1m, 2m, 2.5m], invoices.Select(invoice => invoice.Hours));
        Assert.Equal(["SITO"], invoices[0].Projects);
        var shop = invoices[2];
        Assert.Equal(["Negozio Aurora"], shop.Projects);
        Assert.Equal([web.Id], shop.ProjectIds);
        Assert.Equal(2, shop.Entries);
        Assert.Equal(await EntryIdsAsync(web.Id, invoiced: true), shop.EntryIds);
    }

    [Fact]
    public async Task Reference_on_chosen_entries_skips_entries_not_invoiced()
    {
        var (_, web, _) = await SeedAsync();
        await ExportAsync(new ExportRequest(ProjectIds: [web.Id], ForInvoice: true, Confirm: true));
        var all = await EntryIdsAsync(web.Id, invoiced: null);

        var first = await env.Exports.SetInvoiceReferenceOnEntriesAsync(all, " F-7 ", env.Token);
        var replaced = await env.Exports.SetInvoiceReferenceOnEntriesAsync(all, "F-8", env.Token);

        Assert.Equal(2, first.Updated);
        Assert.Equal(2, replaced.Updated);
        var entries = (await env.Entries.ListAsync(new TimeEntryFilter(ProjectId: web.Id), 10, 0, env.Token)).Entries;
        Assert.All(entries.Where(entry => entry.InvoicedOn is not null), entry => Assert.Equal("F-8", entry.InvoiceReference));
        Assert.Null(Assert.Single(entries, entry => entry.InvoicedOn is null).InvoiceReference);
        await Assert.ThrowsAsync<DomainRuleException>(() => env.Exports.SetInvoiceReferenceOnEntriesAsync(all, " ", env.Token));
    }

    [Fact]
    public async Task Invoice_of_several_projects_marks_exactly_the_exported_entries()
    {
        var (_, web, app) = await SeedAsync();
        var request = new ExportRequest(ProjectIds: [web.Id, app.Id], ForInvoice: true, InvoicedOn: new DateOnly(2026, 11, 30), InvoiceReference: "C3");

        var preview = await env.Exports.PreviewAsync(request, env.Token);
        var done = await ExportAsync(request with { Confirm = true });

        Assert.Equal(3, preview.Entries);
        Assert.True(done.Marked);
        Assert.Equal(3, done.Entries);
        Assert.Equal(3, await InvoicedCountAsync());
        var marked = await env.Exports.PreviewAsync(new ExportRequest(Invoiced: "invoiced", InvoiceReferenceFilter: "C3"), env.Token);
        Assert.Equal((done.Entries, done.Amount), (marked.Entries, marked.Amount));
    }

    // Id delle voci del progetto: fatturate (true), non fatturate (false) o tutte (null).
    private async Task<List<long>> EntryIdsAsync(long projectId, bool? invoiced)
    {
        await using var connection = await env.Database.OpenAsync(env.Token);
        var ids = await connection.QueryAsync<long>(
            "SELECT id FROM time_entries WHERE project_id = @ProjectId AND (@Invoiced IS NULL OR (fatturato_il IS NOT NULL) = @Invoiced) ORDER BY id",
            new { ProjectId = projectId, Invoiced = invoiced });
        return ids.ToList();
    }

    [Fact]
    public async Task Existing_version_1_database_is_upgraded_keeping_the_data()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oroclocco-v1-{Guid.NewGuid():N}.db");
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={path};Foreign Keys=True"))
            {
                await connection.OpenAsync(env.Token);
                await connection.ExecuteAsync(Schema.CreateVersion1 + "PRAGMA user_version = 1;");
                await connection.ExecuteAsync("INSERT INTO clients (name) VALUES ('CLIENTE')");
                await connection.ExecuteAsync("INSERT INTO projects (name, client_id, hourly_rate_cents, color) VALUES ('VECCHIO', 1, 4500, '#ff0000')");
            }

            await new Database(path).InitializeAsync(env.Token);

            await using var upgraded = new SqliteConnection($"Data Source={path}");
            await upgraded.OpenAsync(env.Token);
            Assert.Equal(Schema.Version, await upgraded.ExecuteScalarAsync<int>("PRAGMA user_version"));
            Assert.Equal("", await upgraded.ExecuteScalarAsync<string>("SELECT full_name FROM projects WHERE name = 'VECCHIO'"));
            Assert.Equal(("CLIENTE", ""), await upgraded.QuerySingleAsync<(string, string)>("SELECT name, full_name FROM clients"));
            Assert.Equal(1L, await upgraded.ExecuteScalarAsync<long>("SELECT client_id FROM projects WHERE name = 'VECCHIO'"));

            // Versione 4: l'unica tariffa dei progetti del cliente passa al cliente e il progetto la eredita; il progetto è a ore.
            Assert.Equal(4500L, await upgraded.ExecuteScalarAsync<long?>("SELECT hourly_rate_cents FROM clients"));
            Assert.Null(await upgraded.ExecuteScalarAsync<long?>("SELECT hourly_rate_cents FROM projects WHERE name = 'VECCHIO'"));
            Assert.Equal(
                ("HOURLY", null, null, "DAYS", ""),
                await upgraded.QuerySingleAsync<(string, long?, double?, string, string)>(
                    "SELECT billing_type, fixed_amount_cents, fixed_quantity, fixed_unit, fixed_description FROM projects"));

            // Il segno di cliente personale nasce spento: lo mette l'utente.
            Assert.Equal(0L, await upgraded.ExecuteScalarAsync<long>("SELECT personal FROM clients"));

            // Versione 5: il cliente nasce senza colore scelto e il colore del progetto si azzera, per partire dalla sfumatura.
            Assert.Equal("", await upgraded.ExecuteScalarAsync<string>("SELECT color FROM clients"));
            Assert.Equal("", await upgraded.ExecuteScalarAsync<string>("SELECT color FROM projects WHERE name = 'VECCHIO'"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Phase_and_status_line_never_reach_the_export()
    {
        var (client, web, _) = await SeedAsync();
        var request = new ExportRequest(client.Id, Billable: "all", From: November1, To: November30);
        async Task<string> SnapshotAsync()
        {
            var result = await ExportAsync(request);
            using var workbook = new XLWorkbook(result.FilePath!);
            var cells = workbook.Worksheet(1).CellsUsed().Select(cell => $"{cell.Address}={cell.GetString()}").ToList();
            return JsonSerializer.Serialize(new object[] { cells, await env.Exports.PreviewAsync(request, env.Token) });
        }

        var before = await SnapshotAsync();
        await env.Catalog.UpdateProjectAsync(web.Id, new ProjectPatch(Phase: "DEVELOPMENT"), env.Token);
        await env.Overview.RecordStatusAsync("STATO-SEGRETO", "PASSO-SEGRETO", null, web.Id, env.Token);

        var after = await SnapshotAsync();
        Assert.Equal(before, after);
        Assert.DoesNotContain("SEGRETO", after, StringComparison.Ordinal);
        Assert.DoesNotContain("DEVELOPMENT", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task File_texts_and_names_follow_the_english_language()
    {
        var (client, _, _) = await SeedAsync();
        await env.AddHourAsync(null, startHour: 16);
        var request = new ExportRequest(client.Id, From: November1, To: November30, IncludeDates: true, IncludeTags: true);
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            var result = await ExportAsync(request);
            Assert.StartsWith("Oroclocco_hours_ALFA_2026-11-03_2026-11-06_", result.FileName);
            Assert.Contains("Projects without a contact person: ALFA_APP.", result.Warnings);

            using (var workbook = new XLWorkbook(result.FilePath!))
            {
                var sheet = workbook.Worksheet(1);
                Assert.Equal("Hours summary", sheet.Name);
                Assert.Equal(["Project", "Date", "Description", "Tags", "Contact person", "Hours", "Hours (decimal)", "Amount (€)"],
                    Enumerable.Range(1, 8).Select(column => sheet.Cell(3, column).GetString()));
                Assert.Equal(new DateTime(2026, 11, 6), sheet.Cell(5, 2).GetDateTime());
                Assert.Equal("dd/mm/yyyy", sheet.Cell(5, 2).Style.DateFormat.Format);
                Assert.Equal("Total (03/11/2026 - 06/11/2026)", sheet.Cell(10, 1).GetString());
            }

            var withoutProject = Assert.Single(Assert.Single((await env.Exports.PreviewAsync(new ExportRequest(ProjectIds: [0]), env.Token)).Clients).Projects);
            Assert.Equal(("No project", "No project"), (withoutProject.Name, withoutProject.Title));

            var invoice = await ExportAsync(request with { ForInvoice = true, Confirm = true });
            Assert.StartsWith("Oroclocco_invoice_ALFA_", invoice.FileName);
            Assert.True(invoice.Marked);
            Assert.Equal(3, await InvoicedCountAsync());
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task Italian_filter_values_are_still_accepted_and_answered_with_the_english_names()
    {
        var (client, web, _) = await SeedAsync();
        await ExportAsync(new ExportRequest(ProjectIds: [web.Id], ForInvoice: true, Confirm: true));
        (string English, string Italian)[] billableValues = [("billable", "fatturabili"), ("non_billable", "non_fatturabili"), ("all", "tutte")];
        (string English, string Italian)[] invoicedValues = [("uninvoiced", "da_fatturare"), ("invoiced", "fatturate"), ("all", "tutte")];

        async Task<(int Entries, string Filter)> RunAsync(string billable, string invoiced)
        {
            var result = await ExportAsync(new ExportRequest(client.Id, Billable: billable, Invoiced: invoiced));
            return (result.Entries, result.BillableFilter);
        }

        foreach (var billable in billableValues)
        {
            foreach (var invoiced in invoicedValues)
            {
                var english = await RunAsync(billable.English, invoiced.English);
                Assert.Equal(billable.English, english.Filter);
                Assert.Equal(english, await RunAsync(billable.Italian, invoiced.Italian));
            }
        }

        // Un valore sconosciuto elenca i soli nomi inglesi.
        var wrongBillable = await Assert.ThrowsAsync<DomainRuleException>(() => env.Exports.PreviewAsync(new ExportRequest(Billable: "pagate"), env.Token));
        Assert.Contains("billable, non_billable, all", wrongBillable.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("fatturabili", wrongBillable.Message, StringComparison.Ordinal);
        var wrongInvoiced = await Assert.ThrowsAsync<DomainRuleException>(() => env.Exports.PreviewAsync(new ExportRequest(Invoiced: "pagate"), env.Token));
        Assert.Contains("uninvoiced, invoiced, all", wrongInvoiced.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("da_fatturare", wrongInvoiced.Message, StringComparison.Ordinal);
    }

    /// <summary>Tutte le chiavi dei testi di esportazione, per provarle guaste una alla volta.</summary>
    public static TheoryData<string> ExportTextKeys()
    {
        var keys = new TheoryData<string>();
        foreach (var key in TestEnvironment.Localizer<ExportTexts>().GetAllStrings(true).Select(text => text.Name).Distinct().Order(StringComparer.Ordinal))
        {
            keys.Add(key);
        }

        return keys;
    }

    // Ogni testo di esportazione, reso guasto (come una traduzione con un segnaposto sbagliato), o non serve a questa fattura
    // o la ferma prima che una voce sia segnata e che il file sia scritto: mai voci fatturate con una risposta d'errore.
    [Theory]
    [MemberData(nameof(ExportTextKeys))]
    public async Task A_broken_text_never_leaves_entries_invoiced(string brokenKey)
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ALFA"), env.Token);
        var web = await env.Catalog.AddProjectAsync(
            new ProjectDraft("ALFA_WEB", client.Id, HourlyRateCents: 5000, ContactPerson: "Anna", FullName: "Negozio Aurora"), env.Token);
        var bare = await env.Catalog.AddProjectAsync(new ProjectDraft("ALFA_APP", client.Id), env.Token);
        var fixedFee = await env.Catalog.AddProjectAsync(
            new ProjectDraft("ALFA_SITO", client.Id, ContactPerson: "Carlo", FullName: "Sito vetrina", BillingType: BillingTypes.Fixed, FixedAmountCents: 200000, FixedQuantity: 5),
            env.Token);
        var tag = await env.Catalog.AddTagAsync("CALL", env.Token);
        await env.Entries.AddAsync(new TimeEntryDraft("analisi", web.Id, TagIds: [tag.Id]), "2026-11-03T09:00", "2026-11-03T10:00", env.Token);
        await env.AddHourAsync(bare.Id, startHour: 11);
        await env.AddHourAsync(fixedFee.Id, startHour: 14);
        await env.AddHourAsync(null, startHour: 16, billable: true);
        var request = new ExportRequest(
            ProjectIds: [web.Id, bare.Id, fixedFee.Id, 0], ForInvoice: true, InvoicedOn: November30, Confirm: true, IncludeTags: true, IncludeDates: true);
        var exports = new ExportService(env.Database, env.Time, env.Clock, env.ExportDirectory, new BrokenLocalizer(brokenKey));

        var error = await Record.ExceptionAsync(() => exports.ExportAsync(request, env.Token));

        if (error is null)
        {
            Assert.Equal(4, await InvoicedCountAsync());
        }
        else
        {
            Assert.IsType<FormatException>(error);
            Assert.Equal(0, await InvoicedCountAsync());
            Assert.False(Directory.Exists(env.ExportDirectory) && Directory.EnumerateFiles(env.ExportDirectory).Any());
        }

        // I testi che questa fattura usa di sicuro devono fermarla: altrimenti la prova non proverebbe nulla.
        string[] used =
        [
            "Sheet_Name", "Header_Project", "Header_Date", "Header_Description", "Header_Tags", "Header_ContactPerson", "Header_Duration",
            "Header_Hours", "Header_Amount", "Total", "Format_Date", "Format_ExcelDate", "NoProject", "FileName_Invoice", "FileName_Projects",
            "FixedFee_WithQuantity", "FixedFee_Money", "FixedFee_Days", "Warning_MissingFullName", "Warning_MissingContactPerson",
            "Warning_MissingRate", "Warning_EntriesWithoutProject",
        ];
        if (used.Contains(brokenKey))
        {
            Assert.NotNull(error);
        }
    }

    // Localizzatore dei testi di esportazione con una chiave guasta: chiederla solleva l'errore di una traduzione con un
    // segnaposto sbagliato; le altre chiavi danno i testi veri.
    private sealed class BrokenLocalizer(string brokenKey) : IStringLocalizer<ExportTexts>
    {
        private readonly IStringLocalizer<ExportTexts> real = TestEnvironment.Localizer<ExportTexts>();

        public LocalizedString this[string name] => name == brokenKey ? throw Broken() : real[name];

        public LocalizedString this[string name, params object[] arguments] => name == brokenKey ? throw Broken() : real[name, arguments];

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => real.GetAllStrings(includeParentCultures);

        private FormatException Broken() => new($"Traduzione guasta di prova: {brokenKey}.");
    }
}
