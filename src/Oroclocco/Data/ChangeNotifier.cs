// Bacheca degli avvisi «i dati sono cambiati», a cui si iscrive ogni pagina aperta (tramite /api/events). Chi rileva un
// cambiamento chiama Publish; ogni iscritto riceve il segnale nella propria coda, che tiene al massimo un segnale in attesa:
// a una pagina lenta basta sapere che qualcosa è cambiato, non quante volte, quindi i segnali in più si fondono in uno e la
// memoria non cresce. Il primo segnale conferma l'iscrizione; se poi per un certo tempo non succede nulla, l'iscritto riceve
// un segnale «a vuoto», che l'endpoint usa per tenere viva la connessione.

using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Oroclocco.Data;

/// <summary>Segnale ricevuto da un iscritto.</summary>
public enum LiveSignal
{
    /// <summary>Primo segnale di ogni flusso: l'iscrizione è attiva e da qui in poi nessun cambiamento sfugge.</summary>
    Subscribed,

    /// <summary>I dati sono cambiati dall'ultimo segnale.</summary>
    Changed,

    /// <summary>Nessun cambiamento nell'intervallo indicato all'iscrizione: serve solo a tenere viva la connessione.</summary>
    Idle,
}

/// <summary>Distribuisce a tutti gli iscritti l'avviso che il database è cambiato. Si usa come singleton.</summary>
public sealed class ChangeNotifier
{
    private readonly Lock gate = new();
    private readonly List<Channel<bool>> subscribers = [];

    /// <summary>Avvisa ogni iscritto; chi ha già un segnale in attesa non ne riceve un secondo.</summary>
    public void Publish()
    {
        lock (gate)
        {
            foreach (var subscriber in subscribers)
            {
                subscriber.Writer.TryWrite(true);
            }
        }
    }

    /// <summary>
    /// Flusso dei segnali per un iscritto. L'iscrizione parte quando si comincia a leggere il flusso e il primo segnale,
    /// <see cref="LiveSignal.Subscribed"/>, dice che è attiva: arrivano solo i cambiamenti successivi. Il flusso finisce,
    /// senza eccezioni, quando si annulla <paramref name="cancellationToken"/>.
    /// </summary>
    /// <param name="keepAlive">Dopo quanto tempo senza cambiamenti si emette un segnale <see cref="LiveSignal.Idle"/>.</param>
    public async IAsyncEnumerable<LiveSignal> Subscribe(TimeSpan keepAlive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Capacità uno e scarto dei nuovi a coda piena: è così che più cambiamenti ravvicinati diventano un solo segnale.
        var channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });
        lock (gate)
        {
            subscribers.Add(channel);
        }

        try
        {
            yield return LiveSignal.Subscribed;
            while (true)
            {
                LiveSignal signal;
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    idle.CancelAfter(keepAlive);
                    try
                    {
                        await channel.Reader.ReadAsync(idle.Token);
                        signal = LiveSignal.Changed;
                    }
                    catch (OperationCanceledException)
                    {
                        // Distingue la fine chiesta da chi legge dal semplice intervallo senza cambiamenti.
                        if (cancellationToken.IsCancellationRequested)
                        {
                            yield break;
                        }

                        signal = LiveSignal.Idle;
                    }
                }

                yield return signal;
            }
        }
        finally
        {
            lock (gate)
            {
                subscribers.Remove(channel);
            }
        }
    }
}
