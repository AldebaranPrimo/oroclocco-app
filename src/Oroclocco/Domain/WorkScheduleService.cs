// Orario di lavoro dell'utente: inizio e fine della giornata, pausa facoltativa e giorni lavorativi. Il calendario lo usa
// per la vista «solo ore lavorative» e per scurire le ore non lavorative; si legge e si cambia dalla pagina «Impostazioni»
// e dall'MCP, con le stesse regole, che stanno qui. Gli orari sono HH:MM nel fuso dell'utente, a quarti d'ora come gli
// orari delle voci.

using System.Globalization;
using Dapper;
using Microsoft.Extensions.Localization;
using Oroclocco.Data;
using Oroclocco.Localization;

namespace Oroclocco.Domain;

/// <summary>
/// Orario di lavoro. Start ed End delimitano la giornata; BreakStart e BreakEnd la pausa, entrambi null se non c'è.
/// Days sono i giorni lavorativi come numeri ISO, dal lunedì (1) alla domenica (7), in ordine.
/// </summary>
public sealed record WorkSchedule(string Start, string End, string? BreakStart, string? BreakEnd, IReadOnlyList<int> Days);

/// <summary>Modifica dell'orario: un campo null resta com'è; RemoveBreak toglie la pausa e prevale sui suoi orari.</summary>
public sealed record WorkSchedulePatch(
    string? Start = null, string? End = null, string? BreakStart = null, string? BreakEnd = null, bool RemoveBreak = false, IReadOnlyList<int>? Days = null);

/// <summary>Legge e modifica l'orario di lavoro, che sta in una sola riga del database. I messaggi seguono la lingua scelta.</summary>
public sealed class WorkScheduleService(Database database, IStringLocalizer<Texts> texts)
{
    /// <summary>L'orario di lavoro attuale.</summary>
    public async Task<WorkSchedule> GetAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var row = await connection.QuerySingleAsync<Row>(new CommandDefinition(
            "SELECT start_time, end_time, break_start, break_end, days FROM work_schedule WHERE id = 1", cancellationToken: cancellationToken));
        return new WorkSchedule(row.StartTime, row.EndTime, row.BreakStart, row.BreakEnd, ParseDays(row.Days));
    }

    /// <summary>
    /// Cambia l'orario e restituisce quello nuovo. La pausa si indica con inizio e fine insieme, oppure solo l'uno o l'altro
    /// se ce n'è già una; deve stare dentro la giornata.
    /// </summary>
    public async Task<WorkSchedule> UpdateAsync(WorkSchedulePatch patch, CancellationToken cancellationToken)
    {
        var current = await GetAsync(cancellationToken);
        var start = patch.Start is null ? current.Start : RequireQuarter(patch.Start, "Schedule_Start");
        var end = patch.End is null ? current.End : RequireQuarter(patch.End, "Schedule_End");
        var breakStart = patch.RemoveBreak ? null : patch.BreakStart is null ? current.BreakStart : RequireQuarter(patch.BreakStart, "Schedule_BreakStart");
        var breakEnd = patch.RemoveBreak ? null : patch.BreakEnd is null ? current.BreakEnd : RequireQuarter(patch.BreakEnd, "Schedule_BreakEnd");
        var days = patch.Days is null ? current.Days : RequireDays(patch.Days);

        // Gli orari HH:MM a due cifre si confrontano come testo.
        if (string.CompareOrdinal(start, end) >= 0)
        {
            throw new DomainRuleException(texts["Schedule_StartBeforeEnd"]);
        }

        if ((breakStart is null) != (breakEnd is null))
        {
            throw new DomainRuleException(texts["Schedule_BreakIncomplete"]);
        }

        if (breakStart is not null && breakEnd is not null
            && (string.CompareOrdinal(breakStart, breakEnd) >= 0 || string.CompareOrdinal(breakStart, start) <= 0 || string.CompareOrdinal(breakEnd, end) >= 0))
        {
            throw new DomainRuleException(texts["Schedule_BreakOutside"]);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE work_schedule
            SET start_time = @Start, end_time = @End, break_start = @BreakStart, break_end = @BreakEnd, days = @Days
            WHERE id = 1
            """,
            new { Start = start, End = end, BreakStart = breakStart, BreakEnd = breakEnd, Days = string.Join(',', days) },
            cancellationToken: cancellationToken));
        return new WorkSchedule(start, end, breakStart, breakEnd, days);
    }

    // messageKey è la chiave del messaggio d'errore in Texts, una per campo, con l'orario sbagliato come {0}.
    private string RequireQuarter(string text, string messageKey)
    {
        if (!TimeOnly.TryParseExact(text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || time.Minute % 15 != 0)
        {
            throw new DomainRuleException(texts[messageKey, text]);
        }

        return time.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private List<int> RequireDays(IReadOnlyList<int> days)
    {
        if (days.Count == 0 || days.Any(day => day is < 1 or > 7))
        {
            throw new DomainRuleException(texts["Schedule_Days"]);
        }

        return days.Distinct().Order().ToList();
    }

    private static List<int> ParseDays(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(day => int.Parse(day, CultureInfo.InvariantCulture)).ToList();

    private sealed class Row
    {
        public string StartTime { get; set; } = "";
        public string EndTime { get; set; } = "";
        public string? BreakStart { get; set; }
        public string? BreakEnd { get; set; }
        public string Days { get; set; } = "";
    }
}
