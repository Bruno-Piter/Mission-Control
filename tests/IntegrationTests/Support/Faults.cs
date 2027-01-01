using System.Data.Common;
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

/// <summary>Loses the next commit, as a process that dies right before it would.</summary>
sealed class LosesACommit : DbTransactionInterceptor
{
    int _armed;

    public void Arm() => _armed = 1;

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
        Interlocked.Exchange(ref _armed, 0) == 1 ? throw new IOException("the process is gone") : ValueTask.FromResult(result);
}
