// Dicitura del forfait di un progetto, la stessa nell'anteprima, nel file Excel e nelle risposte dell'MCP. Parole e posto
// del simbolo dell'euro vengono dai testi di esportazione (ExportTexts) nella lingua scelta; separatori delle migliaia e dei
// decimali dalla cultura di quella lingua (in italiano 2.000,00, in inglese 2,000.00), mai dalla lingua della macchina.

using System.Globalization;
using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Costruisce la dicitura informativa di un forfait, per esempio «forfait: 5 giornate, 2.000,00 €».</summary>
public static class FixedFee
{
    /// <summary>
    /// Dicitura del forfait nella lingua dei testi del momento: quantità (senza zeri finali) e unità quando la quantità
    /// c'è, poi l'importo in euro e, se presente, la descrizione dopo un trattino lungo.
    /// </summary>
    /// <param name="texts">Testi di esportazione; la loro cultura (quella dell'interfaccia) dà anche i separatori dei numeri.</param>
    /// <param name="amountCents">Importo del forfait in centesimi.</param>
    /// <param name="quantity">Numero di giornate o di ore, anche con decimali; null se non indicato.</param>
    /// <param name="unit">DAYS oppure HOURS.</param>
    /// <param name="description">Breve descrizione del forfait; vuota se assente.</param>
    public static string Label(IStringLocalizer<ExportTexts> texts, long amountCents, double? quantity, string unit, string? description)
    {
        var numbers = CultureInfo.CurrentUICulture;
        string amount = texts["FixedFee_Money", (amountCents / 100m).ToString("#,##0.00", numbers)];
        string label = quantity is { } value
            ? texts["FixedFee_WithQuantity", value.ToString("#,##0.##", numbers), UnitName(texts, value, unit), amount]
            : texts["FixedFee_AmountOnly", amount];
        return string.IsNullOrWhiteSpace(description) ? label : $"{label} — {description.Trim()}";
    }

    // Due forme per unità: il singolare solo per la quantità 1, il plurale per tutte le altre (anche 0 e 1,5). Basta per
    // italiano e inglese; una lingua con più forme di plurale (per esempio il polacco) o con il singolare anche sotto 2
    // (il francese) non si esprime con le sole traduzioni: servirebbe una regola dei plurali per lingua, qui in codice.
    private static string UnitName(IStringLocalizer<ExportTexts> texts, double quantity, string unit) => (unit, quantity == 1) switch
    {
        (FixedUnits.Hours, true) => texts["FixedFee_Hour"],
        (FixedUnits.Hours, false) => texts["FixedFee_Hours"],
        (_, true) => texts["FixedFee_Day"],
        _ => texts["FixedFee_Days"],
    };
}
