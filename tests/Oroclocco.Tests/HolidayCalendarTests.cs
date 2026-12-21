// Prove delle festività per Paese: data di Pasqua su anni noti, festività italiane identiche a quelle di prima (2025-2027,
// 4 ottobre solo dal 2026), nomi nella lingua scelta, più feste nello stesso giorno, un Paese di prova come il Regno Unito
// con gli spostamenti al lunedì, feste che valgono fino a un anno o in un solo anno, 29 febbraio saltato negli anni non
// bisestili e file non validi rifiutati con il nome del file e della regola.

using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

public sealed class HolidayCalendarTests
{
    // Paese di prova sul modello del Regno Unito: sostituzioni al lunedì, regole sui giorni della settimana, festa di un anno.
    private const string UnitedKingdomLike = """
        {
          "country": "GB",
          "language": "en",
          "name": { "en": "United Kingdom" },
          "holidays": [
            { "type": "fixed", "month": 1, "day": 1, "moveToMonday": true, "name": { "en": "New Year's Day" } },
            { "type": "easter", "offset": -2, "name": { "en": "Good Friday" } },
            { "type": "easter", "offset": 1, "name": { "en": "Easter Monday" } },
            { "type": "weekday", "month": 5, "weekday": 1, "n": 1, "name": { "en": "Early May bank holiday" } },
            { "type": "fixed", "month": 5, "day": 8, "years": [2023], "name": { "en": "Coronation bank holiday" } },
            { "type": "weekday", "month": 5, "weekday": 1, "n": -1, "name": { "en": "Spring bank holiday" } },
            { "type": "fixed", "month": 12, "day": 25, "moveToMonday": true, "name": { "en": "Christmas Day" } },
            { "type": "fixed", "month": 12, "day": 26, "moveToMonday": true, "name": { "en": "Boxing Day" } }
          ]
        }
        """;

    private static readonly HolidayCalendar Embedded = HolidayCalendar.LoadEmbedded(TestEnvironment.Localizer<Texts>());

