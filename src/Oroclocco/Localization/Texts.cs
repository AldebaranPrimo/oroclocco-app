// Classe segnaposto dei testi condivisi del servizio: IStringLocalizer<Texts> legge Resources/Texts.resx (inglese, la
// lingua di riserva) e Resources/Texts.<lingua>.resx (per esempio Texts.it.resx). Contiene i testi di impostazioni,
// festività, orario di lavoro, manifest dell'app e riga di comando. Le altre aree hanno una classe segnaposto propria in
// questa cartella, con il file omonimo in Resources/, perché ogni area si traduca senza toccare le altre.

namespace Oroclocco.Localization;

/// <summary>Segnaposto dei testi condivisi: serve solo come parametro di tipo di IStringLocalizer.</summary>
public sealed class Texts
{
    private Texts()
    {
    }
}
