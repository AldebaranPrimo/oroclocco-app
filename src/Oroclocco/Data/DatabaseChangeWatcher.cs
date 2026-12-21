// Sorveglianza del file SQLite per l'interfaccia dal vivo: tiene aperta una connessione tutta sua e circa una volta al
// secondo legge «PRAGMA data_version». Per la documentazione di SQLite (https://www.sqlite.org/pragma.html#pragma_data_version)
// quel numero cambia fra due letture della stessa connessione se nel frattempo un'ALTRA connessione ha salvato modifiche,
// anche di un altro processo. Questa connessione non scrive mai, quindi ogni scrittura (API del calendario, MCP, importazione,
// qualunque strada futura) viene vista senza aggiungere nulla ai servizi e senza strade che si possano dimenticare.
// Il numero ha senso solo fra letture della stessa connessione: per questo la connessione resta aperta e non torna nel pool, dove i servizi
// la riprenderebbero. Un controllo fallito finisce nel log; si riapre la connessione e si avvisano comunque le pagine, perché
// nel frattempo un cambiamento potrebbe essere sfuggito.

using Dapper;
using Microsoft.Data.Sqlite;

namespace Oroclocco.Data;

/// <summary>Controlla periodicamente se il database è cambiato e, se sì, avvisa le pagine tramite <see cref="ChangeNotifier"/>.</summary>
public sealed class DatabaseChangeWatcher(Database database, ChangeNotifier notifier, ILogger<DatabaseChangeWatcher> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private SqliteConnection? connection;
    private long lastVersion;
    private bool reopening;

    /// <summary>
    /// Un controllo: alla prima chiamata apre la connessione e prende il valore di partenza, poi avvisa se il valore è cambiato.
    /// Restituisce vero se ha avvisato. Non va chiamato da più thread insieme.
    /// </summary>
    public async Task<bool> PollAsync(CancellationToken cancellationToken)
    {
        if (connection is null)
        {
            var opened = await database.OpenAsync(cancellationToken);
            try
            {
                lastVersion = await ReadVersionAsync(opened, cancellationToken);
            }
            catch
            {
                await opened.DisposeAsync();
                throw;
            }

            connection = opened;
            if (!reopening)
            {
                return false;
            }

            reopening = false;
            notifier.Publish();
            return true;
        }

        var version = await ReadVersionAsync(connection, cancellationToken);
        if (version == lastVersion)
        {
            return false;
        }

        lastVersion = version;
        notifier.Publish();
        return true;
    }

    /// <summary>Chiude la connessione di sorveglianza.</summary>
    public override void Dispose()
    {
        connection?.Dispose();
        connection = null;
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await PollAsync(stoppingToken);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogError(error, "Controllo dei cambiamenti del database non riuscito");
                    connection?.Dispose();
                    connection = null;
                    reopening = true;
                }

                await Task.Delay(Interval, stoppingToken);
            }
        }
        finally
        {
            connection?.Dispose();
            connection = null;
        }
    }

    private static Task<long> ReadVersionAsync(SqliteConnection target, CancellationToken cancellationToken) =>
        target.ExecuteScalarAsync<long>(new CommandDefinition("PRAGMA data_version;", cancellationToken: cancellationToken));
}
