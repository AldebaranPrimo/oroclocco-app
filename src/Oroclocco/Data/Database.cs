// Accesso al file SQLite: apre le connessioni con le chiavi esterne attive e crea lo schema al primo avvio.
// Il file deve stare sul disco della macchina che esegue il servizio: su una cartella di rete blocchi e WAL non sono affidabili.

using Dapper;
using Microsoft.Data.Sqlite;
using Oroclocco.Localization;

namespace Oroclocco.Data;

/// <summary>Punto unico da cui i servizi ottengono le connessioni al database.</summary>
public sealed class Database
{
    private readonly string connectionString;

    static Database()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    /// <param name="filePath">Percorso già validato con <see cref="ResolvePath"/>.</param>
    public Database(string filePath)
    {
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString();
    }

    /// <summary>Rende assoluto il percorso, crea la cartella e rifiuta i percorsi di rete.</summary>
    public static string ResolvePath(string configuredPath)
    {
        var fullPath = Path.GetFullPath(configuredPath);
        var isNetworkPath = fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            || (OperatingSystem.IsWindows() && new DriveInfo(fullPath).DriveType == DriveType.Network);
        if (isNetworkPath)
        {
            // La lingua salvata non si può ancora leggere: il messaggio segue la lingua del sistema.
            throw new InvalidOperationException(Localizers.Create<Texts>()["Database_NetworkPath", fullPath]);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        return fullPath;
    }

    /// <summary>Apre una nuova connessione; la chiude chi la riceve.</summary>
    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    /// <summary>Attiva la modalità WAL e crea lo schema se il file è nuovo. Si chiama una volta all'avvio.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition("PRAGMA journal_mode = WAL;", cancellationToken: cancellationToken));

        var version = await connection.ExecuteScalarAsync<int>(new CommandDefinition("PRAGMA user_version;", cancellationToken: cancellationToken));
        if (version >= Schema.Version)
        {
            return;
        }

        // Ogni file parte dalla versione che ha: i passi successivi si applicano in ordine, tutti insieme o nessuno.
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (version < 1)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.CreateVersion1, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 2)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion2, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 3)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion3, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 4)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion4, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 5)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion5, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 6)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion6, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 7)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion7, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 8)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion8, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 9)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion9, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 10)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion10, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 11)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion11, transaction: transaction, cancellationToken: cancellationToken));
        }

        if (version < 12)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.MigrateToVersion12, transaction: transaction, cancellationToken: cancellationToken));
        }

        // Un file senza versione è nato adesso: lingua e Paese partono dai valori di un'installazione nuova, non da quelli
        // che il passo 12 dà ai database già in uso.
        if (version == 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(Schema.NewDatabaseSettings, transaction: transaction, cancellationToken: cancellationToken));
        }

        await connection.ExecuteAsync(new CommandDefinition($"PRAGMA user_version = {Schema.Version};", transaction: transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }
}
