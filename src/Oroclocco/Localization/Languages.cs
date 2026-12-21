// Elenco delle lingue dell'interfaccia e del servizio: per ognuna il codice salvato nelle impostazioni, la cultura .NET
// usata per i testi (solo la cultura dell'interfaccia: date e numeri del servizio restano in cultura invariante) e il nome
// scritto nella lingua stessa, come lo mostra la pagina «Impostazioni». Una lingua nuova è una riga qui, più i suoi file
// .resx in Resources/ e quelli delle pagine in web/src/locales/.

using System.Globalization;

namespace Oroclocco.Localization;

/// <summary>Una lingua disponibile: codice salvato («it»), cultura dei testi («it-IT») e nome nella lingua stessa.</summary>
public sealed record SupportedLanguage(string Code, string CultureName, string NativeName)
{
    /// <summary>Cultura dei testi di questa lingua.</summary>
    public CultureInfo Culture => CultureInfo.GetCultureInfo(CultureName);
}

/// <summary>Lingue disponibili e lingua di riserva.</summary>
public static class Languages
{
    /// <summary>Lingua di riserva: quella dei file .resx neutri e di un database nuovo.</summary>
    public const string DefaultCode = "en";

    /// <summary>Tutte le lingue disponibili, nell'ordine in cui la pagina le elenca.</summary>
    public static IReadOnlyList<SupportedLanguage> All { get; } =
    [
        new("it", "it-IT", "Italiano"),
        new("en", "en-GB", "English"),
    ];

    /// <summary>La lingua con il codice indicato, senza distinguere maiuscole e minuscole; null se non è disponibile.</summary>
    public static SupportedLanguage? Find(string? code) =>
        All.FirstOrDefault(language => string.Equals(language.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Cultura dei testi per un codice salvato; un codice non più disponibile (per esempio scritto a mano nel database)
    /// ricade sulla lingua di riserva invece di fermare il servizio.
    /// </summary>
    public static CultureInfo CultureOf(string? code) => (Find(code) ?? Find(DefaultCode)!).Culture;
}
