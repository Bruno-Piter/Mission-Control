using AdminApi.Failures;
using Microsoft.EntityFrameworkCore;
using ServiceDefaults;

namespace AdminApi.Data;

public class ConsoleDbContext(DbContextOptions<ConsoleDbContext> options) : DbContext(options)
{
    public DbSet<Failure> Failures => Set<Failure>();
    public DbSet<FailureEvent> FailureEvents => Set<FailureEvent>();
    public DbSet<Resend> Resends => Set<Resend>();
    public DbSet<ResendItem> ResendItems => Set<ResendItem>();
    public DbSet<Discard> Discards => Set<Discard>();
    public DbSet<Occurrence> Occurrences => Set<Occurrence>();

    /// <summary>
    /// The failures of a group that were on the screen when the decision was made. What failed
    /// after <paramref name="upTo"/> was not part of it.
    /// </summary>
    public IQueryable<Failure> Group(string queue, string errorType, DateTimeOffset upTo) =>
        Failures.Where(f => f.Queue == queue && f.ErrorType == errorType && f.LastFailedAt <= upTo);

    /// <summary>
    /// Stores a failure, or reopens the one already there. Only a copy that was resent as many
    /// times as the row says can reopen it. An older one, delivered again because this process
    /// died between the commit and the ack, changes nothing.
    /// </summary>
    public Task Keep(FailedMessage failed, CancellationToken cancel) => Database.ExecuteSqlAsync(
        $"""
        WITH kept AS (
            INSERT INTO failures (
                id, queue, message_key, message_type, order_id, amount, error_type, error_message, stack_trace, status,
                times_failed, times_resent, first_failed_at, last_failed_at, trace_id, content_type, correlation_id, body, headers)
            VALUES (
                {Guid.CreateVersion7()}, {failed.Queue}, {failed.MessageKey}, {failed.MessageType}, {failed.OrderId}, {failed.Amount},
                {failed.ErrorType}, {failed.ErrorMessage}, {failed.StackTrace}, 'Open',
                1, {failed.TimesResent}, {failed.FailedAt}, {failed.FailedAt}, {failed.TraceId}, {failed.ContentType}, {failed.CorrelationId}, {failed.Body}, {failed.Headers}::jsonb)
            ON CONFLICT (queue, message_key) DO UPDATE SET
                status = 'Open',
                times_failed = failures.times_failed + 1,
                last_failed_at = excluded.last_failed_at,
                error_type = excluded.error_type,
                error_message = excluded.error_message,
                stack_trace = excluded.stack_trace,
                headers = excluded.headers
            WHERE failures.status IN ('Resent', 'Done') AND failures.times_resent = excluded.times_resent
            RETURNING id
        )
        INSERT INTO failure_events (failure_id, at, kind, times_resent, detail)
        SELECT id, {failed.FailedAt}, 'Failed', {failed.TimesResent}, {failed.ErrorType} FROM kept
        """, cancel);

    /// <summary>
    /// Settles the failure of a resent message that was processed, even when it is still open
    /// (this process died before saving the resend) or was discarded in the meantime. A later
    /// resend is left alone, because its own result is still to come.
    /// </summary>
    public Task Close(Guid id, int timesResent, DateTimeOffset at, CancellationToken cancel) => Database.ExecuteSqlAsync(
        $"""
        WITH closed AS (
            UPDATE failures SET status = 'Done', times_resent = {timesResent}
            WHERE id = {id} AND status <> 'Done' AND times_resent <= {timesResent}
            RETURNING id
        )
        INSERT INTO failure_events (failure_id, at, kind, times_resent)
        SELECT id, {at}, 'Done', {timesResent} FROM closed
        """, cancel);

    /// <summary>Each resend ends when none of its own messages are left to send.</summary>
    public Task FinishResends(DateTimeOffset at, CancellationToken cancel) => Resends
        .Where(r => r.FinishedAt == null && r.Items.All(i => i.State != ResendItemState.Pending))
        .ExecuteUpdateAsync(set => set.SetProperty(r => r.FinishedAt, at), cancel);

    /// <summary>
    /// Called when a condition starts, gets worse or ends. For failures the start is the oldest one
    /// still open, so a group that had ended can reopen its old row. The highest count stays.
    /// </summary>
    public Task Keep(Occurrence occurrence, CancellationToken cancel) => Database.ExecuteSqlAsync(
        $"""
        INSERT INTO occurrences (kind, subject, started_at, ended_at, count)
        VALUES ({occurrence.Kind.ToString()}, {occurrence.Subject}, {occurrence.StartedAt}, {occurrence.EndedAt}, {occurrence.Count})
        ON CONFLICT (kind, subject, started_at) DO UPDATE
            SET ended_at = excluded.ended_at, count = greatest(occurrences.count, excluded.count)
        """, cancel);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Failure>(failure =>
        {
            failure.HasKey(f => f.Id);
            failure.Property(f => f.Id).ValueGeneratedNever();
            failure.Property(f => f.Amount).HasPrecision(18, 2);
            failure.Property(f => f.Status).HasConversion<string>();
            failure.Property(f => f.Headers).HasColumnType("jsonb");
            failure.HasIndex(f => new { f.Queue, f.MessageKey }).IsUnique();
            failure.HasIndex(f => f.OrderId);
            // Read every second. Leaving the settled failures out keeps the index small.
            failure.HasIndex(f => new { f.Queue, f.ErrorType }).HasFilter("status IN ('Open', 'Resent')");
            failure.HasMany(f => f.Events).WithOne().HasForeignKey(e => e.FailureId);
            failure.HasOne<Discard>().WithMany().HasForeignKey(f => f.DiscardId);
        });
        modelBuilder.Entity<FailureEvent>(item => item.Property(e => e.Kind).HasConversion<string>());
        modelBuilder.Entity<Discard>(discard =>
        {
            discard.Property(d => d.Id).ValueGeneratedNever();
            discard.Property(d => d.Reason).HasConversion<string>();
        });
        modelBuilder.Entity<Occurrence>(occurrence =>
        {
            occurrence.HasKey(o => new { o.Kind, o.Subject, o.StartedAt });
            occurrence.Property(o => o.Kind).HasConversion<string>();
            occurrence.HasIndex(o => o.StartedAt);
        });
        modelBuilder.Entity<Resend>(resend =>
        {
            resend.HasKey(r => r.Id);
            resend.Property(r => r.Id).ValueGeneratedNever();
            resend.HasIndex(r => new { r.Queue, r.ErrorType }).IsUnique().HasFilter("finished_at IS NULL");
            resend.HasMany(r => r.Items).WithOne().HasForeignKey(i => i.ResendId);
        });
        modelBuilder.Entity<ResendItem>(item =>
        {
            item.HasKey(i => new { i.ResendId, i.FailureId });
            item.Property(i => i.State).HasConversion<string>();
            item.HasIndex(i => new { i.Position, i.ResendId }).HasFilter("state = 'Pending'");
        });
        modelBuilder.UseSnakeCase();
    }
}
