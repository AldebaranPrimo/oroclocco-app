// Lingua di ogni richiesta HTTP (pagine, API e /mcp): è quella salvata nelle impostazioni, mai quella del browser, perché
// l'installazione ha un solo utente e una sola lingua. Si usa il meccanismo ufficiale di ASP.NET Core
// (RequestLocalizationMiddleware con un RequestCultureProvider proprio, vedi
// https://learn.microsoft.com/en-us/aspnet/core/fundamentals/localization/select-language-culture?view=aspnetcore-10.0),
// ma cambia solo la cultura dell'interfaccia, quella dei testi: la cultura dei formati resta invariante, così date, numeri,
// SQL, API e MCP non cambiano forma né calendario con la lingua.

using System.Globalization;
using Microsoft.AspNetCore.Localization;
using Oroclocco.Domain;

namespace Oroclocco.Localization;

/// <summary>Sceglie la cultura dei testi della richiesta dalla lingua salvata, letta da <see cref="SettingsService"/>.</summary>
public sealed class StoredLanguageCultureProvider : RequestCultureProvider
{
    /// <summary>
    /// Opzioni del middleware di localizzazione: solo questo fornitore (niente lingua del browser, cookie o indirizzo),
    /// cultura dei formati sempre invariante, culture dei testi quelle di <see cref="Languages"/>.
    /// </summary>
    public static RequestLocalizationOptions CreateOptions()
    {
        var fallback = Languages.CultureOf(Languages.DefaultCode);
        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture, fallback),
            SupportedCultures = [CultureInfo.InvariantCulture],
            SupportedUICultures = Languages.All.Select(language => language.Culture).ToList(),
        };
        options.RequestCultureProviders = [new StoredLanguageCultureProvider()];
        return options;
    }

    /// <summary>Cultura invariante per i formati, cultura della lingua salvata per i testi.</summary>
    public override async Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        var settings = httpContext.RequestServices.GetRequiredService<SettingsService>();
        var stored = await settings.GetStoredAsync(httpContext.RequestAborted);

        // Il nome vuoto è quello della cultura invariante.
        return new ProviderCultureResult(CultureInfo.InvariantCulture.Name, Languages.CultureOf(stored.Language).Name);
    }
}
