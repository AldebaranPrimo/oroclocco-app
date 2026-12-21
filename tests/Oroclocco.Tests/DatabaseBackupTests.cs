// Prove della copia di sicurezza: il file scritto è un database leggibile con gli stessi dati, la copia del giorno si
// sostituisce, restano solo le quattordici più recenti e i file estranei non vengono toccati.

using Dapper;
using Microsoft.Data.Sqlite;
using Oroclocco.Data;

namespace Oroclocco.Tests;

public sealed class DatabaseBackupTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"oroclocco-copie-{Guid.NewGuid():N}");

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public async ValueTask DisposeAsync()
    {
        await env.DisposeAsync();
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task Copy_is_a_readable_database_with_the_same_entries()
    {
        var project = await env.AddProjectAsync();
        await env.AddHourAsync(project.Id);
        var backup = new DatabaseBackup(env.Database, env.Time, env.Clock, directory);

        var path = await backup.RunAsync(env.Token);
        var again = await backup.RunAsync(env.Token);

        Assert.Equal(path, again);
        Assert.EndsWith("oroclocco-copia-2026-11-09.db", path);
        await using var copy = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
        await copy.OpenAsync(env.Token);
        Assert.Equal(1, await copy.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM time_entries"));
    }

    [Fact]
    public async Task Only_the_fourteen_most_recent_copies_are_kept_and_other_files_stay()
    {
        var backup = new DatabaseBackup(env.Database, env.Time, env.Clock, directory);
        Directory.CreateDirectory(directory);
        var foreign = Path.Combine(directory, "oroclocco.db");
        await File.WriteAllTextAsync(foreign, "copia fatta a mano", env.Token);

        for (var day = 0; day < 16; day++)
        {
            await backup.RunAsync(env.Token);
            env.Clock.Now = env.Clock.Now.AddDays(1);
        }

        var copies = Directory.GetFiles(directory, "oroclocco-copia-*.db").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(14, copies.Count);
        Assert.Equal("oroclocco-copia-2026-11-11.db", copies[0]);
        Assert.True(File.Exists(foreign));
    }
}
