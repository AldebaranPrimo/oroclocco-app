// Festività nazionali per Paese, calcolate per qualunque anno da regole scritte in un file JSON per Paese (Holidays/IT.json),
// compreso nel programma e controllato all'avvio: un file sbagliato ferma il servizio con un messaggio che nomina il file e
// la regola. Tre tipi di regola: giorno fisso, giorni dalla Pasqua gregoriana, n-esimo giorno della settimana di un mese
// (anche l'ultimo); ognuna può valere da un anno, fino a un anno o solo in certi anni, e può spostarsi al lunedì se cade di
// sabato o di domenica, come nel Regno Unito. Formato e limiti (Pasqua ortodossa, feste regionali) in docs/festivita-paesi.md.
// Per l'Italia (IT.json) le fonti, consultate il 2026-12-10, sono la legge 27 maggio 1949, n. 260, con le modifiche
// successive, per l'elenco in vigore dal 2001, e la legge 8 ottobre 2025, n. 151, per il 4 ottobre (San Francesco d'Assisi,
// patrono d'Italia), festivo dal 2026; le feste del santo patrono di una città sono locali e restano fuori.

using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Localization;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>Un giorno festivo: data e nome breve, quello che il calendario scrive sul giorno («Immacolata»).</summary>
public sealed record Holiday(DateOnly Date, string Name);

/// <summary>Un file delle festività non valido: il messaggio nomina il file e la regola, nella lingua dei testi.</summary>
public sealed class HolidayFileException(string message) : Exception(message);

/// <summary>Regole delle festività di tutti i Paesi disponibili; non legge il database e non cambia dopo il caricamento.</summary>
public sealed class HolidayCalendar
{
    private const string ResourcePrefix = "Oroclocco.Holidays.";
    private const string FileExtension = ".json";

    // Un nome di campo sbagliato («fromyear») è un errore, non un campo ignorato in silenzio.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly Dictionary<string, CountryFile> countries;
    private readonly IStringLocalizer<Texts> texts;

    private HolidayCalendar(Dictionary<string, CountryFile> countries, IStringLocalizer<Texts> texts)
    {
        this.countries = countries;
        this.texts = texts;
        CountryCodes = countries.Keys.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Codici dei Paesi che hanno un file, in ordine alfabetico («IT»).</summary>
    public IReadOnlyList<string> CountryCodes { get; }

    /// <summary>Carica e controlla i file compresi nel programma. Lancia <see cref="HolidayFileException"/> al primo errore.</summary>
    public static HolidayCalendar LoadEmbedded(IStringLocalizer<Texts> texts)
    {
        var assembly = typeof(HolidayCalendar).Assembly;
        var files = new List<(string FileName, string Json)>();
        foreach (var resource in assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal) && name.EndsWith(FileExtension, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            files.Add((resource[ResourcePrefix.Length..], reader.ReadToEnd()));
        }

        return Load(files, texts);
    }

    /// <summary>
    /// Carica e controlla i file indicati, come nome del file («IT.json») e testo JSON; serve anche alle prove. Lancia
    /// <see cref="HolidayFileException"/> al primo errore.
    /// </summary>
    public static HolidayCalendar Load(IEnumerable<(string FileName, string Json)> files, IStringLocalizer<Texts> texts)
    {
        var countries = new Dictionary<string, CountryFile>(StringComparer.Ordinal);
        foreach (var (fileName, json) in files)
        {
            var country = Parse(fileName, json, texts);
            countries[country.Country!] = country;
        }

        return new HolidayCalendar(countries, texts);
    }

    /// <summary>Nome del Paese nella lingua indicata o, se il file non lo ha, nella lingua del Paese.</summary>
    public string CountryName(string code, string language)
    {
        var country = countries[code];
        return NameIn(country.Name!, language, country.Language!);
    }

    /// <summary>
    /// Le festività del Paese fra due date comprese, in ordine di data e, nello stesso giorno, nell'ordine del file; più feste
    /// nello stesso giorno ci sono tutte. Nomi nella lingua indicata, o in quella del Paese se manca. Nessuna festività con
    /// Paese null o senza file. Rifiuta un periodo con la fine prima dell'inizio.
    /// </summary>
    public IReadOnlyList<Holiday> Between(string? country, string language, DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw new DomainRuleException(texts["Holidays_EndBeforeStart"]);
        }

        if (country is null || !countries.TryGetValue(country, out var file))
        {
            return [];
        }

        // Si parte dall'anno prima: una festa di fine dicembre spostata al lunedì può cadere nell'anno dopo. Gli anni estremi
        // restano fuori, perché gli spostamenti uscirebbero dalle date che .NET sa rappresentare.
        var holidays = new List<Holiday>();
        for (var year = Math.Max(2, from.Year - 1); year <= Math.Min(9998, to.Year); year++)
        {
            holidays.AddRange(InYear(file, year, language).Where(holiday => holiday.Date >= from && holiday.Date <= to));
        }

        return holidays;
    }

