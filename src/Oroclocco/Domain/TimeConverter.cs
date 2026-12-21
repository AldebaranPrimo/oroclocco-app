// Conversioni di data e ora: gli istanti si salvano in UTC come testo a formato fisso (confrontabile come stringa),
// si leggono e si mostrano nel fuso dell'utente. Un orario senza fuso si interpreta nel fuso dell'utente. Formati e letture
// sono sempre in cultura invariante e calendario gregoriano; solo i messaggi d'errore seguono la lingua scelta.

using System.Globalization;
using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Traduce fra gli orari scambiati con l'utente e quelli salvati nel database.</summary>
public sealed class TimeConverter(TimeZoneInfo zone)
{
    private const string StorageFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    private const string DateFormat = "yyyy-MM-dd";

    // Localizzatore costruito qui e non ricevuto dal costruttore perché ParseDate è statica e la chiamano API e MCP senza
    // un'istanza; il testo segue comunque la lingua della richiesta, letta al momento del messaggio.
    private static readonly IStringLocalizer<DomainTexts> Texts = Localizers.Create<DomainTexts>();

    private static readonly string[] InputFormats =
    [
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
    ];

    /// <summary>
    /// Legge un orario ISO 8601. Senza fuso vale il fuso dell'utente; l'ora inesistente o doppia del cambio d'ora
    /// viene rifiutata, perché solo chi scrive sa quale istante intende.
    /// </summary>
    public DateTimeOffset ParseInstant(string text)
    {
        if (!DateTime.TryParseExact(text, InputFormats, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            throw new DomainRuleException(Texts["Time_InvalidInstant", text]);
        }

        if (parsed.Kind != DateTimeKind.Unspecified)
        {
            return DateTimeOffset.ParseExact(text, InputFormats, CultureInfo.InvariantCulture, DateTimeStyles.None);
        }

        if (zone.IsInvalidTime(parsed))
        {
            throw new DomainRuleException(Texts["Time_Skipped", text]);
        }

        if (zone.IsAmbiguousTime(parsed))
        {
            throw new DomainRuleException(Texts["Time_Ambiguous", text]);
        }

        return new DateTimeOffset(parsed, zone.GetUtcOffset(parsed));
    }

    /// <summary>Legge una data nel formato AAAA-MM-GG.</summary>
    public static DateOnly ParseDate(string text)
    {
        if (!DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new DomainRuleException(Texts["Date_Invalid", text]);
        }

        return date;
    }

    /// <summary>
    /// Ultimo giorno del mese di una data AAAA-MM-GG. È la data di fatturazione predefinita: le ore di un mese si chiudono
    /// alla fine di quel mese, anche se il file si prepara nei primi giorni del successivo.
    /// </summary>
    public static string EndOfMonth(string date)
    {
        var day = ParseDate(date);
        return new DateOnly(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month)).ToString(DateFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>Forma salvata nel database, in UTC e al secondo.</summary>
    public static string ToStorage(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString(StorageFormat, CultureInfo.InvariantCulture);

    /// <summary>Istante corrispondente a un valore salvato.</summary>
    public static DateTimeOffset FromStorage(string stored) =>
        DateTimeOffset.ParseExact(stored, StorageFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    /// <summary>Orario da mostrare, nel fuso dell'utente e con lo scostamento esplicito.</summary>
    public string ToDisplay(string stored) =>
        TimeZoneInfo.ConvertTime(FromStorage(stored), zone).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>Giorno, nel fuso dell'utente, a cui appartiene un valore salvato.</summary>
    public string LocalDate(string stored) => LocalDate(FromStorage(stored));

    /// <summary>Giorno, nel fuso dell'utente, a cui appartiene un istante.</summary>
    public string LocalDate(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, zone).ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>Valore salvato che corrisponde alla mezzanotte locale del giorno indicato.</summary>
    public string StartOfDay(DateOnly date)
    {
        var midnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return ToStorage(new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, zone), TimeSpan.Zero));
    }
}
