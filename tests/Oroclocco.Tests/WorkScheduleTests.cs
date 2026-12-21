// Prove dell'orario di lavoro: valori di partenza (quelli usati prima che diventasse impostabile), modifiche parziali,
// pausa e regole sugli orari e sui giorni, con i messaggi nella lingua dei testi.

using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Tests;

public sealed class WorkScheduleTests : IAsyncLifetime
{
    private readonly TestEnvironment env = new();
    private WorkScheduleService schedule = null!;

    public async ValueTask InitializeAsync()
    {
        await env.InitializeAsync();
        schedule = new WorkScheduleService(env.Database, TestEnvironment.Localizer<Texts>());
    }

    public ValueTask DisposeAsync() => env.DisposeAsync();

    [Fact]
    public async Task Starts_from_seven_to_nineteen_on_weekdays_without_a_break()
    {
        var current = await schedule.GetAsync(env.Token);

        Assert.Equal(("07:00", "19:00", (string?)null, (string?)null), (current.Start, current.End, current.BreakStart, current.BreakEnd));
        Assert.Equal([1, 2, 3, 4, 5], current.Days);
    }

    [Fact]
    public async Task Changes_only_the_given_fields_and_removes_the_break_on_request()
    {
        var withBreak = await schedule.UpdateAsync(new WorkSchedulePatch(Start: "08:30", BreakStart: "13:00", BreakEnd: "14:00", Days: [6, 1, 2, 2]), env.Token);
        Assert.Equal(("08:30", "19:00", "13:00", "14:00"), (withBreak.Start, withBreak.End, withBreak.BreakStart, withBreak.BreakEnd));
        Assert.Equal([1, 2, 6], withBreak.Days);

        var saved = await schedule.GetAsync(env.Token);
        Assert.Equal([1, 2, 6], saved.Days);
        Assert.Equal("13:00", saved.BreakStart);

        var noBreak = await schedule.UpdateAsync(new WorkSchedulePatch(RemoveBreak: true), env.Token);
        Assert.Equal(((string?)null, (string?)null, "08:30"), (noBreak.BreakStart, noBreak.BreakEnd, noBreak.Start));
    }

    [Theory]
    [InlineData("08:10", null, null, null)] // non a quarti d'ora
    [InlineData("19:00", null, null, null)] // inizio non prima della fine
    [InlineData(null, null, "13:00", null)] // pausa senza fine
    [InlineData(null, null, "06:00", "07:30")] // pausa fuori dalla giornata
    [InlineData(null, null, "14:00", "13:00")] // pausa al contrario
    [InlineData("nove", null, null, null)]
    public async Task Refuses_invalid_times(string? start, string? end, string? breakStart, string? breakEnd)
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            schedule.UpdateAsync(new WorkSchedulePatch(start, end, breakStart, breakEnd), env.Token));
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 0, 1 })]
    [InlineData(new[] { 8 })]
    public async Task Refuses_invalid_days(int[] days)
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => schedule.UpdateAsync(new WorkSchedulePatch(Days: days), env.Token));
    }

    [Fact]
    public async Task Explains_the_error_in_the_language_of_the_texts()
    {
        var error = await Assert.ThrowsAsync<DomainRuleException>(() => schedule.UpdateAsync(new WorkSchedulePatch(BreakStart: "08:10"), env.Token));

        Assert.Equal("L'inizio della pausa deve essere un orario HH:MM a quarti d'ora (:00, :15, :30, :45): «08:10».", error.Message);
    }
}
