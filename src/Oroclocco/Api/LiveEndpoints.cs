// Canale «dal vivo» delle pagine web: GET /api/events resta aperto e trasmette con Server-Sent Events (lo standard dei browser
// letto da EventSource) un evento «changed» ogni volta che il database cambia, da qualunque strada arrivi la modifica. La pagina
// a quel punto rilegge ciò che mostra. Un evento «ping» parte appena la pagina è iscritta, così la risposta inizia subito e il
// browser segnala la connessione aperta (evento open): una pagina che rilegge i dati a ogni apertura, anche dopo una
// ricaduta della rete, non perde cambiamenti. Poi un ping ogni 25 secondi senza cambiamenti tiene viva la connessione: il
// formato di .NET (SseItem) non permette le righe di commento dello standard, quindi il ping è un evento con un nome suo,
// che porta come dato il numero della versione del servizio: la pagina lo confronta con il proprio e, se il server è stato
// aggiornato dopo che la pagina si è aperta, invita a ricaricarla. Il flusso finisce quando la pagina si chiude e quando il servizio si ferma: senza il secondo caso
// l'arresto aspetterebbe queste richieste, che da sole non finiscono mai.

using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Oroclocco.Data;

namespace Oroclocco.Api;

/// <summary>Registra l'endpoint degli eventi dal vivo sotto /api; l'accesso è controllato da chi lo ospita.</summary>
public static class LiveEndpoints
{
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(25);

    /// <summary>Aggiunge GET /api/events all'applicazione; version è il numero della versione installata, inviato con ogni ping.</summary>
    public static void MapLiveApi(this WebApplication app, string version) =>
        app.MapGet("/api/events", (ChangeNotifier notifier, IHostApplicationLifetime lifetime, HttpContext context) =>
            TypedResults.ServerSentEvents(StreamAsync(notifier, version, lifetime.ApplicationStopping, context.RequestAborted)));

    private static async IAsyncEnumerable<SseItem<string>> StreamAsync(
        ChangeNotifier notifier,
        string version,
        CancellationToken stopping,
        [EnumeratorCancellation] CancellationToken requestAborted)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(stopping, requestAborted);
        await foreach (var signal in notifier.Subscribe(KeepAlive, ended.Token))
        {
            // Un evento senza dati non viene consegnato dal browser: «changed» ripete il nome, il ping porta la versione.
            // SseItem vuole prima il dato e poi il nome dell'evento.
            yield return signal == LiveSignal.Changed
                ? new SseItem<string>("changed", "changed")
                : new SseItem<string>(version, "ping");
        }
    }
}
