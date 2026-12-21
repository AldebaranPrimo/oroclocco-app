// Impostazioni dell'installazione: la lingua dei testi e il Paese di cui il calendario mostra le festività, salvati nella riga
// unica di work_schedule (schema 12). Si leggono e si cambiano dalla pagina «Impostazioni», dall'API (/api/settings) e
// dall'MCP con le stesse regole, che stanno qui. La lingua serve a ogni richiesta, quindi resta in memoria: si aggiorna a ogni
// modifica fatta da qui e si dimentica a ogni cambiamento del database visto dalla sorveglianza (anche da un altro processo).

using Dapper;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Lingua («it») e Paese («IT», null per nessuno) come stanno nel database.</summary>
public sealed record StoredSettings(string Language, string? Country);

/// <summary>Una voce di un elenco di scelta: codice e nome da mostrare.</summary>
public sealed record NamedCode(string Code, string Name);

/// <summary>
/// Impostazioni come le ricevono la pagina e l'MCP: lingua, Paese (null per nessuno), fuso orario IANA del servizio e gli
/// elenchi delle lingue (nome nella lingua stessa) e dei Paesi disponibili (nome nella lingua scelta).
/// </summary>
public sealed record SettingsView(
    string Language, string? Country, string TimeZone, IReadOnlyList<NamedCode> Languages, IReadOnlyList<NamedCode> Countries);

/// <summary>Modifica delle impostazioni: un campo null resta com'è; Country «none» toglie il Paese.</summary>
public sealed record SettingsPatch(string? Language = null, string? Country = null);

/// <summary>Legge e modifica lingua e Paese, tenendo in memoria l'ultimo valore letto.</summary>
public sealed class SettingsService
{
    /// <summary>Valore di Country che toglie il Paese: nessuna festività.</summary>
    public const string NoCountry = "none";

    private readonly Database database;
    private readonly HolidayCalendar holidays;
    private readonly IStringLocalizer<Texts> texts;
    private StoredSettings? cached;
    private long generation;

    /// <param name="zone">Fuso orario del servizio, mostrato alle pagine perché lo usino al posto di uno fisso.</param>
    public SettingsService(Database database, HolidayCalendar holidays, TimeZoneInfo zone, IStringLocalizer<Texts> texts)
    {
        this.database = database;
        this.holidays = holidays;
        this.texts = texts;

        // Il browser conosce solo i nomi IANA («Europe/Rome»): un nome Windows si converte, se si può.
        TimeZone = zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
    }

    /// <summary>Fuso orario del servizio, con il nome IANA.</summary>
    public string TimeZone { get; }

    /// <summary>
    /// Legge lingua e Paese direttamente dal database, senza la memoria del servizio: serve all'avvio e alla riga di comando,
    /// prima che il servizio esista.
    /// </summary>
    public static async Task<StoredSettings> ReadStoredAsync(Database database, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        return await connection.QuerySingleAsync<StoredSettings>(new CommandDefinition(
            "SELECT language, country FROM work_schedule WHERE id = 1", cancellationToken: cancellationToken));
    }

    /// <summary>Lingua e Paese salvati, dalla memoria se c'è.</summary>
    public async Task<StoredSettings> GetStoredAsync(CancellationToken cancellationToken)
    {
        var current = Volatile.Read(ref cached);
        if (current is not null)
        {
            return current;
        }

        // Se nel frattempo qualcuno ha dimenticato o cambiato il valore, quello appena letto potrebbe essere vecchio:
        // si restituisce ma non si tiene.
        var seen = Interlocked.Read(ref generation);
        var read = await ReadStoredAsync(database, cancellationToken);
        if (Interlocked.Read(ref generation) == seen)
        {
            Interlocked.CompareExchange(ref cached, read, null);
        }

        return read;
    }

    /// <summary>Le impostazioni con gli elenchi delle scelte disponibili.</summary>
    public async Task<SettingsView> GetAsync(CancellationToken cancellationToken) => View(await GetStoredAsync(cancellationToken));

    /// <summary>
    /// Cambia lingua e Paese in un'unica scrittura e restituisce le impostazioni nuove, con i nomi dei Paesi nella lingua
    /// nuova. Rifiuta una lingua o un Paese che non ci sono, senza cambiare nulla.
    /// </summary>
    public async Task<SettingsView> UpdateAsync(SettingsPatch patch, CancellationToken cancellationToken)
    {
        string? language = null;
        if (patch.Language is not null)
        {
            language = Languages.Find(patch.Language)?.Code
                ?? throw new DomainRuleException(texts["Settings_UnknownLanguage", patch.Language, string.Join(", ", Languages.All.Select(item => item.Code))]);
        }

        string? country = null;
        var changeCountry = patch.Country is not null;
        if (changeCountry && !string.Equals(patch.Country!.Trim(), NoCountry, StringComparison.OrdinalIgnoreCase))
        {
            country = patch.Country.Trim().ToUpperInvariant();
            if (!holidays.CountryCodes.Contains(country))
            {
                throw new DomainRuleException(texts["Settings_UnknownCountry", patch.Country, string.Join(", ", holidays.CountryCodes)]);
            }
        }

        // Una sola istruzione: i campi non indicati restano quelli del database in quel momento.
        await using var connection = await database.OpenAsync(cancellationToken);
        var saved = await connection.QuerySingleAsync<StoredSettings>(new CommandDefinition(
            """
            UPDATE work_schedule
            SET language = COALESCE(@Language, language),
                country = CASE WHEN @ChangeCountry THEN @Country ELSE country END
            WHERE id = 1
            RETURNING language, country
            """,
            new { Language = language, ChangeCountry = changeCountry, Country = country },
            cancellationToken: cancellationToken));

        Interlocked.Increment(ref generation);
        Volatile.Write(ref cached, saved);
        return View(saved);
    }

    /// <summary>Dimentica il valore in memoria: la prossima lettura torna al database. La chiama la sorveglianza dei cambiamenti.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref generation);
        Volatile.Write(ref cached, null);
    }

    private SettingsView View(StoredSettings stored) =>
        new(
            stored.Language,
            stored.Country,
            TimeZone,
            Languages.All.Select(language => new NamedCode(language.Code, language.NativeName)).ToList(),
            holidays.CountryCodes.Select(code => new NamedCode(code, holidays.CountryName(code, stored.Language))).ToList());
}

/// <summary>
/// Dimentica le impostazioni in memoria a ogni cambiamento del database segnalato dalla sorveglianza: così vale anche una
/// modifica fatta da un altro processo sullo stesso file.
/// </summary>
public sealed class SettingsCacheRefresh(ChangeNotifier notifier, SettingsService settings) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var signal in notifier.Subscribe(TimeSpan.FromHours(1), stoppingToken))
        {
            if (signal != LiveSignal.Idle)
            {
                settings.Invalidate();
            }
        }
    }
}
