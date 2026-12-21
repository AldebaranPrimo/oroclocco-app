// Strumenti MCP della pagina «Impostazioni» (orario di lavoro, lingua e Paese) e delle festività del Paese scelto, che il
// calendario mostra sui giorni. Traducono i parametri e chiamano WorkScheduleService, SettingsService e HolidayService, dove
// stanno le regole; lingua e Paese restituiscono gli stessi dati di GET /api/settings. Nomi e descrizioni in inglese.

using System.ComponentModel;
using ModelContextProtocol.Server;
using Oroclocco.Domain;

namespace Oroclocco.Mcp;

/// <summary>Orario di lavoro, lingua, Paese e festività, esposti ai client MCP.</summary>
[McpServerToolType]
public sealed class WorkScheduleTools(WorkScheduleService schedule, HolidayService holidays, SettingsService settings)
{
    private const string QuarterTime = "HH:MM time on the quarter hour (:00, :15, :30, :45), in the user's time zone.";

    [McpServerTool(Name = "get_work_schedule")]
    [Description("Working hours of the user: start and end of the day, break (null if there is none) and working days (1 Monday, 7 Sunday). The calendar shows these hours as working hours and darkens the others.")]
    public Task<WorkSchedule> Get(CancellationToken cancellationToken = default) => schedule.GetAsync(cancellationToken);

    [McpServerTool(Name = "update_work_schedule")]
    [Description("Changes the working hours: omitted fields stay as they are. The break lies within the day and has start and end together.")]
    public Task<WorkSchedule> Update(
        [Description("Start of the day. " + QuarterTime)] string? start = null,
        [Description("End of the day. " + QuarterTime)] string? end = null,
        [Description("Start of the break. " + QuarterTime)] string? breakStart = null,
        [Description("End of the break. " + QuarterTime)] string? breakEnd = null,
        [Description("true to remove the break: takes precedence over its times.")] bool removeBreak = false,
        [Description("Working days, at least one: 1 Monday … 7 Sunday.")] int[]? days = null,
        CancellationToken cancellationToken = default) =>
        schedule.UpdateAsync(new WorkSchedulePatch(start, end, breakStart, breakEnd, removeBreak, days), cancellationToken);

    [McpServerTool(Name = "get_settings")]
    [Description("Settings of the installation, as on the «Settings» page: language of the texts (language), country whose public holidays the calendar shows (country, ISO 3166-1 alpha-2 code, null for none), time zone of the service (timeZone, IANA name), and the available choices: languages (code and name in the language itself) and countries (code and name in the chosen language).")]
    public Task<SettingsView> GetSettings(CancellationToken cancellationToken = default) => settings.GetAsync(cancellationToken);

    [McpServerTool(Name = "update_settings")]
    [Description("Changes language and country in a single write: omitted fields stay as they are; an unknown code is refused and nothing changes. Returns the same data as get_settings, with the country names in the new language. The language changes the texts of the pages, of the Excel files and of the tool replies; the country changes the holidays.")]
    public Task<SettingsView> UpdateSettings(
        [Description("Language code, one of the codes in languages of get_settings (for example en or it).")] string? language = null,
        [Description("Country code, one of the codes in countries of get_settings (for example IT), or " + SettingsService.NoCountry + " for no holidays.")] string? country = null,
        CancellationToken cancellationToken = default) =>
        settings.UpdateAsync(new SettingsPatch(language, country), cancellationToken);

    [McpServerTool(Name = "list_holidays")]
    [Description("Public holidays of the country chosen in the settings (get_settings) between two dates inclusive, in order: date and short name in the chosen language (for example «Christmas Day»); several holidays can fall on the same day. They are the ones the calendar shows with their name on a distinct background; local holidays (for example a city's patron saint) are not included. Empty list if no country is set.")]
    public Task<IReadOnlyList<Holiday>> Holidays(
        [Description("First date, " + McpDescriptions.Date + ".")] string from,
        [Description("Last date included, " + McpDescriptions.Date + ".")] string to,
        CancellationToken cancellationToken = default) =>
        holidays.BetweenAsync(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to), cancellationToken);
}
