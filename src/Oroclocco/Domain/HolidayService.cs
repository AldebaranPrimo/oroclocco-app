// Festività dell'installazione: quelle del Paese scelto nelle impostazioni, con i nomi nella lingua scelta. Il calendario le
// mostra sui giorni (/api/holidays) e l'MCP le elenca; nessun Paese, nessuna festività.

namespace Oroclocco.Domain;

/// <summary>Unisce le impostazioni salvate alle regole delle festività.</summary>
public sealed class HolidayService(SettingsService settings, HolidayCalendar calendar)
{
    /// <summary>Le festività fra due date comprese, in ordine di data; anche più d'una nello stesso giorno.</summary>
    public async Task<IReadOnlyList<Holiday>> BetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var stored = await settings.GetStoredAsync(cancellationToken);
        return calendar.Between(stored.Country, stored.Language, from, to);
    }
}
