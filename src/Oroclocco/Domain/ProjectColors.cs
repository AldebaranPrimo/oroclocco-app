// Colori di clienti e progetti, calcolati in un solo punto così pagine e MCP vedono gli stessi valori. Il cliente ha il
// colore scelto dall'utente oppure uno automatico; il progetto ha il colore proprio oppure una sfumatura del colore del
// cliente, che dipende solo dalla sua posizione fra i progetti del cliente in ordine di creazione. I conti si fanno nello
// spazio OKLCH (luminosità, croma, tinta): a numeri uguali corrisponde la stessa luminosità percepita, quindi le
// sfumature restano leggibili sul fondo scuro dell'interfaccia qualunque sia la tinta. Conversioni con le matrici OKLab
// di riferimento (https://bottosson.github.io/posts/oklab/) e la curva sRGB standard. Funzioni pure, senza accesso ai dati;
// solo il messaggio di un colore rifiutato segue la lingua scelta.

using System.Globalization;
using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Validazione dei colori scelti e calcolo dei colori che valgono per clienti e progetti.</summary>
public static class ProjectColors
{
    // Classe statica: il localizzatore si costruisce qui; il testo segue la lingua della richiesta al momento del messaggio.
    private static readonly IStringLocalizer<DomainTexts> Texts = Localizers.Create<DomainTexts>();

    /// <summary>Colore dei progetti senza cliente e senza colore proprio, e delle voci senza progetto.</summary>
    public const string NeutralGrey = "#7A849B";

    /// <summary>
    /// Progetti con la loro posizione fra quelli dello stesso cliente, in ordine di id e archiviati compresi, da usare al posto
    /// della tabella projects dove serve il colore. La numerazione sta in una sottoquery, così i filtri di chi la usa non
    /// spostano le posizioni.
    /// </summary>
    public const string ProjectsWithPosition =
        "(SELECT *, ROW_NUMBER() OVER (PARTITION BY client_id ORDER BY id) - 1 AS color_position FROM projects)";

    private const double ClientLightness = 0.72;
    private const double ClientChroma = 0.15;
    private const double GoldenAngle = 137.508;
    private const double MaxProjectChroma = 0.17;

    // Sette scarti di tinta e tre luminosità: 7 e 3 sono primi fra loro, quindi i primi 21 progetti hanno tutti una coppia diversa.
    private static readonly double[] HueOffsets = [0, 12, -12, 24, -24, 36, -36];
    private static readonly double[] Lightnesses = [0.74, 0.58, 0.86];
    private static readonly double[] ChromaFactors = [1.0, 1.1, 0.75];

    /// <summary>
    /// Controlla un colore scelto: null resta null (campo non toccato), la stringa vuota resta vuota (colore tolto), un
    /// esadecimale #RRGGBB torna in maiuscolo. Qualunque altro valore è rifiutato.
    /// </summary>
    public static string? Normalize(string? color)
    {
        if (color is null or "")
        {
            return color;
        }

        if (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit))
        {
            throw new DomainRuleException(Texts["Color_Invalid", color]);
        }