    /// <summary>
    /// Domenica di Pasqua nel calendario gregoriano, con il metodo detto «anonimo» (Meeus, Jones, Butcher): la prima
    /// domenica dopo il plenilunio che segue l'equinozio di primavera fissato al 21 marzo. Cade fra il 22 marzo e il 25 aprile.
    /// </summary>
    public static DateOnly EasterSunday(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }

    // Le feste di un anno, con gli spostamenti al lunedì già fatti, in ordine di data. Una festa spostata va al primo giorno
    // dal lunedì al venerdì che non è già festivo: nel Regno Unito, con Natale di sabato e Santo Stefano di domenica, il
    // 27 e il 28 dicembre.
    private static List<Holiday> InYear(CountryFile country, int year, string language)
    {
        var dates = country.Holidays!
            .Select((rule, order) => (Rule: rule, Order: order, Date: DateIn(rule, year)))
            .Where(item => item.Date is not null)
            .Select(item => (item.Rule, item.Order, Date: item.Date!.Value))
            .OrderBy(item => item.Date)
            .ThenBy(item => item.Order)
            .ToList();

        var taken = dates.Where(item => !Moves(item.Rule, item.Date)).Select(item => item.Date).ToHashSet();
        var holidays = new List<(DateOnly Date, int Order, string Name)>();
        foreach (var (rule, order, date) in dates)
        {
            var observed = date;
            if (Moves(rule, date))
            {
                observed = date.AddDays(date.DayOfWeek == DayOfWeek.Saturday ? 2 : 1);
                while (taken.Contains(observed) || IsWeekend(observed))
                {
                    observed = observed.AddDays(1);
                }

                taken.Add(observed);
            }

            holidays.Add((observed, order, NameIn(rule.Name!, language, country.Language!)));
        }

        return holidays.OrderBy(item => item.Date).ThenBy(item => item.Order).Select(item => new Holiday(item.Date, item.Name)).ToList();
    }

    private static bool Moves(HolidayRule rule, DateOnly date) => rule.MoveToMonday && IsWeekend(date);

    private static bool IsWeekend(DateOnly date) => date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    // La data della regola in un anno, null se la regola non vale quell'anno o se la data non esiste (29 febbraio, quinto lunedì).
    private static DateOnly? DateIn(HolidayRule rule, int year)
    {
        var applies = rule.Years is not null
            ? rule.Years.Contains(year)
            : year >= (rule.FromYear ?? int.MinValue) && year <= (rule.UntilYear ?? int.MaxValue);
        if (!applies)
        {
            return null;
        }

        switch (rule.Type)
        {
            case "fixed":
                return rule.Day!.Value <= DateTime.DaysInMonth(year, rule.Month!.Value) ? new DateOnly(year, rule.Month.Value, rule.Day.Value) : null;
            case "easter":
                return EasterSunday(year).AddDays(rule.Offset!.Value);
            default:
                var weekday = (DayOfWeek)(rule.Weekday!.Value % 7);
                if (rule.N == -1)
                {
                    var last = new DateOnly(year, rule.Month!.Value, DateTime.DaysInMonth(year, rule.Month.Value));
                    return last.AddDays(-(((int)last.DayOfWeek - (int)weekday + 7) % 7));
                }

                var first = new DateOnly(year, rule.Month!.Value, 1);
                var date = first.AddDays(((int)weekday - (int)first.DayOfWeek + 7) % 7 + 7 * (rule.N!.Value - 1));
                return date.Month == rule.Month.Value ? date : null;
        }
    }

    private static string NameIn(Dictionary<string, string> names, string language, string countryLanguage) =>
        names.TryGetValue(language, out var name) ? name : names[countryLanguage];

