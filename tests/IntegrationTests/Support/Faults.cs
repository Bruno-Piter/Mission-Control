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

/// <summary>
/// Hangs in the worst moment of a resend: the message is already in the queue and the note about
/// it is not saved. Lasts until it is released or the process is stopped.
/// </summary>
sealed class StallsWhileResending(int after) : SaveChangesInterceptor
{
    readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int _sent;

    public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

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
