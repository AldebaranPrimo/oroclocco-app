// Prove dell'interfaccia dal vivo, su un file SQLite vero in modalità WAL: la sorveglianza vede le scritture fatte dai servizi
// con le loro connessioni e tace se nessuno scrive; più cambiamenti ravvicinati diventano un solo segnale; chi si iscrive dopo
// riceve, dopo la conferma dell'iscrizione, solo i cambiamenti successivi; annullare l'iscrizione chiude il flusso. L'endpoint HTTP si prova a mano.

using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Oroclocco.Data;

namespace Oroclocco.Tests;

public sealed class LiveUpdateTests : IAsyncLifetime
{
    private static readonly TimeSpan ShortKeepAlive = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan LongKeepAlive = TimeSpan.FromMinutes(1);

    private readonly TestEnvironment env = new();
    private readonly ChangeNotifier notifier = new();

    public ValueTask InitializeAsync() => env.InitializeAsync();

    public ValueTask DisposeAsync() => env.DisposeAsync();

    private DatabaseChangeWatcher NewWatcher() => new(env.Database, notifier, NullLogger<DatabaseChangeWatcher>.Instance);

    /// <summary>Si iscrive e controlla che il primo segnale confermi l'iscrizione.</summary>
    private async Task<IAsyncEnumerator<LiveSignal>> SubscribeAsync(TimeSpan keepAlive, CancellationToken cancellationToken)
    {
        var signals = notifier.Subscribe(keepAlive, cancellationToken).GetAsyncEnumerator(cancellationToken);
        Assert.True(await signals.MoveNextAsync());
        Assert.Equal(LiveSignal.Subscribed, signals.Current);
        return signals;
    }

    [Fact]
    public async Task Write_through_a_service_connection_is_detected_and_no_write_gives_no_signal()
    {
        await using (var connection = await env.Database.OpenAsync(env.Token))
        {
            Assert.Equal("wal", await connection.ExecuteScalarAsync<string>(new CommandDefinition("PRAGMA journal_mode;", cancellationToken: env.Token)));
        }

        using var watcher = NewWatcher();
        Assert.False(await watcher.PollAsync(env.Token));
        Assert.False(await watcher.PollAsync(env.Token));

        await env.AddProjectAsync();

        Assert.True(await watcher.PollAsync(env.Token));
        Assert.False(await watcher.PollAsync(env.Token));
    }

    [Fact]
    public async Task Several_commits_within_one_poll_give_one_signal()
    {
        using var watcher = NewWatcher();
        await watcher.PollAsync(env.Token);
        await using var signals = await SubscribeAsync(ShortKeepAlive, env.Token);
        var first = signals.MoveNextAsync();

        var project = await env.AddProjectAsync();
        await env.AddHourAsync(project.Id, startHour: 9);
        await env.AddHourAsync(project.Id, startHour: 11);
        Assert.True(await watcher.PollAsync(env.Token));
        Assert.False(await watcher.PollAsync(env.Token));

        Assert.True(await first);
        Assert.Equal(LiveSignal.Changed, signals.Current);
        Assert.True(await signals.MoveNextAsync());
        Assert.Equal(LiveSignal.Idle, signals.Current);
    }

    [Fact]
    public async Task A_slow_subscriber_keeps_only_one_pending_signal()
    {
        await using var signals = await SubscribeAsync(ShortKeepAlive, env.Token);

        // Iscritto fermo: nessuno legge mentre arrivano tre avvisi.
        notifier.Publish();
        notifier.Publish();
        notifier.Publish();

        Assert.True(await signals.MoveNextAsync());
        Assert.Equal(LiveSignal.Changed, signals.Current);
        Assert.True(await signals.MoveNextAsync());
        Assert.Equal(LiveSignal.Idle, signals.Current);
    }

    [Fact]
    public async Task A_later_subscriber_gets_only_later_changes()
    {
        notifier.Publish();
        await using var signals = await SubscribeAsync(ShortKeepAlive, env.Token);

        Assert.True(await signals.MoveNextAsync());
        Assert.Equal(LiveSignal.Idle, signals.Current);

        var next = signals.MoveNextAsync();
        notifier.Publish();
        Assert.True(await next);
        Assert.Equal(LiveSignal.Changed, signals.Current);
    }

    [Fact]
    public async Task Cancellation_ends_the_stream()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(env.Token);
        await using var signals = await SubscribeAsync(LongKeepAlive, stop.Token);
        var next = signals.MoveNextAsync();

        await stop.CancelAsync();

        Assert.False(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), env.Token));
    }

    [Fact]
    public async Task Running_service_reports_a_write_to_a_subscriber()
    {
        using var watcher = NewWatcher();
        // Il valore di partenza si prende prima di avviare il ciclo: una scrittura precedente non sarebbe un cambiamento.
        await watcher.PollAsync(env.Token);
        await using var signals = await SubscribeAsync(LongKeepAlive, env.Token);
        var next = signals.MoveNextAsync();
        await watcher.StartAsync(env.Token);

        await env.AddProjectAsync();

        Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), env.Token));
        Assert.Equal(LiveSignal.Changed, signals.Current);
        await watcher.StopAsync(env.Token);
    }
}
