using System.Text.Json;
using AdminApi.Data;
using Microsoft.EntityFrameworkCore;

namespace AdminApi.Discarding;

public static class DiscardEndpoints
{
    public static void MapDiscards(this WebApplication app)
    {
        app.MapPost("/api/discards", DiscardGroup);
        app.MapPost("/api/failures/{id:guid}/discard", DiscardOne);
        app.MapPost("/api/discards/{id:guid}/restore", Restore);
    }

    static Task<IResult> DiscardGroup(GroupDiscard request, ConsoleDbContext db, TimeProvider clock, CancellationToken cancel) =>
        Discard(db.Group(request.Queue, request.ErrorType, request.UpTo), [FailureStatus.Open], request.Reason, db, clock, cancel);

    // Also one that was resent and never got a result, or it would stay on the screen for ever.
    static Task<IResult> DiscardOne(Guid id, MessageDiscard request, ConsoleDbContext db, TimeProvider clock, CancellationToken cancel) =>
        Discard(db.Failures.Where(f => f.Id == id), [FailureStatus.Open, FailureStatus.Resent], request.Reason, db, clock, cancel);

    static async Task<IResult> Discard(
        IQueryable<Failure> failures, FailureStatus[] from, DiscardReason? why, ConsoleDbContext db, TimeProvider clock, CancellationToken cancel)
    {
        if (why is not { } reason)
            return Results.Problem("A discard needs a reason.", statusCode: StatusCodes.Status400BadRequest);

        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var chosen = await failures
            .Where(f => from.Contains(f.Status))
            .Select(f => new { f.Id, f.Queue, f.ErrorType })
            .ToListAsync(cancel);
        if (chosen is [])
            return Conflict("None of these messages is open any more.");

        var discard = new Discard
        {
            Id = Guid.CreateVersion7(),
            Queue = chosen[0].Queue,
            ErrorType = chosen[0].ErrorType,
            Count = chosen.Count,
            Reason = reason,
            DiscardedAt = clock.GetUtcNow()
        };
        db.Discards.Add(discard);
        await db.SaveChangesAsync(cancel);

        var ids = chosen.Select(failure => failure.Id).ToArray();
        var statuses = from.Select(status => status.ToString()).ToArray();
        var discarded = await db.Database.ExecuteSqlAsync(
            $"""
            WITH discarded AS (
                UPDATE failures SET status = 'Discarded', discard_id = {discard.Id}
                WHERE id = ANY({ids}) AND status = ANY({statuses})
                RETURNING id, times_resent
            )
            INSERT INTO failure_events (failure_id, at, kind, times_resent, detail)
            SELECT id, {discard.DiscardedAt}, 'Discarded', times_resent, {JsonNamingPolicy.CamelCase.ConvertName(reason.ToString())} FROM discarded
            """, cancel);

        // A resend got to one of them in between. Discarding the rest would not be what was asked.
        if (discarded != chosen.Count)
            return Conflict("Some of these messages were resent in the meantime.");

        await transaction.CommitAsync(cancel);
        return Results.Ok(new DiscardAccepted(discard.Id, discard.Count));
    }

    static async Task<IResult> Restore(Guid id, ConsoleDbContext db, TimeProvider clock, CancellationToken cancel)
    {
        var now = clock.GetUtcNow();
        var restored = await db.Database.ExecuteSqlAsync(
            $"""
            WITH restored AS (
                UPDATE failures SET status = 'Open', discard_id = NULL
                WHERE discard_id = {id} AND status = 'Discarded'
                RETURNING id, times_resent
            ), taken_back AS (
                UPDATE discards SET restored_at = {now} WHERE id = {id} AND EXISTS (SELECT FROM restored)
            )
            INSERT INTO failure_events (failure_id, at, kind, times_resent)
            SELECT id, {now}, 'Restored', times_resent FROM restored
            """, cancel);
        return restored > 0 ? Results.NoContent() : Conflict("There is nothing to restore.");
    }

    public static IQueryable<DiscardOutcome> Outcome(this IQueryable<Discard> discards, ConsoleDbContext db) =>
        discards.Select(discard => new DiscardOutcome(
            discard.Id,
            discard.Queue,
            discard.ErrorType,
            discard.Count,
            db.Failures.Count(f => f.DiscardId == discard.Id && f.Status == FailureStatus.Discarded),
            discard.Reason,
            discard.DiscardedAt,
            discard.RestoredAt));

    static IResult Conflict(string reason) => Results.Problem(reason, statusCode: StatusCodes.Status409Conflict);
}

/// <param name="UpTo">The newest failure the person had on screen.</param>
public sealed record GroupDiscard(string Queue, string ErrorType, DateTimeOffset UpTo, DiscardReason? Reason);

public sealed record MessageDiscard(DiscardReason? Reason);

public sealed record DiscardAccepted(Guid Id, int Count);

/// <param name="Left">Still discarded. One that was already on its way can go through after the decision.</param>
public sealed record DiscardOutcome(
    Guid Id,
    string Queue,
    string ErrorType,
    int Count,
    int Left,
    DiscardReason Reason,
    DateTimeOffset DiscardedAt,
    DateTimeOffset? RestoredAt);
