// Frammenti in inglese delle descrizioni degli strumenti MCP usati da più classi: formato delle date e elenco delle fasi.
// Le descrizioni sono in inglese per ogni lingua scelta (regola del progetto: ciò che l'utente vede, anche via
// MCP, è in inglese) e citano alla lettera i valori accettati; i testi delle risposte seguono invece la lingua scelta
// (McpTexts). Le etichette italiane delle fasi restano in ProjectPhases, per l'interfaccia.

namespace Oroclocco.Mcp;

/// <summary>Frammenti costanti delle descrizioni MCP, utilizzabili negli attributi.</summary>
public static class McpDescriptions
{
    /// <summary>Formato dei giorni accettato da tutti gli strumenti.</summary>
    public const string Date = "YYYY-MM-DD";

    /// <summary>Primo giorno compreso di un periodo.</summary>
    public const string From = "From this day, " + Date + ", inclusive.";

    /// <summary>Ultimo giorno compreso di un periodo.</summary>
    public const string To = "To this day, " + Date + ", inclusive.";

    /// <summary>
    /// Codici delle fasi di un progetto con il loro significato in inglese, nello stesso ordine di ProjectPhases.All; una
    /// prova controlla che ci siano tutti i codici.
    /// </summary>
    public const string Phases =
        "IDEA (idea), ANALYSIS (analysis), QUOTE (quote), DESIGN (design), DEVELOPMENT (in development), BETA (in beta), " +
        "RELEASED (released), EVOLUTION (resumed for an evolution), WAITING_CLIENT (waiting for the client), PAUSED (paused), CLOSED (closed)";
}