    [Theory]
    [InlineData(2023, "2023-04-09")]
    [InlineData(2024, "2024-03-31")]
    [InlineData(2025, "2025-04-20")]
    [InlineData(2026, "2026-04-05")]
    [InlineData(2027, "2027-03-28")]
    [InlineData(2000, "2000-04-23")]
    [InlineData(2038, "2038-04-25")] // la più tardiva possibile
    [InlineData(2285, "2285-03-22")] // la più anticipata possibile
    public void Computes_easter_sunday(int year, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), HolidayCalendar.EasterSunday(year));
    }

    [Fact]
    public void Gives_italy_the_same_holidays_as_before_from_2025_to_2027()
    {
        var holidays = Embedded.Between("IT", "it", new DateOnly(2025, 1, 1), new DateOnly(2027, 12, 31));

        Assert.Equal(
            [
                "2025-01-01 Capodanno", "2025-01-06 Epifania", "2025-04-20 Pasqua", "2025-04-21 Pasquetta",
                "2025-04-25 Liberazione", "2025-05-01 Festa del Lavoro", "2025-06-02 Festa della Repubblica",
                "2025-08-15 Ferragosto", "2025-11-01 Ognissanti", "2025-12-08 Immacolata",
                "2025-12-25 Natale", "2025-12-26 Santo Stefano",
                "2026-01-01 Capodanno", "2026-01-06 Epifania", "2026-04-05 Pasqua", "2026-04-06 Pasquetta",
                "2026-04-25 Liberazione", "2026-05-01 Festa del Lavoro", "2026-06-02 Festa della Repubblica",
                "2026-08-15 Ferragosto", "2026-10-04 San Francesco", "2026-11-01 Ognissanti", "2026-12-08 Immacolata",
                "2026-12-25 Natale", "2026-12-26 Santo Stefano",
                "2027-01-01 Capodanno", "2027-01-06 Epifania", "2027-03-28 Pasqua", "2027-03-29 Pasquetta",
                "2027-04-25 Liberazione", "2027-05-01 Festa del Lavoro", "2027-06-02 Festa della Repubblica",
                "2027-08-15 Ferragosto", "2027-10-04 San Francesco", "2027-11-01 Ognissanti", "2027-12-08 Immacolata",
                "2027-12-25 Natale", "2027-12-26 Santo Stefano",
            ],
            holidays.Select(holiday => $"{holiday.Date:yyyy-MM-dd} {holiday.Name}"));
    }

    [Fact]
    public void Keeps_both_ends_of_a_period_across_two_years()
    {
        var holidays = Embedded.Between("IT", "it", new DateOnly(2026, 12, 26), new DateOnly(2027, 1, 6));

        Assert.Equal(["Santo Stefano", "Capodanno", "Epifania"], holidays.Select(holiday => holiday.Name));
    }

    [Fact]
    public void Names_the_holidays_in_the_chosen_language_or_in_the_language_of_the_country()
    {
        var day = new DateOnly(2026, 12, 8);

        Assert.Equal("Immaculate Conception", Assert.Single(Embedded.Between("IT", "en", day, day)).Name);
        Assert.Equal("Immacolata", Assert.Single(Embedded.Between("IT", "de", day, day)).Name);
        Assert.Equal(("Italia", "Italy"), (Embedded.CountryName("IT", "it"), Embedded.CountryName("IT", "en")));
    }

    [Fact]
    public void Returns_every_holiday_of_the_same_day()
    {
        // Nel 2011 Pasqua cadde il 24 aprile: Pasquetta e Liberazione nello stesso giorno, nell'ordine del file.
        var day = new DateOnly(2011, 4, 25);

        Assert.Equal(["Pasquetta", "Liberazione"], Embedded.Between("IT", "it", day, day).Select(holiday => holiday.Name));
    }

    [Fact]
    public void Returns_nothing_without_a_country_or_for_a_country_without_a_file()
    {
        Assert.Empty(Embedded.Between(null, "it", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        Assert.Empty(Embedded.Between("FR", "it", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact]
    public void Refuses_a_period_that_ends_before_it_starts()
    {
        var error = Assert.Throws<DomainRuleException>(() => Embedded.Between("IT", "it", new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 8)));

        Assert.Equal("La data finale non può precedere quella iniziale.", error.Message);
    }

    [Fact]
    public void Moves_weekend_holidays_to_the_first_free_weekday()
    {
        var calendar = Load(("GB.json", UnitedKingdomLike));

        // 2027: Natale di sabato e Santo Stefano di domenica diventano lunedì 27 e martedì 28; Capodanno 2028 di sabato, lunedì 3.
        Assert.Equal(
            ["2027-12-27 Christmas Day", "2027-12-28 Boxing Day", "2028-01-03 New Year's Day"],
            Format(calendar.Between("GB", "en", new DateOnly(2027, 12, 20), new DateOnly(2028, 1, 5))));

        // 2022: Natale di domenica, Santo Stefano di lunedì resta dov'è, quindi Natale va al martedì.
        Assert.Equal(
            ["2022-12-26 Boxing Day", "2022-12-27 Christmas Day"],
            Format(calendar.Between("GB", "en", new DateOnly(2022, 12, 20), new DateOnly(2022, 12, 31))));
    }

    [Fact]
    public void Computes_easter_offsets_and_weekdays_of_a_month()
    {
        var calendar = Load(("GB.json", UnitedKingdomLike));

        Assert.Equal(
            ["2027-03-26 Good Friday", "2027-03-29 Easter Monday", "2027-05-03 Early May bank holiday", "2027-05-31 Spring bank holiday"],
            Format(calendar.Between("GB", "en", new DateOnly(2027, 3, 1), new DateOnly(2027, 6, 30))));
    }

    [Fact]
    public void Counts_a_holiday_only_in_its_years()
    {
        var calendar = Load(
            ("GB.json", UnitedKingdomLike),
            ("ZZ.json", Country("""
                { "type": "fixed", "month": 3, "day": 1, "untilYear": 2025, "name": { "it": "Soppressa" } },
                { "type": "fixed", "month": 10, "day": 4, "fromYear": 2026, "name": { "it": "Nuova" } }
                """)));

        Assert.Contains(calendar.Between("GB", "en", new DateOnly(2023, 5, 8), new DateOnly(2023, 5, 8)), holiday => holiday.Name == "Coronation bank holiday");
        Assert.DoesNotContain(calendar.Between("GB", "en", new DateOnly(2024, 5, 1), new DateOnly(2024, 5, 31)), holiday => holiday.Name == "Coronation bank holiday");
        Assert.Equal(["2025-03-01 Soppressa"], Format(calendar.Between("ZZ", "it", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31))));
        Assert.Equal(["2026-10-04 Nuova"], Format(calendar.Between("ZZ", "it", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31))));
    }

    [Fact]
    public void Skips_the_twenty_ninth_of_february_in_common_years()
    {
        var calendar = Load(("ZZ.json", Country("""{ "type": "fixed", "month": 2, "day": 29, "name": { "it": "Bisestile" } }""")));

        Assert.Equal(["2028-02-29 Bisestile"], Format(calendar.Between("ZZ", "it", new DateOnly(2027, 1, 1), new DateOnly(2028, 12, 31))));
    }

    [Theory]
    [InlineData("""{ "type": "fixed", "month": 4, "day": 31, "name": { "it": "x" } }""", "«day» deve essere un giorno che esiste nel mese 4")]
    [InlineData("""{ "type": "fixed", "month": 13, "day": 1, "name": { "it": "x" } }""", "«month» deve essere fra 1 e 12")]
    [InlineData("""{ "type": "fixed", "month": 1, "day": 1, "name": { "en": "x" } }""", "«name» deve contenere il nome nella lingua del Paese, «it»")]
    [InlineData("""{ "type": "yearly", "month": 1, "day": 1, "name": { "it": "x" } }""", "«type» deve essere")]
    [InlineData("""{ "type": "easter", "name": { "it": "x" } }""", "«offset» è obbligatorio")]
    [InlineData("""{ "type": "easter", "offset": 1, "day": 2, "name": { "it": "x" } }""", "«day» non si usa con il tipo «easter»")]
    [InlineData("""{ "type": "weekday", "month": 5, "weekday": 8, "n": 1, "name": { "it": "x" } }""", "«weekday» deve essere fra 1")]
    [InlineData("""{ "type": "weekday", "month": 5, "weekday": 1, "n": 0, "name": { "it": "x" } }""", "«n» deve essere da 1 a 5")]
    [InlineData("""{ "type": "fixed", "month": 1, "day": 1, "years": [2023], "fromYear": 2020, "name": { "it": "x" } }""", "«years» deve elencare")]
    [InlineData("""{ "type": "fixed", "month": 1, "day": 1, "fromYear": 2026, "untilYear": 2025, "name": { "it": "x" } }""", "«fromYear» non può venire dopo")]
    public void Refuses_an_invalid_rule_naming_the_file_and_the_rule(string rule, string expected)
    {
        var error = Assert.Throws<HolidayFileException>(() =>
            Load(("ZZ.json", Country("""{ "type": "fixed", "month": 1, "day": 1, "name": { "it": "Buona" } }, """ + rule))));

        Assert.StartsWith("File delle festività «ZZ.json» non valido: festività n. 2: ", error.Message);
        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("{ not json", "non è un JSON valido")]
    [InlineData("""{ "country": "XX", "language": "it", "name": { "it": "x" }, "holidays": [] }""", "«country» deve essere uguale al nome del file")]
    [InlineData("""{ "country": "ZZ", "name": { "it": "x" }, "holidays": [] }""", "«language» deve essere")]
    [InlineData("""{ "country": "ZZ", "language": "it", "name": { "en": "x" }, "holidays": [] }""", "«name» deve contenere il nome del Paese")]
    [InlineData("""{ "country": "ZZ", "language": "it", "name": { "it": "x" }, "holidays": [] }""", "«holidays» deve elencare")]
    [InlineData("""{ "country": "ZZ", "language": "it", "name": { "it": "x" }, "fromyear": 1, "holidays": [] }""", "non è un JSON valido")]
    public void Refuses_an_invalid_file_naming_the_file(string json, string expected)
    {
        var error = Assert.Throws<HolidayFileException>(() => Load(("ZZ.json", json)));

        Assert.StartsWith("File delle festività «ZZ.json» non valido: ", error.Message);
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void Ships_valid_files_including_italy()
    {
        Assert.Contains("IT", Embedded.CountryCodes);
    }

    private static HolidayCalendar Load(params (string FileName, string Json)[] files) =>
        HolidayCalendar.Load(files, TestEnvironment.Localizer<Texts>());

    // File di un Paese di prova «ZZ» in italiano, con le regole indicate.
    private static string Country(string holidays) =>
        $$"""{ "country": "ZZ", "language": "it", "name": { "it": "Prova" }, "holidays": [ {{holidays}} ] }""";

    private static IEnumerable<string> Format(IEnumerable<Holiday> holidays) =>
        holidays.Select(holiday => $"{holiday.Date:yyyy-MM-dd} {holiday.Name}");
}
