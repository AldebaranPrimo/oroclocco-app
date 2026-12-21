// Copia di sicurezza del file SQLite, fatta dal servizio stesso: all'avvio e poi una volta al giorno scrive nella cartella
// delle copie un file completo e coerente (comando VACUUM INTO di SQLite), uno per giorno, e tiene gli ultimi quattordici.
// Copiare a mano il file mentre il servizio scrive non è sicuro; questi file invece si possono copiare in ogni momento.
// Stanno sullo stesso disco dei dati: proteggono da errori e file rovinati, non dalla rottura del disco. Per quella vanno
// portati su un'altra macchina.

using System.Globalization;
using Dapper;
using Oroclocco.Domain;

namespace Oroclocco.Data;

/// <summary>Crea le copie giornaliere del database e cancella le più vecchie.</summary>
/// <param name="directory">Cartella delle copie; viene creata se manca.</param>
public sealed class DatabaseBackup(Database database, TimeConverter time, TimeProvider clock, string directory)
{
    private const string Prefix = "oroclocco-copia-";
    private const int Kept = 14;

    /// <summary>
    /// Scrive la copia di oggi, sostituendo quella eventualmente già fatta in giornata, e restituisce il percorso del file.
    /// Cancella solo i file con il nome delle copie, oltre i quattordici più recenti: il resto della cartella non si tocca.
    /// </summary>
    public async Task<string> RunAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{Prefix}{time.LocalDate(clock.GetUtcNow())}.db");
        var temporary = path + ".tmp";

        // VACUUM INTO rifiuta un file già esistente: si scrive accanto e si sostituisce solo a copia riuscita.
        File.Delete(temporary);
        await using (var connection = await database.OpenAsync(cancellationToken))
        {
            await connection.ExecuteAsync(new CommandDefinition("VACUUM INTO @Path", new { Path = temporary }, cancellationToken: cancellationToken));
        }

        File.Move(temporary, path, overwrite: true);

        // Il nome contiene la data in formato AAAA-MM-GG: l'ordine alfabetico è quello cronologico.
        foreach (var old in Directory.GetFiles(directory, $"{Prefix}*.db").Order(StringComparer.Ordinal).Reverse().Skip(Kept))
        {
            File.Delete(old);
        }

        return path;
    }
}

/// <summary>Esegue la copia all'avvio del servizio e poi ogni ventiquattro ore; un errore finisce nel log e si riprova il giorno dopo.</summary>
public sealed class DatabaseBackupJob(DatabaseBackup backup, TimeProvider clock, ILogger<DatabaseBackupJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var path = await backup.RunAsync(stoppingToken);
                logger.LogInformation("Copia del database scritta in {Path}", path);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError(error, "Copia del database non riuscita");
            }

            await Task.Delay(TimeSpan.FromHours(24), clock, stoppingToken);
        }
    }
}
