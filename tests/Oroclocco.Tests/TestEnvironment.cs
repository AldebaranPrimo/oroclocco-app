// Ambiente delle prove: un database SQLite vero in un file temporaneo, un orologio fermo e il fuso Europe/Rome. Le prove
// girano in italiano su qualunque macchina: la cultura dei testi è fissata a it-IT e quella dei formati è invariante, come
// nelle richieste del servizio.

using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

/// <summary>Orologio impostabile, per rendere ripetibili timer e date predefinite.</summary>
public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Servizi collegati a un database temporaneo, cancellato al termine della prova.</summary>
public sealed class TestEnvironment : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"oroclocco-test-{Guid.NewGuid():N}");

    public CancellationToken Token => TestContext.Current.CancellationToken;
    public FixedClock Clock { get; } = new(new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero));
    public TimeConverter Time { get; } = new(TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome"));
    public Database Database { get; private set; } = null!;
    public TimeEntryService Entries { get; private set; } = null!;
    public CatalogService Catalog { get; private set; } = null!;
    public ReportService Reports { get; private set; } = null!;
    public BillingService Billing { get; private set; } = null!;
    public ExportService Exports { get; private set; } = null!;
    public MachineHoursService MachineHours { get; private set; } = null!;
    public ProjectOverviewService Overview { get; private set; } = null!;
    public ProjectDiaryService Diary { get; private set; } = null!;
    public HolidayCalendar Holidays { get; private set; } = null!;
    public SettingsService Settings { get; private set; } = null!;

    /// <summary>Cartella in cui il servizio di esportazione scrive i file.</summary>
    public string ExportDirectory => Path.Combine(directory, "esportazioni");

    /// <summary>
    /// Fissa le culture per tutte le prove, prima che ne parta una: testi in italiano (it-IT), formati invarianti. Senza, i
    /// testi seguirebbero la lingua della macchina e le prove che li leggono fallirebbero su un PC o un contenitore inglese.
    /// </summary>
    [ModuleInitializer]
    internal static void FixCultures()
    {
        var italian = CultureInfo.GetCultureInfo("it-IT");
        CultureInfo.DefaultThreadCurrentUICulture = italian;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = italian;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    /// <summary>
    /// Localizzatore dei testi della classe segnaposto T, per i servizi creati con «new»: legge gli stessi file del
    /// servizio e segue la cultura dei testi del momento (it-IT, salvo che la prova la cambi).
    /// </summary>
    public static IStringLocalizer<T> Localizer<T>() => Localizers.Create<T>();

    public async ValueTask InitializeAsync()
    {
        Database = new Database(Database.ResolvePath(Path.Combine(directory, "prova.db")));
        await Database.InitializeAsync(CancellationToken.None);
        Entries = new TimeEntryService(Database, Time, Clock, Localizer<DomainTexts>());
        Catalog = new CatalogService(Database, Localizer<DomainTexts>());
        Reports = new ReportService(Entries, Time, Localizer<ExportTexts>());
        Billing = new BillingService(Database, Time, Localizer<ExportTexts>());
        Exports = new ExportService(Database, Time, Clock, ExportDirectory, Localizer<ExportTexts>());
        MachineHours = new MachineHoursService(Database, Entries, Time, Clock, Localizer<DomainTexts>());
        Overview = new ProjectOverviewService(Database, Catalog, MachineHours, Entries, Time, Clock, Localizer<DomainTexts>());
        Diary = new ProjectDiaryService(Entries, Catalog, Localizer<DomainTexts>());
        Holidays = HolidayCalendar.LoadEmbedded(Localizer<Texts>());
        Settings = new SettingsService(Database, Holidays, TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome"), Localizer<Texts>());
    }

    public ValueTask DisposeAsync()
    {
        // Le connessioni in pool tengono aperto il file: senza liberarle la cartella non si cancella su Windows.
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
        return ValueTask.CompletedTask;
    }

    /// <summary>Crea un progetto fatturabile di prova.</summary>
    public Task<Project> AddProjectAsync(string name = "ALFA_WEB") =>
        Catalog.AddProjectAsync(new ProjectDraft(name), Token);

    /// <summary>Crea una voce conclusa di un'ora, il 3 novembre 2026, nel progetto indicato.</summary>
    public Task<TimeEntryView> AddHourAsync(long? projectId, int startHour = 9, bool? billable = null) =>
        Entries.AddAsync(
            new TimeEntryDraft("lavoro", projectId, Billable: billable),
            $"2026-11-03T{startHour:00}:00",
            $"2026-11-03T{startHour + 1:00}:00",
            Token);

    /// <summary>Segna come fatturate le voci del progetto nel mese di novembre 2026.</summary>
    public Task<InvoiceMarking> InvoiceNovemberAsync(long projectId, bool confirm = true, string? reference = null) =>
        Billing.MarkInvoicedAsync(projectId, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 11, 9), reference, confirm, Token);
}