        return color.ToUpperInvariant();
    }

    /// <summary>Colore che vale per un cliente: quello scelto, altrimenti quello automatico.</summary>
    public static string Client(long clientId, string? ownColor) =>
        string.IsNullOrEmpty(ownColor) ? AutomaticClient(clientId) : ownColor;

    /// <summary>
    /// Colore automatico di un cliente: luminosità e croma fisse, tinta che avanza dell'angolo aureo a ogni id, così due
    /// clienti creati uno dopo l'altro hanno tinte lontane.
    /// </summary>
    public static string AutomaticClient(long clientId) =>
        FromOklch(ClientLightness, ClientChroma, clientId * GoldenAngle % 360);

    /// <summary>Colore che vale per il cliente di un progetto; senza cliente il grigio neutro.</summary>
    public static string ClientOf(long? clientId, string? clientOwnColor) =>
        clientId is { } id ? Client(id, clientOwnColor) : NeutralGrey;

    /// <summary>
    /// Colore che vale per un progetto: quello proprio, altrimenti la sfumatura del colore che vale per il cliente alla
    /// posizione del progetto fra i suoi, contata da zero; senza cliente il grigio neutro.
    /// </summary>
    public static string Project(string? ownColor, long? clientId, string? clientOwnColor, long position)
    {
        if (!string.IsNullOrEmpty(ownColor))
        {
            return ownColor;
        }

        return clientId is { } id ? Shade(Client(id, clientOwnColor), position) : NeutralGrey;
    }

    /// <summary>
    /// Sfumatura alla posizione indicata: tinta del cliente spostata di uno dei sette scarti, una delle tre luminosità e la
    /// croma del cliente, al più 0,17, moltiplicata per il fattore della luminosità.
    /// </summary>
    public static string Shade(string clientColor, long position)
    {
        var (_, chroma, hue) = ToOklch(clientColor);
        return FromOklch(
            Lightnesses[position % 3],
            Math.Min(chroma, MaxProjectChroma) * ChromaFactors[position % 3],
            hue + HueOffsets[position % 7]);
    }

    /// <summary>
    /// Converte un colore OKLCH (tinta in gradi) in esadecimale sRGB. Se il colore esce dallo spazio sRGB si riduce la croma
    /// finché ci rientra, invece di tagliare i canali: così la tinta non si sposta.
    /// </summary>
    public static string FromOklch(double lightness, double chroma, double hue)
    {
        var rgb = OklchToLinear(lightness, chroma, hue);
        if (!InGamut(rgb))
        {
            double low = 0, high = chroma;
            for (var step = 0; step < 32; step++)
            {
                var middle = (low + high) / 2;
                if (InGamut(OklchToLinear(lightness, middle, hue)))
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            rgb = OklchToLinear(lightness, low, hue);
        }

        return string.Create(CultureInfo.InvariantCulture, $"#{ToByte(rgb.R):X2}{ToByte(rgb.G):X2}{ToByte(rgb.B):X2}");
    }

    /// <summary>Converte un esadecimale #RRGGBB in OKLCH: luminosità 0..1, croma, tinta in gradi 0..360.</summary>
    public static (double Lightness, double Chroma, double Hue) ToOklch(string hex)
    {
        var r = ToLinear(int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d);
        var g = ToLinear(int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d);
        var b = ToLinear(int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d);

        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);

        var lightness = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        var labA = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var labB = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;

        var hue = Math.Atan2(labB, labA) * 180 / Math.PI;
        return (lightness, Math.Sqrt(labA * labA + labB * labB), hue < 0 ? hue + 360 : hue);
    }

    private static (double R, double G, double B) OklchToLinear(double lightness, double chroma, double hue)
    {
        var radians = hue * Math.PI / 180;
        var labA = chroma * Math.Cos(radians);
        var labB = chroma * Math.Sin(radians);

        var l = lightness + 0.3963377774 * labA + 0.2158037573 * labB;
        var m = lightness - 0.1055613458 * labA - 0.0638541728 * labB;
        var s = lightness - 0.0894841775 * labA - 1.2914855480 * labB;
        l = l * l * l;
        m = m * m * m;
        s = s * s * s;

        return (
            4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    // La tolleranza assorbe gli arrotondamenti delle matrici: il bianco e i grigi danno canali come 1,0000000001.
    private static bool InGamut((double R, double G, double B) rgb) =>
        rgb.R is >= -1e-6 and <= 1 + 1e-6 && rgb.G is >= -1e-6 and <= 1 + 1e-6 && rgb.B is >= -1e-6 and <= 1 + 1e-6;

    private static double ToLinear(double channel) =>
        channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

    private static double ToGamma(double channel) =>
        channel <= 0.0031308 ? 12.92 * channel : 1.055 * Math.Pow(channel, 1 / 2.4) - 0.055;

    private static int ToByte(double linear) =>
        (int)Math.Round(ToGamma(Math.Clamp(linear, 0, 1)) * 255, MidpointRounding.AwayFromZero);
}