    private static CountryFile Parse(string fileName, string json, IStringLocalizer<Texts> texts)
    {
        string Invalid(string detail) => texts["HolidayFile_Invalid", fileName, detail];

        CountryFile? country;
        try
        {
            country = JsonSerializer.Deserialize<CountryFile>(json, JsonOptions);
        }
        catch (JsonException error)
        {
            throw new HolidayFileException(Invalid(texts["HolidayFile_NotJson", error.Message]));
        }

        var expectedCode = Path.GetFileNameWithoutExtension(fileName);
        if (country is null || country.Country != expectedCode || expectedCode.Length != 2 || !expectedCode.All(char.IsAsciiLetterUpper))
        {
            throw new HolidayFileException(Invalid(texts["HolidayFile_Country", expectedCode]));
        }

        if (string.IsNullOrWhiteSpace(country.Language))
        {
            throw new HolidayFileException(Invalid(texts["HolidayFile_Language"]));
        }

        if (country.Name is null || !country.Name.ContainsKey(country.Language))
        {
            throw new HolidayFileException(Invalid(texts["HolidayFile_CountryName", country.Language]));
        }

        if (country.Holidays is null || country.Holidays.Count == 0)
        {
            throw new HolidayFileException(Invalid(texts["HolidayFile_NoHolidays"]));
        }

        for (var index = 0; index < country.Holidays.Count; index++)
        {
            var problem = RuleProblem(country.Holidays[index], country.Language, texts);
            if (problem is not null)
            {
                throw new HolidayFileException(Invalid(texts["HolidayFile_Rule", index + 1, problem]));
            }
        }

        return country;
    }

    // Il primo errore di una regola, null se è valida. Ogni tipo ha i suoi campi: uno di un altro tipo è un errore.
    private static string? RuleProblem(HolidayRule? rule, string language, IStringLocalizer<Texts> texts)
    {
        if (rule is null || rule.Type is not ("fixed" or "easter" or "weekday"))
        {
            return texts["HolidayRule_Type"];
        }

        if (rule.Name is null || !rule.Name.ContainsKey(language))
        {
            return texts["HolidayRule_Name", language];
        }

        (string Field, int? Value)[] unused = rule.Type switch
        {
            "fixed" => [("offset", rule.Offset), ("weekday", rule.Weekday), ("n", rule.N)],
            "easter" => [("month", rule.Month), ("day", rule.Day), ("weekday", rule.Weekday), ("n", rule.N)],
            _ => [("day", rule.Day), ("offset", rule.Offset)],
        };
        var field = unused.FirstOrDefault(item => item.Value is not null).Field;
        if (field is not null)
        {
            return texts["HolidayRule_Field", field, rule.Type];
        }

        if (rule.Type != "easter" && rule.Month is not (>= 1 and <= 12))
        {
            return texts["HolidayRule_Month"];
        }

        // Il 29 febbraio è ammesso (2000 è bisestile): negli anni in cui non esiste la festa si salta.
        if (rule.Type == "fixed" && (rule.Day is null || rule.Day < 1 || rule.Day > DateTime.DaysInMonth(2000, rule.Month!.Value)))
        {
            return texts["HolidayRule_Day", rule.Month!.Value];
        }

        if (rule.Type == "easter" && rule.Offset is null)
        {
            return texts["HolidayRule_Offset"];
        }

        if (rule.Type == "weekday" && rule.Weekday is not (>= 1 and <= 7))
        {
            return texts["HolidayRule_Weekday"];
        }

        if (rule.Type == "weekday" && rule.N is not (-1 or (>= 1 and <= 5)))
        {
            return texts["HolidayRule_Nth"];
        }

        if (rule.Years is not null && (rule.Years.Count == 0 || rule.FromYear is not null || rule.UntilYear is not null))
        {
            return texts["HolidayRule_Years"];
        }

        if (rule.FromYear > rule.UntilYear)
        {
            return texts["HolidayRule_YearRange"];
        }

        return null;
    }

    // Forma del file JSON di un Paese; i campi sono descritti in docs/festivita-paesi.md.
    private sealed class CountryFile
    {
        public string? Country { get; set; }

        public string? Language { get; set; }

        public Dictionary<string, string>? Name { get; set; }

        public List<string>? Sources { get; set; }

        public List<HolidayRule>? Holidays { get; set; }
    }

    // Una regola: Type è «fixed», «easter» o «weekday»; Weekday va da 1 (lunedì) a 7 (domenica), N da 1 a 5 o -1 (l'ultimo).
    private sealed class HolidayRule
    {
        public string? Type { get; set; }

        public Dictionary<string, string>? Name { get; set; }

        public int? Month { get; set; }

        public int? Day { get; set; }

        public int? Offset { get; set; }

        public int? Weekday { get; set; }

        public int? N { get; set; }

        public int? FromYear { get; set; }

        public int? UntilYear { get; set; }

        public List<int>? Years { get; set; }

        public bool MoveToMonday { get; set; }
    }
}
