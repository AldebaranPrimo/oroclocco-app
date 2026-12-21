// Classe segnaposto dei testi che gli strumenti MCP restituiscono all'utente (conferme di cancellazioni, segnalazioni
// ignorate o ripristinate): IStringLocalizer<McpTexts> legge Resources/McpTexts.resx (inglese, la lingua di riserva) e
// Resources/McpTexts.<lingua>.resx. Nomi e descrizioni degli strumenti restano invece in inglese nel codice, per ogni
// lingua, perché li legge il client MCP e non l'utente; i messaggi d'errore delle regole stanno nei testi del dominio.

namespace Oroclocco.Localization;

/// <summary>Segnaposto dei testi delle risposte MCP: serve solo come parametro di tipo di IStringLocalizer.</summary>
public sealed class McpTexts
{
    private McpTexts()
    {
    }
}
