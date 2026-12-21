// Client minimo dell'API di Clockify, in sola lettura: esegue richieste GET e legge le raccolte fino all'ultima pagina.
// Documentazione: https://docs.clockify.me/ (autenticazione con l'header X-Api-Key). Il messaggio di un errore di Clockify
// segue la lingua salvata nelle impostazioni, che la riga di comando imposta prima dell'importazione.

using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Import;

/// <summary>
/// Accesso in lettura a Clockify. Un errore HTTP interrompe il lavoro riportando il corpo della risposta; texts dà il testo
/// del messaggio.
/// </summary>
public sealed class ClockifyClient(HttpClient http, string apiKey, IStringLocalizer<DomainTexts> texts)
{
    private const string BaseUrl = "https://api.clockify.me/api/v1";
    private const int PageSize = 200;

    /// <summary>Legge un singolo oggetto o elenco non paginato.</summary>
    public async Task<JsonElement> GetAsync(string pathAndQuery, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}{pathAndQuery}");
        request.Headers.Add("X-Api-Key", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(texts["Clockify_HttpError", (int)response.StatusCode, pathAndQuery, body]);
        }

        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    /// <summary>Legge una raccolta pagina per pagina, fino alla prima pagina vuota.</summary>
    /// <param name="path">Percorso senza parametri di pagina.</param>
    /// <param name="query">Eventuali filtri aggiuntivi, nella forma <c>nome=valore</c>.</param>
    public async Task<IReadOnlyList<JsonElement>> GetAllPagesAsync(string path, string? query, CancellationToken cancellationToken)
    {
        var items = new List<JsonElement>();
        for (var page = 1; ; page++)
        {
            var filter = query is null ? "" : $"&{query}";
            var batch = await GetAsync($"{path}?page={page}&page-size={PageSize}{filter}", cancellationToken);
            if (batch.GetArrayLength() == 0)
            {
                return items;
            }

            items.AddRange(batch.EnumerateArray());
        }
    }
}
