// Prove dell'insieme degli strumenti MCP: nomi inglesi unici in snake_case, elenco delle fasi completo nelle descrizioni,
// impostazioni di lingua e Paese lette e cambiate dall'MCP come dalla pagina, conferme nella lingua scelta.

using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using Oroclocco.Domain;
using Oroclocco.Localization;
using Oroclocco.Mcp;

namespace Oroclocco.Tests;

public sealed partial class McpToolsTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    [Fact]
    public void Every_tool_has_a_unique_english_snake_case_name()
    {
        var names = typeof(CatalogTools).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(type => type.GetMethods())
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToList();

        Assert.Equal(59, names.Count);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, name => Assert.Matches(SnakeCase(), name));
        Assert.Contains("get_settings", names);
        Assert.Contains("update_settings", names);
    }

    [Fact]
    public void Phase_description_lists_every_phase_code()
    {
        Assert.All(ProjectPhases.All, phase => Assert.Contains($"{phase.Code} (", McpDescriptions.Phases));
    }

    [Fact]
    public async Task Settings_tools_read_and_change_language_and_country_like_the_page()
    {
        var tools = new WorkScheduleTools(
            new WorkScheduleService(env.Database, TestEnvironment.Localizer<Texts>()),
            new HolidayService(env.Settings, env.Holidays),
            env.Settings);

        var italian = await tools.UpdateSettings(language: "it", country: "IT", cancellationToken: env.Token);
        Assert.Equal(("it", "IT"), (italian.Language, italian.Country));
        Assert.NotEmpty(await tools.Holidays("2026-12-01", "2026-12-31", env.Token));

        // Un campo assente resta com'è; «none» toglie il Paese e con lui le festività.
        var noCountry = await tools.UpdateSettings(country: SettingsService.NoCountry, cancellationToken: env.Token);
        Assert.Equal(("it", (string?)null), (noCountry.Language, noCountry.Country));
        Assert.Equal(noCountry.Country, (await tools.GetSettings(env.Token)).Country);
        Assert.Empty(await tools.Holidays("2026-12-01", "2026-12-31", env.Token));

        await Assert.ThrowsAsync<DomainRuleException>(() => tools.UpdateSettings(language: "xx", cancellationToken: env.Token));
        Assert.Equal("it", (await tools.GetSettings(env.Token)).Language);
    }

    [Fact]
    public async Task Confirmations_follow_the_language_of_the_texts()
    {
        var tools = new CatalogTools(env.Catalog);
        var italianTag = await tools.AddTag("PROVA-IT", env.Token);
        var englishTag = await tools.AddTag("PROVA-EN", env.Token);

        Assert.Equal($"Etichetta {italianTag.Id} cancellata.", await tools.DeleteTag(italianTag.Id, env.Token));

        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            Assert.Equal($"Tag {englishTag.Id} deleted.", await tools.DeleteTag(englishTag.Id, env.Token));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [GeneratedRegex("^[a-z]+(_[a-z]+)*$")]
    private static partial Regex SnakeCase();
}
