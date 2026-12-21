// Errore previsto dalle regole del registro (voce fatturata, riferimento inesistente, data non valida...).
// Deriva da McpException perché l'SDK MCP mostra al client solo il messaggio di questo tipo di eccezione. Il messaggio arriva
// già tradotto nella lingua scelta: chi lancia l'errore lo prende dai file dei testi (Resources/DomainTexts*.resx e simili).

using ModelContextProtocol;

namespace Oroclocco.Domain;

/// <summary>Regola violata, con un messaggio nella lingua scelta destinato a chi ha fatto la richiesta.</summary>
public class DomainRuleException(string message) : McpException(message);

/// <summary>
/// Un progetto con voci fatturate non può cambiare cliente; se ne deriva uno nuovo. Tipo a parte perché la pagina
/// «Progetti» offre la derivazione solo per questo rifiuto (l'API lo restituisce con il codice 409); per l'MCP resta un
/// errore con lo stesso messaggio, come ogni altra regola.
/// </summary>
public sealed class ClientChangeRefusedException(string message) : DomainRuleException(message);
