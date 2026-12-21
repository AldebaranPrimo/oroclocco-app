// Localizzatori costruiti fuori dalla configurazione dei servizi (dependency injection): all'avvio, prima che l'applicazione
// esista, nella riga di comando e nelle prove, dove i servizi si creano con «new». Leggono gli stessi file di
// AddLocalization in Program.cs, perché usano la stessa cartella Resources; il testo segue la cultura dell'interfaccia
// del momento in cui si legge, non quella del momento in cui il localizzatore nasce.

using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Oroclocco.Localization;

/// <summary>Fabbrica condivisa dei localizzatori per chi non li riceve dalla configurazione dei servizi.</summary>
public static class Localizers
{
    /// <summary>Cartella dei file .resx, relativa al progetto; la stessa passata ad AddLocalization.</summary>
    public const string ResourcesPath = "Resources";

    private static readonly ResourceManagerStringLocalizerFactory Factory = new(
        Options.Create(new LocalizationOptions { ResourcesPath = ResourcesPath }),
        NullLoggerFactory.Instance);

    /// <summary>Localizzatore dei testi della classe segnaposto T (per esempio <see cref="Texts"/>).</summary>
    public static IStringLocalizer<T> Create<T>() => new StringLocalizer<T>(Factory);
}
