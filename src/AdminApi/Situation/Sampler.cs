using AdminApi.Broker;
using AdminApi.Data;
using AdminApi.Failures;
using AdminApi.Resending;
using Microsoft.EntityFrameworkCore;

namespace AdminApi.Situation;

/// <summary>
/// Looks at everything once a second, even when nobody has the console open. Otherwise the history
/// would only have the outages that were being watched.
/// </summary>
public sealed partial class Sampler(
    IServiceScopeFactory scopes, ManagementApi management, Neighbours neighbours, TimeProvider clock, ILogger<Sampler> log) : BackgroundService
{
    const int HistorySize = 20;
    static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    readonly List<Occurrence> _unsaved = [];
    Timeline _timeline = null!;
    volatile Status _latest = null!;

    /// <summary>There always is one, because the console only starts to answer after the first look.</summary>
    public Status Latest => _latest;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ConsoleDbContext>();
            _timeline = new Timeline(await db.Occurrences.AsNoTracking().Where(o => o.EndedAt == null).ToListAsync(cancellationToken));
        }

        await Look(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await Look(stoppingToken);
    }

    async Task Look(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConsoleDbContext>();

        var sample = await Ask(db, cancel);
        var (showing, changed) = _timeline.Follow(Diagnosis.Of(sample), kind => Diagnosis.CannotTell(sample, kind), sample.At);
        _unsaved.AddRange(changed);

        _latest = Status.Of(sample, showing, await OrNull(Write(db, cancel), cancel));
    }

    async Task<Sample> Ask(ConsoleDbContext db, CancellationToken cancel)
    {
        var at = clock.GetUtcNow();
        var queues = OrNull(management.Queues(cancel), cancel);
        var totals = OrNull(neighbours.OrderTotals(cancel), cancel);
        var health = Stage.All.ToDictionary(stage => stage.Service, stage => OrNull(neighbours.Health(stage, cancel), cancel));
        await Task.WhenAll([queues, totals, .. health.Values]);

        return new Sample(
            at,
            await queues,
            health.ToDictionary(service => service.Key, service => service.Value.Result),
            await totals,
            await OrNull(Failures(db, await totals, cancel), cancel));
    }

    static async Task<StoredFailures?> Failures(ConsoleDbContext db, OrderTotals? orders, CancellationToken cancel)
    {
        Guid[] overdue = [.. orders?.Overdue ?? [], .. orders?.OverdueNotices ?? []];
        var withOrder = db.Failures.Where(f => f.OrderId != null && f.Status != FailureStatus.Done);
        var inBilling = withOrder.Where(f => f.Queue == Stage.Billing.Queue);

        return new StoredFailures(
            await db.UnsettledGroups().ToListAsync(cancel),
            (await withOrder.Where(f => overdue.Contains(f.OrderId!.Value)).Select(f => f.OrderId!.Value).ToListAsync(cancel)).ToHashSet(),
            await db.ResendItems.CountAsync(i => i.State == ResendItemState.Pending, cancel),
            await inBilling.Where(f => f.Status != FailureStatus.Discarded).Select(f => f.OrderId).Distinct().CountAsync(cancel),
            await inBilling.Where(f => f.Status == FailureStatus.Discarded).Select(f => f.OrderId).Distinct().CountAsync(cancel));
    }

    /// <summary>Null when the source does not answer.</summary>
    async Task<T?> OrNull<T>(Task<T> question, CancellationToken cancel) where T : class?
    {
        try
        {
            return await question;
        }
        catch (Exception exception) when (!cancel.IsCancellationRequested)
        {
            NoAnswer(typeof(T).Name, exception.Message);
            return null;
        }
    }

    /// <summary>Writes down what started and what ended, and reads the last of it back.</summary>
    async Task<History?> Write(ConsoleDbContext db, CancellationToken cancel)
    {
        // If the database is the one that is away, they wait here until it is back.
        while (_unsaved is [var oldest, ..])
        {
            // A resend already has its own row.
            if (oldest.Kind is not ConditionKind.Resending)
                await db.Keep(oldest, cancel);
            _unsaved.RemoveAt(0);
        }

        return new History(
            await db.Occurrences.AsNoTracking().OrderByDescending(o => o.StartedAt).Take(HistorySize).ToListAsync(cancel),
            await db.Resends.OrderByDescending(r => r.RequestedAt).Take(HistorySize).Progress().ToListAsync(cancel),
            await db.Discards.AsNoTracking().OrderByDescending(d => d.DiscardedAt).Take(HistorySize).ToListAsync(cancel));
    }

    [LoggerMessage(LogLevel.Debug, "No answer about {What}: {Reason}")]
    partial void NoAnswer(string what, string reason);
}
