using System.Data.Common;
using AdminApi.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace IntegrationTests.Support;

/// <summary>A defect that can be switched on and off: every write fails in a way no retry will fix.</summary>
sealed class BrokenWrites : DbCommandInterceptor
{
    public bool Broken { get; set; }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        Broken ? throw new InvalidOperationException("a defect in this version") : ValueTask.FromResult(result);
}

/// <summary>Holds each message of a resend right before its commit, until this many of them got there.</summary>
sealed class CommitsTogether(int messages) : DbTransactionInterceptor
{
    readonly TaskCompletionSource _everyone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int _here;

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<ResendItem>().Any(item => item.Entity.State is ResendItemState.Sent))
        {
            if (Interlocked.Increment(ref _here) == messages)
                _everyone.TrySetResult();
            await _everyone.Task.WaitAsync(cancellationToken);
        }

        return result;
    }
}

/// <summary>
/// Hangs in the worst moment of a resend: the message is already in the queue and the note about
/// it is not saved. Lasts until it is released or the process is stopped.
/// </summary>
sealed class StallsWhileResending(int after) : SaveChangesInterceptor
{
    readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int _sent;

    public Task Reached => _reached.Task.WaitAsync(Eventually.Deadline);

    public void Release() => _released.TrySetResult();

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<ResendItem>().Any(item => item.State is EntityState.Modified) && _sent++ == after)
        {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
        }

        return result;
    }
}
