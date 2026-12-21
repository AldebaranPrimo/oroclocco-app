// Controllo dell'origine delle richieste. Il servizio gira solo nella rete di casa e non chiede password: questo controllo è ciò
// che impedisce a un sito qualsiasi, aperto nel browser di chi sta in quella rete, di leggere o scrivere le ore.
// La specifica MCP chiede di rifiutare con 403 un'origine non valida.

namespace Oroclocco.Security;

/// <summary>Decide se una richiesta proveniente da un browser può passare.</summary>
/// <param name="allowedOrigins">Origini ammesse oltre a quella del servizio; di norma nessuna.</param>
public sealed class AccessControl(IEnumerable<string> allowedOrigins)
{
    private readonly HashSet<string> allowed = new(allowedOrigins, StringComparer.OrdinalIgnoreCase);

    /// <summary>Vero se la richiesta non viene da un browser, viene dal servizio stesso o da un'origine ammessa.</summary>
    /// <param name="origin">Valore dell'header Origin, assente per i client che non sono browser.</param>
    /// <param name="ownOrigin">Origine del servizio, quella del calendario web.</param>
    public bool IsOriginAllowed(string? origin, string? ownOrigin) =>
        string.IsNullOrEmpty(origin) || string.Equals(origin, ownOrigin, StringComparison.OrdinalIgnoreCase) || allowed.Contains(origin);
}
