// Classe segnaposto dei testi di esportazione, fatturazione e rapporti: IStringLocalizer<ExportTexts> legge
// Resources/ExportTexts.resx (inglese, la lingua di riserva) e Resources/ExportTexts.<lingua>.resx (per esempio
// ExportTexts.it.resx). Contiene i testi e i formati del file Excel per il cliente, i nomi dei file, gli avvisi
// dell'anteprima, la dicitura dei forfait e i messaggi d'errore di esportazione, fatturazione e riepiloghi.

namespace Oroclocco.Localization;

/// <summary>Segnaposto dei testi di esportazione e rapporti: serve solo come parametro di tipo di IStringLocalizer.</summary>
public sealed class ExportTexts
{
    private ExportTexts()
    {
    }
}
