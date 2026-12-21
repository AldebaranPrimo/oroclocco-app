// Classe segnaposto dei testi delle regole del registro: IStringLocalizer<DomainTexts> legge Resources/DomainTexts.resx
// (inglese, la lingua di riserva) e Resources/DomainTexts.<lingua>.resx (per esempio DomainTexts.it.resx). Contiene i
// messaggi di voci e timer, anagrafiche, ore macchina, panoramica e diario dei progetti, colori, date e orari, gli errori
// propri dell'API e quello dell'importazione da Clockify. I servizi ricevono il localizzatore dalla configurazione dei
// servizi; le funzioni statiche (date, colori) lo costruiscono con Localizers.Create.

namespace Oroclocco.Localization;

/// <summary>Segnaposto dei testi delle regole: serve solo come parametro di tipo di IStringLocalizer.</summary>
public sealed class DomainTexts
{
    private DomainTexts()
    {
    }
}
