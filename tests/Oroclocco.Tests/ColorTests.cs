// Prove dei colori: conversioni OKLCH e sRGB, sfumature dei progetti calcolate dal colore del cliente, colore automatico
// dei clienti, validazione dei colori scelti, stabilità delle posizioni, campi esposti a pagina e MCP, anteprima
// dell'esportazione e passaggio dei dati esistenti alla versione 5 dello schema.

using System.Globalization;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Oroclocco.Data;
using Oroclocco.Domain;

namespace Oroclocco.Tests;

public sealed class ColorTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private static int[] Channels(string hex) =>
        [.. Enumerable.Range(0, 3).Select(index => int.Parse(hex.AsSpan(1 + 2 * index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))];

    private static double HueDistance(double first, double second) => Math.Abs((first - second + 540) % 360 - 180);

    [Theory]
    [InlineData("#FFFFFF")]
    [InlineData("#000000")]
    [InlineData("#FF0000")]
    [InlineData("#00FF00")]
    [InlineData("#0000FF")]
    [InlineData("#2F7FD8")]
    [InlineData("#E8AB25")]
    [InlineData("#1E2430")]
    [InlineData("#7A849B")]
    public void Round_trip_keeps_the_colour_within_one_step_per_channel(string hex)
    {
        var (lightness, chroma, hue) = ProjectColors.ToOklch(hex);

        var back = ProjectColors.FromOklch(lightness, chroma, hue);

        Assert.All(Channels(hex).Zip(Channels(back)), pair => Assert.InRange(Math.Abs(pair.First - pair.Second), 0, 1));
    }

    // Il bianco viene dalla tabella della pagina di riferimento di OKLab (L 1, a e b nulli); i primari sRGB dai valori OKLCH
    // pubblicati nel modulo CSS Color 4 e su oklch.com, con tre decimali.
    [Theory]
    [InlineData("#FFFFFF", 1.000, 0.000, null)]
    [InlineData("#FF0000", 0.628, 0.258, 29.23)]
    [InlineData("#00FF00", 0.866, 0.295, 142.50)]
    [InlineData("#0000FF", 0.452, 0.313, 264.05)]
    public void Known_colours_have_the_reference_values(string hex, double lightness, double chroma, double? hue)
    {
        var actual = ProjectColors.ToOklch(hex);

        Assert.Equal(lightness, actual.Lightness, 0.001);
        Assert.Equal(chroma, actual.Chroma, 0.001);
        if (hue is { } expectedHue)
        {
            Assert.Equal(expectedHue, actual.Hue, 0.05);
        }
    }

    [Theory]
    [InlineData("#2F7FD8")]
    [InlineData("#D83A2F")]
    [InlineData("#E8C525")]
    [InlineData("#3FB37F")]
    [InlineData("#B04FC9")]
    public void First_21_shades_are_valid_different_and_close_to_the_client_hue(string clientColor)
    {
        var clientHue = ProjectColors.ToOklch(clientColor).Hue;

        var shades = Enumerable.Range(0, 21).Select(position => ProjectColors.Shade(clientColor, position)).ToList();

        Assert.All(shades, shade => Assert.Matches("^#[0-9A-F]{6}$", shade));
        Assert.Equal(21, shades.Distinct().Count());
        Assert.All(shades, shade => Assert.InRange(HueDistance(ProjectColors.ToOklch(shade).Hue, clientHue), 0, 40));
    }

    [Fact]
    public void Grey_client_gives_low_chroma_shades()
    {
        Assert.All(
            Enumerable.Range(0, 21).Select(position => ProjectColors.Shade("#808080", position)),
            shade => Assert.InRange(ProjectColors.ToOklch(shade).Chroma, 0, 0.01));
    }

    [Fact]
    public void Automatic_client_colours_differ_and_have_the_fixed_lightness()
    {
        var colours = Enumerable.Range(1, 12).Select(id => ProjectColors.AutomaticClient(id)).ToList();

        Assert.Equal(12, colours.Distinct().Count());
        Assert.All(colours, colour => Assert.Equal(0.72, ProjectColors.ToOklch(colour).Lightness, 0.01));
    }

    [Fact]
    public async Task Colours_are_validated_and_stored_in_upper_case()
    {
        async Task RefusedAsync(Func<Task> action) =>
            Assert.Contains("Colore non valido", (await Assert.ThrowsAsync<DomainRuleException>(action)).Message);

        await RefusedAsync(() => env.Catalog.AddClientAsync(new ClientDraft("ACM", Color: "blu"), env.Token));
        await RefusedAsync(() => env.Catalog.AddClientAsync(new ClientDraft("ACM", Color: "#12345"), env.Token));
        await RefusedAsync(() => env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", Color: "#GG0000"), env.Token));
        await RefusedAsync(() => env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", Color: "2F7FD8"), env.Token));
        Assert.Empty(await env.Catalog.ListClientsAsync(true, env.Token));
        Assert.Empty(await env.Catalog.ListProjectsAsync(null, true, env.Token));

        var client = await env.Catalog.AddClientAsync(new ClientDraft("ACM", Color: "#2f7fd8"), env.Token);
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", client.Id, Color: "#abcdef"), env.Token);
        Assert.Equal(("#2F7FD8", "#2F7FD8"), (client.Color, client.EffectiveColor));
        Assert.Equal(("#ABCDEF", "#ABCDEF", "#2F7FD8"), (project.Color, project.EffectiveColor, project.ClientColor));

        await RefusedAsync(() => env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(Color: "#2F7FD8 "), env.Token));
        await RefusedAsync(() => env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Color: "rosso"), env.Token));

        // Un campo assente resta com'è; la stringa vuota toglie il colore scelto.
        Assert.Equal("#2F7FD8", (await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(Name: "ACMS"), env.Token)).Color);
        Assert.Equal("#ABCDEF", (await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Name: "ACM_SITO"), env.Token)).Color);

        var derived = await env.Catalog.UpdateProjectAsync(project.Id, new ProjectPatch(Color: ""), env.Token);
        Assert.Equal(("", ProjectColors.Shade("#2F7FD8", 0)), (derived.Color, derived.EffectiveColor));

        var automatic = await env.Catalog.UpdateClientAsync(client.Id, new ClientPatch(Color: ""), env.Token);
        Assert.Equal(("", ProjectColors.AutomaticClient(client.Id)), (automatic.Color, automatic.EffectiveColor));
        var following = Assert.Single(await env.Catalog.ListProjectsAsync(null, true, env.Token));
        Assert.Equal((ProjectColors.AutomaticClient(client.Id), ProjectColors.Shade(ProjectColors.AutomaticClient(client.Id), 0)), (following.ClientColor, following.EffectiveColor));
    }

    [Fact]
    public async Task Project_colour_depends_only_on_its_position_among_the_client_projects()
    {
        var acme = await env.Catalog.AddClientAsync(new ClientDraft("ACM", Color: "#2F7FD8"), env.Token);
        var other = await env.Catalog.AddClientAsync(new ClientDraft("BRV"), env.Token);
        var first = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_A", acme.Id), env.Token);
        await env.Catalog.AddProjectAsync(new ProjectDraft("BRV_A", other.Id), env.Token);
        var second = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_B", acme.Id), env.Token);
        var third = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_C", acme.Id), env.Token);
        Assert.Equal(
            [ProjectColors.Shade("#2F7FD8", 0), ProjectColors.Shade("#2F7FD8", 1), ProjectColors.Shade("#2F7FD8", 2)],
            new[] { first, second, third }.Select(project => project.EffectiveColor));

        // Un progetto nuovo e un progetto archiviato non spostano i colori degli altri.
        var fourth = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_D", acme.Id), env.Token);
        await env.Catalog.ArchiveProjectAsync(first.Id, true, env.Token);

        var all = (await env.Catalog.ListProjectsAsync(acme.Id, true, env.Token)).ToDictionary(project => project.Id, project => project.EffectiveColor);
        Assert.Equal(first.EffectiveColor, all[first.Id]);
        Assert.Equal(second.EffectiveColor, all[second.Id]);
        Assert.Equal(third.EffectiveColor, all[third.Id]);
        Assert.Equal(ProjectColors.Shade("#2F7FD8", 3), all[fourth.Id]);
        var active = await env.Catalog.ListProjectsAsync(acme.Id, false, env.Token);
        Assert.Equal([second.EffectiveColor, third.EffectiveColor, fourth.EffectiveColor], active.Select(project => project.EffectiveColor));

        // Senza cliente: il colore proprio se c'è, altrimenti il grigio neutro.
        var orphan = await env.Catalog.AddProjectAsync(new ProjectDraft("MISC"), env.Token);
        Assert.Equal((ProjectColors.NeutralGrey, ProjectColors.NeutralGrey), (orphan.EffectiveColor, orphan.ClientColor));
        var coloured = await env.Catalog.UpdateProjectAsync(orphan.Id, new ProjectPatch(Color: "#00AA00"), env.Token);
        Assert.Equal("#00AA00", coloured.EffectiveColor);
    }

    [Fact]
    public async Task Colour_fields_are_serialized_for_the_page_and_the_mcp()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ACM", Color: "#2F7FD8"), env.Token);
        var project = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_WEB", client.Id), env.Token);

        var clientJson = JsonSerializer.Serialize(client, JsonSerializerOptions.Web);
        var projectJson = JsonSerializer.Serialize(project, JsonSerializerOptions.Web);

        Assert.Contains("\"color\":\"#2F7FD8\"", clientJson);
        Assert.Contains("\"effectiveColor\":\"#2F7FD8\"", clientJson);
        Assert.Contains("\"color\":\"\"", projectJson);
        Assert.Contains($"\"effectiveColor\":\"{ProjectColors.Shade("#2F7FD8", 0)}\"", projectJson);
        Assert.Contains("\"clientColor\":\"#2F7FD8\"", projectJson);
        Assert.DoesNotContain("clientOwnColor", projectJson);
        Assert.DoesNotContain("colorPosition", projectJson);
    }

    [Fact]
    public async Task Export_preview_shows_the_effective_colours()
    {
        var client = await env.Catalog.AddClientAsync(new ClientDraft("ACM", Color: "#2F7FD8"), env.Token);
        var derived = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_A", client.Id), env.Token);
        var own = await env.Catalog.AddProjectAsync(new ProjectDraft("ACM_B", client.Id, Color: "#00AA00"), env.Token);
        await env.AddHourAsync(derived.Id, 9);
        await env.AddHourAsync(own.Id, 11);
        await env.AddHourAsync(null, 14);

        var preview = await env.Exports.PreviewAsync(new ExportRequest(), env.Token);

        var projects = preview.Clients.SelectMany(group => group.Projects).ToDictionary(project => project.ProjectId);
        Assert.Equal((derived.EffectiveColor, "#2F7FD8"), (projects[derived.Id].Color, projects[derived.Id].ClientColor));
        Assert.Equal(("#00AA00", "#2F7FD8"), (projects[own.Id].Color, projects[own.Id].ClientColor));
        Assert.Equal((ProjectColors.NeutralGrey, ProjectColors.NeutralGrey), (projects[0].Color, projects[0].ClientColor));
    }

    [Fact]
    public async Task Version_5_adds_the_client_colour_and_empties_the_project_colours_only()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oroclocco-v4-{Guid.NewGuid():N}.db");
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={path};Foreign Keys=True"))
            {
                await connection.OpenAsync(env.Token);
                await connection.ExecuteAsync(
                    Schema.CreateVersion1 + Schema.MigrateToVersion2 + Schema.MigrateToVersion3 + Schema.MigrateToVersion4 + "PRAGMA user_version = 4;");
                await connection.ExecuteAsync(
                    """
                    INSERT INTO clients (id, name, full_name, hourly_rate_cents, personal) VALUES (1, 'ACM', 'Acme Servizi', 5000, 1);
                    INSERT INTO projects (id, name, client_id, color, full_name, contact_person, hourly_rate_cents, billing_type, fixed_amount_cents) VALUES
                        (1, 'ACM_WEB', 1, '#FF0000', 'Gestionale', 'Anna', 7000, 'HOURLY', NULL),
                        (2, 'MISC', NULL, '#00ff00', '', '', NULL, 'FIXED', 100000);
                    """);
            }

            await new Database(path).InitializeAsync(env.Token);

            await using var upgraded = new SqliteConnection($"Data Source={path}");
            await upgraded.OpenAsync(env.Token);
            Assert.Equal(Schema.Version, await upgraded.ExecuteScalarAsync<int>("PRAGMA user_version"));
            Assert.Equal(
                ("ACM", "Acme Servizi", 5000L, 1L, ""),
                await upgraded.QuerySingleAsync<(string, string, long?, long, string)>("SELECT name, full_name, hourly_rate_cents, personal, color FROM clients"));
            var projects = (await upgraded.QueryAsync<(string, long?, string, string, long?, long?)>(
                "SELECT name, client_id, color, contact_person, hourly_rate_cents, fixed_amount_cents FROM projects ORDER BY id")).ToList();
            Assert.Equal([("ACM_WEB", 1L, "", "Anna", 7000L, null), ("MISC", null, "", "", null, 100000L)], projects);
            Assert.Equal(
                ["Gestionale:HOURLY", ":FIXED"],
                await upgraded.QueryAsync<string>("SELECT full_name || ':' || billing_type FROM projects ORDER BY id"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}
