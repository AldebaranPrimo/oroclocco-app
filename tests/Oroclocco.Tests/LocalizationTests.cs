// Prove della localizzazione del servizio: ogni file di testi in Resources/ ha la traduzione per ogni lingua, con le stesse
// chiavi e gli stessi segnaposto {0}, {1}; ogni file è raggiungibile dalla sua classe segnaposto in Localization/; la lingua
// salvata cambia solo la cultura dei testi della richiesta, mentre quella dei formati resta invariante.

using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

public sealed partial class LocalizationTests
{
    [Fact]
    public void Runs_the_tests_with_italian_texts_and_invariant_formats()
    {
        Assert.Equal(("it-IT", ""), (CultureInfo.CurrentUICulture.Name, CultureInfo.CurrentCulture.Name));
    }

    [Fact]
    public void Translates_every_resource_file_with_the_same_keys_and_placeholders()
    {
        var neutralFiles = Directory.GetFiles(ResourcesDirectory(), "*.resx").Where(path => !IsTranslation(path)).ToList();
        Assert.NotEmpty(neutralFiles);

        foreach (var neutral in neutralFiles)
        {
            var baseName = Path.GetFileNameWithoutExtension(neutral);
            var english = Read(neutral);
            foreach (var language in Languages.All.Where(item => item.Code != Languages.DefaultCode))
            {
                var path = Path.Combine(ResourcesDirectory(), $"{baseName}.{language.Code}.resx");
                Assert.True(File.Exists(path), $"Manca la traduzione {Path.GetFileName(path)}");
                var translated = Read(path);

                Assert.Equal(english.Keys.Order(StringComparer.Ordinal), translated.Keys.Order(StringComparer.Ordinal));
                foreach (var (key, value) in english)
                {
                    Assert.True(
                        Placeholders(value).SetEquals(Placeholders(translated[key])),
                        $"{Path.GetFileName(path)}, chiave {key}: segnaposto diversi da quelli del file inglese");
                }
            }
        }
    }

    [Fact]
    public void Finds_every_resource_file_through_its_marker_class_in_every_language()
    {
        var assembly = typeof(Texts).Assembly;
        foreach (var neutral in Directory.GetFiles(ResourcesDirectory(), "*.resx").Where(path => !IsTranslation(path)))
        {
            var baseName = Path.GetFileNameWithoutExtension(neutral);
            var marker = assembly.GetType($"Oroclocco.Localization.{baseName}");
            Assert.True(marker is not null, $"Manca la classe segnaposto Oroclocco.Localization.{baseName}");

            var localizer = (IStringLocalizer)Activator.CreateInstance(
                typeof(StringLocalizer<>).MakeGenericType(marker),
                new ResourceManagerStringLocalizerFactory(
                    Options.Create(new LocalizationOptions { ResourcesPath = Localizers.ResourcesPath }), NullLoggerFactory.Instance))!;
            var key = Read(neutral).Keys.First();
            foreach (var language in Languages.All)
            {
                var previous = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = language.Culture;
                try
                {
                    Assert.False(localizer[key].ResourceNotFound, $"{baseName}: chiave {key} non trovata in {language.CultureName}");
                }
                finally
                {
                    CultureInfo.CurrentUICulture = previous;
                }
            }
        }
    }

    [Theory]
    [InlineData("it", "it-IT")]
    [InlineData("en", "en-GB")]
    public async Task Sets_only_the_text_culture_of_a_request_from_the_stored_language(string language, string expected)
    {
        var env = new TestEnvironment();
        await env.InitializeAsync();
        try
        {
            await env.Settings.UpdateAsync(new SettingsPatch(Language: language), env.Token);
            var services = new ServiceCollection().AddSingleton(env.Settings).BuildServiceProvider();
            var context = new DefaultHttpContext { RequestServices = services };
            context.Request.Headers.AcceptLanguage = "fr-FR";

            (string Ui, string Format) seen = default;
            var middleware = new RequestLocalizationMiddleware(
                _ =>
                {
                    seen = (CultureInfo.CurrentUICulture.Name, CultureInfo.CurrentCulture.Name);
                    return Task.CompletedTask;
                },
                Options.Create(StoredLanguageCultureProvider.CreateOptions()),
                NullLoggerFactory.Instance);
            await middleware.Invoke(context);

            Assert.Equal((expected, ""), seen);
        }
        finally
        {
            await env.DisposeAsync();
        }
    }

    private static bool IsTranslation(string path) => Path.GetFileNameWithoutExtension(path).Contains('.');

    private static Dictionary<string, string> Read(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string?)data.Element("value") ?? "");

    private static HashSet<string> Placeholders(string text) =>
        PlaceholderPattern().Matches(text).Select(match => match.Groups[1].Value).ToHashSet();

    // La cartella Resources del servizio, cercata risalendo dalla cartella delle prove fino alla radice del repository.
    private static string ResourcesDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Oroclocco.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "src", "Oroclocco", "Resources");
    }

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex PlaceholderPattern();
}
