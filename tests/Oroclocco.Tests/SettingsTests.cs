// Prove delle impostazioni di lingua e Paese: valori di un database nuovo e di uno già in uso (schema 11 portato al 12),
// modifica parziale e atomica, codici rifiutati senza cambiare nulla, elenchi delle scelte, memoria dimenticata dopo una
// scrittura esterna (a mano e attraverso la sorveglianza dei cambiamenti) e festività che seguono Paese e lingua scelti.

using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Oroclocco.Data;
using Oroclocco.Domain;

namespace Oroclocco.Tests;

public sealed class SettingsTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    [Fact]
    public async Task Starts_a_new_database_in_english_without_a_country()
    {
        var settings = await env.Settings.GetAsync(env.Token);

        Assert.Equal(("en", (string?)null, "Europe/Rome"), (settings.Language, settings.Country, settings.TimeZone));
    }

    [Fact]
    public async Task Gives_an_existing_database_italian_and_italy_keeping_its_working_hours()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oroclocco-test-{Guid.NewGuid():N}.db");
        try
        {
            // Un database fermo alla versione 11, con un orario già cambiato, come quello in uso prima delle lingue.
            await using (var connection = new SqliteConnection($"Data Source={path}"))
            {
                await connection.OpenAsync(env.Token);
                foreach (var step in new[]
                {
                    Schema.CreateVersion1, Schema.MigrateToVersion2, Schema.MigrateToVersion3, Schema.MigrateToVersion4,
                    Schema.MigrateToVersion5, Schema.MigrateToVersion6, Schema.MigrateToVersion7, Schema.MigrateToVersion8,
                    Schema.MigrateToVersion9, Schema.MigrateToVersion10, Schema.MigrateToVersion11,
                    "UPDATE work_schedule SET start_time = '08:00'; PRAGMA user_version = 11;",
                })
                {
                    await connection.ExecuteAsync(new CommandDefinition(step, cancellationToken: env.Token));
                }
            }

            var database = new Database(path);
            await database.InitializeAsync(env.Token);

            Assert.Equal(new StoredSettings("it", "IT"), await SettingsService.ReadStoredAsync(database, env.Token));
            await using var check = await database.OpenAsync(env.Token);
            Assert.Equal("08:00", await check.ExecuteScalarAsync<string>(new CommandDefinition("SELECT start_time FROM work_schedule", cancellationToken: env.Token)));
            Assert.Equal(12, await check.ExecuteScalarAsync<int>(new CommandDefinition("PRAGMA user_version;", cancellationToken: env.Token)));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Changes_only_the_given_field()
    {
        var italian = await env.Settings.UpdateAsync(new SettingsPatch(Language: "it"), env.Token);
        Assert.Equal(("it", (string?)null), (italian.Language, italian.Country));

        var italy = await env.Settings.UpdateAsync(new SettingsPatch(Country: "it"), env.Token);
        Assert.Equal(("it", "IT"), (italy.Language, italy.Country));

        var none = await env.Settings.UpdateAsync(new SettingsPatch(Country: "none"), env.Token);
        Assert.Equal(("it", (string?)null), (none.Language, none.Country));

        Assert.Equal(new StoredSettings("it", null), await SettingsService.ReadStoredAsync(env.Database, env.Token));
    }

    [Fact]
    public async Task Refuses_unknown_codes_without_changing_anything()
    {
        var language = await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Settings.UpdateAsync(new SettingsPatch(Language: "fr", Country: "IT"), env.Token));
        var country = await Assert.ThrowsAsync<DomainRuleException>(() =>
            env.Settings.UpdateAsync(new SettingsPatch(Language: "it", Country: "FR"), env.Token));

        Assert.Equal("Lingua sconosciuta: «fr». Disponibili: it, en.", language.Message);
        Assert.Equal("Paese sconosciuto: «FR». Disponibili: IT, oppure «none» per nessuna festività.", country.Message);
        Assert.Equal(new StoredSettings("en", null), await SettingsService.ReadStoredAsync(env.Database, env.Token));
    }

    [Fact]
    public async Task Lists_languages_in_their_own_language_and_countries_in_the_chosen_one()
    {
        var english = await env.Settings.GetAsync(env.Token);
        var italian = await env.Settings.UpdateAsync(new SettingsPatch(Language: "it"), env.Token);

        Assert.Equal([new NamedCode("it", "Italiano"), new NamedCode("en", "English")], english.Languages);
        Assert.Equal([new NamedCode("IT", "Italy")], english.Countries);
        Assert.Equal([new NamedCode("IT", "Italia")], italian.Countries);
    }

    [Fact]
    public async Task Reads_again_after_a_change_made_elsewhere()
    {
        Assert.Equal("en", (await env.Settings.GetStoredAsync(env.Token)).Language);
        await using (var connection = await env.Database.OpenAsync(env.Token))
        {
            await connection.ExecuteAsync(new CommandDefinition("UPDATE work_schedule SET language = 'it'", cancellationToken: env.Token));
        }

        Assert.Equal("en", (await env.Settings.GetStoredAsync(env.Token)).Language);
        env.Settings.Invalidate();
        Assert.Equal("it", (await env.Settings.GetStoredAsync(env.Token)).Language);
    }

    [Fact]
    public async Task Forgets_the_remembered_settings_when_the_watcher_sees_a_change()
    {
        var notifier = new ChangeNotifier();
        var refresh = new SettingsCacheRefresh(notifier, env.Settings);
        var watcher = new DatabaseChangeWatcher(env.Database, notifier, NullLogger<DatabaseChangeWatcher>.Instance);
        await refresh.StartAsync(env.Token);
        try
        {
            await watcher.PollAsync(env.Token);
            Assert.Equal("en", (await env.Settings.GetStoredAsync(env.Token)).Language);
            await using (var connection = await env.Database.OpenAsync(env.Token))
            {
                await connection.ExecuteAsync(new CommandDefinition("UPDATE work_schedule SET language = 'it'", cancellationToken: env.Token));
            }

            Assert.True(await watcher.PollAsync(env.Token));

            // L'avviso arriva al servizio in sottofondo senza attese garantite: si riprova per al massimo cinque secondi.
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while ((await env.Settings.GetStoredAsync(env.Token)).Language != "it" && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20, env.Token);
            }

            Assert.Equal("it", (await env.Settings.GetStoredAsync(env.Token)).Language);
        }
        finally
        {
            await refresh.StopAsync(CancellationToken.None);
            watcher.Dispose();
            refresh.Dispose();
        }
    }

    [Fact]
    public async Task Gives_the_holidays_of_the_chosen_country_in_the_chosen_language()
    {
        var holidays = new HolidayService(env.Settings, env.Holidays);
        var day = new DateOnly(2026, 12, 25);

        Assert.Empty(await holidays.BetweenAsync(day, day, env.Token));

        await env.Settings.UpdateAsync(new SettingsPatch(Country: "IT"), env.Token);
        Assert.Equal("Christmas Day", Assert.Single(await holidays.BetweenAsync(day, day, env.Token)).Name);

        await env.Settings.UpdateAsync(new SettingsPatch(Language: "it"), env.Token);
        Assert.Equal("Natale", Assert.Single(await holidays.BetweenAsync(day, day, env.Token)).Name);
    }
}
