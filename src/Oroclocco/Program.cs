// Punto di avvio di Oroclocco: legge la configurazione dalle variabili d'ambiente, prepara il file SQLite, controlla i file
// delle festività e poi pubblica il server MCP su /mcp, l'API del calendario su /api (con gli avvisi dal vivo su /api/events,
// le ore macchina su /api/machine-hours, la panoramica dei progetti su /api/project-overview, il diario dei progetti su
// /api/diary e le impostazioni su /api/settings), senza password perché il servizio resta nella rete di casa, il manifest
// dell'app e le pagine. Ogni richiesta usa la lingua salvata nelle impostazioni, solo per i testi. Con l'argomento
// «import-clockify» copia invece i dati da Clockify e termina.
// Variabili, in inglese: OROCLOCCO_DB, OROCLOCCO_TIMEZONE, OROCLOCCO_ORIGINS, OROCLOCCO_EXPORTS, OROCLOCCO_BACKUPS (copie
// giornaliere del database, di norma la cartella «copie» accanto al file dati), OROCLOCCO_CLOCKIFY_KEY (obbligatoria per
// l'importazione), OROCLOCCO_VERSION (numero della versione installata, lo stesso dell'immagine; di norma «sviluppo»).
// I nomi italiani di prima (OROCLOCCO_FUSO, _ORIGINI, _ESPORTAZIONI, _COPIE, _VERSIONE) e il comando «importa-clockify»
// restano accettati, senza comparire nella documentazione, perché le installazioni esistenti continuino a funzionare.

using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Localization;
using ModelContextProtocol.AspNetCore;
using Oroclocco.Api;
using Oroclocco.Data;
using Oroclocco.Domain;
using Oroclocco.Import;
using Oroclocco.Localization;
using Oroclocco.Mcp;
using Oroclocco.Security;

// La radice è la cartella del programma: appsettings.json si trova da qualunque cartella si lanci il servizio.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
var configuration = builder.Configuration;

// Un nome italiano vince sul nome inglese: può esserci solo perché qualcuno lo ha scritto apposta in una configurazione di
// prima, mentre quello inglese può essere il valore predefinito dell'immagine (Dockerfile).
string? Setting(string name, string italianAlias) => configuration[italianAlias] ?? configuration[name];

var databasePath = Database.ResolvePath(configuration["OROCLOCCO_DB"] ?? "dati/oroclocco.db");
var database = new Database(databasePath);
await database.InitializeAsync(CancellationToken.None);

// Da qui ciò che il programma scrive da sé (errori dei file delle festività, riga di comando) segue la lingua salvata; i
// formati restano invarianti come nelle richieste.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = Languages.CultureOf((await SettingsService.ReadStoredAsync(database, CancellationToken.None)).Language);
var texts = Localizers.Create<Texts>();

HolidayCalendar holidayCalendar;
try
{
    holidayCalendar = HolidayCalendar.LoadEmbedded(texts);
}
catch (HolidayFileException error)
{
    Console.Error.WriteLine(error.Message);
    Environment.ExitCode = 1;
    return;
}

if (args.FirstOrDefault() is "import-clockify" or "importa-clockify")
{
    var apiKey = configuration["OROCLOCCO_CLOCKIFY_KEY"];
    if (string.IsNullOrWhiteSpace(apiKey))
    {
        Console.Error.WriteLine(texts["Cli_MissingClockifyKey"]);
        Environment.ExitCode = 1;
        return;
    }

    using var http = new HttpClient();
    var report = await new ClockifyImporter(database, new ClockifyClient(http, apiKey, Localizers.Create<DomainTexts>()), TimeProvider.System).ImportAsync(CancellationToken.None);
    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    return;
}

var access = new AccessControl(
    (Setting("OROCLOCCO_ORIGINS", "OROCLOCCO_ORIGINI") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
var zone = TimeZoneInfo.FindSystemTimeZoneById(Setting("OROCLOCCO_TIMEZONE", "OROCLOCCO_FUSO") ?? "Europe/Rome");

builder.Services.AddLocalization(options => options.ResourcesPath = Localizers.ResourcesPath);
builder.Services.AddSingleton(database);
builder.Services.AddSingleton(new TimeConverter(zone));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(holidayCalendar);
builder.Services.AddSingleton(new SettingsService(database, holidayCalendar, zone, texts));
builder.Services.AddSingleton<HolidayService>();
builder.Services.AddSingleton<TimeEntryService>();
builder.Services.AddSingleton<CatalogService>();
builder.Services.AddSingleton<ReportService>();
builder.Services.AddSingleton<BillingService>();
builder.Services.AddSingleton<MachineHoursService>();
builder.Services.AddSingleton<WorkScheduleService>();
builder.Services.AddSingleton<ProjectOverviewService>();
builder.Services.AddSingleton<ProjectDiaryService>();
builder.Services.AddSingleton(provider => new ExportService(
    database,
    provider.GetRequiredService<TimeConverter>(),
    provider.GetRequiredService<TimeProvider>(),
    Path.GetFullPath(Setting("OROCLOCCO_EXPORTS", "OROCLOCCO_ESPORTAZIONI") ?? "esportazioni"),
    provider.GetRequiredService<IStringLocalizer<ExportTexts>>()));

builder.Services.AddSingleton(provider => new DatabaseBackup(
    database,
    provider.GetRequiredService<TimeConverter>(),
    provider.GetRequiredService<TimeProvider>(),
    Path.GetFullPath(Setting("OROCLOCCO_BACKUPS", "OROCLOCCO_COPIE") ?? Path.Combine(Path.GetDirectoryName(databasePath)!, "copie"))));
builder.Services.AddHostedService<DatabaseBackupJob>();

// Interfaccia dal vivo: la sorveglianza del database avvisa le pagine aperte su /api/events e fa rileggere le impostazioni.
builder.Services.AddSingleton<ChangeNotifier>();
builder.Services.AddHostedService<DatabaseChangeWatcher>();
builder.Services.AddHostedService<SettingsCacheRefresh>();

builder.Services.AddMcpServer()
    .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<TimeEntryTools>()
    .WithTools<CatalogTools>()
    .WithTools<ReportTools>()
    .WithTools<BillingTools>()
    .WithTools<ExportTools>()
    .WithTools<MachineHoursTools>()
    .WithTools<WorkScheduleTools>()
    .WithTools<ProjectOverviewTools>()
    .WithTools<ProjectDiaryTools>();

var app = builder.Build();

// Prima di tutto la lingua: i messaggi d'errore e le risposte di API e MCP nascono già nella lingua salvata.
app.UseRequestLocalization(StoredLanguageCultureProvider.CreateOptions());

// Nessuna password: il servizio resta nella rete di casa. L'origine e, con AllowedHosts, l'host restano controllati.
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/mcp") || context.Request.Path.StartsWithSegments("/api"),
    guarded => guarded.Use(async (context, next) =>
    {
        var ownOrigin = $"{context.Request.Scheme}://{context.Request.Host}";
        if (!access.IsOriginAllowed(context.Request.Headers.Origin, ownOrigin))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        try
        {
            await next();
        }
        catch (DomainRuleException error)
        {
            context.Response.StatusCode = ApiErrors.StatusCodeOf(error);
            await context.Response.WriteAsJsonAsync(new { message = error.Message });
        }
    }));

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapMcp("/mcp");
app.MapCalendarApi();
app.MapMachineHoursApi();
app.MapManifest();
app.MapLiveApi(Setting("OROCLOCCO_VERSION", "OROCLOCCO_VERSIONE") ?? "sviluppo");

await app.RunAsync();
