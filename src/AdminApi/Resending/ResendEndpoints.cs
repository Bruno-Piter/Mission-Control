using AdminApi.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AdminApi.Resending;

public static class ResendEndpoints
{
    public static void MapResends(this WebApplication app)
    {
        app.MapPost("/api/resends", ResendGroup);
        app.MapPost("/api/failures/{id:guid}/resend", ResendOne);
        app.MapGet("/api/resends/{id:guid}", Find);
        app.MapPost("/api/resends/{id:guid}/stop", Stop);
    }

    static async Task<IResult> ResendGroup(ResendRequest request, ConsoleDbContext db, TimeProvider clock, CancellationToken cancel) =>
        request.Limit < 1
            ? Results.Problem("The limit starts at 1.", statusCode: StatusCodes.Status400BadRequest)
            : await Request(
                db.Failures.Where(f => f.Queue == request.Queue && f.ErrorType == request.ErrorType && f.LastFailedAt <= request.UpTo),
                request.Limit ?? int.MaxValue, db, clock, cancel);

    static Task<IResult> ResendOne(Guid id, ConsoleDbContext db, TimeProvider clock, CancellationToken cancel) =>
        Request(db.Failures.Where(f => f.Id == id), 1, db, clock, cancel);

    /// <summary>
    /// Chooses the messages before sending any of them. Choosing along the way would also take
    /// whatever fails in the meantime, starting with the ones that were just resent.
    /// </summary>
    static async Task<IResult> Request(IQueryable<Failure> failures, int limit, ConsoleDbContext db, TimeProvider clock, CancellationToken cancel)
    {
        var chosen = await failures
            .Where(f => f.Status == FailureStatus.Open)
            .OrderBy(f => f.FirstFailedAt).ThenBy(f => f.Id)
            .Take(limit)
            .Select(f => new { f.Id, f.Queue, f.ErrorType })
            .ToListAsync(cancel);
        if (chosen is [])
            return Conflict("None of these messages is open any more.");

        var resend = new Resend
        {
            Id = Guid.CreateVersion7(),
            Queue = chosen[0].Queue,
            ErrorType = chosen[0].ErrorType,
            RequestedAt = clock.GetUtcNow(),
            Items = [.. chosen.Select((failure, position) => new ResendItem { FailureId = failure.Id, Position = position })]
        };
        db.Resends.Add(resend);
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict("There is already a resend of this group in progress.");
        }

        return Results.Accepted($"/api/resends/{resend.Id}", new ResendAccepted(resend.Id, chosen.Count));
    }

    static async Task<IResult> Find(Guid id, ConsoleDbContext db, CancellationToken cancel) =>
        await db.Resends.Where(r => r.Id == id).Progress().SingleOrDefaultAsync(cancel) is { } resend
            ? Results.Ok(resend)
            : Results.NotFound();

    /// <summary>Waits for the message on its way, if there is one. After the answer nothing else leaves.</summary>
    static async Task<IResult> Stop(Guid id, ConsoleDbContext db, CancellationToken cancel)
    {
        var left = await db.ResendItems
            .Where(i => i.ResendId == id && i.State == ResendItemState.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.State, ResendItemState.Stopped), cancel);
        return left > 0 ? Results.NoContent() : Conflict("There is nothing left to stop.");
    }

    public static IQueryable<ResendProgress> Progress(this IQueryable<Resend> resends) =>
        resends.Select(resend => new ResendProgress(
            resend.Id,
            resend.Queue,
            resend.ErrorType,
            resend.RequestedAt,
            resend.FinishedAt,
            resend.Items.Count,
            resend.Items.Count(i => i.State == ResendItemState.Sent),
            resend.Items.Count(i => i.State == ResendItemState.Refused),
            resend.Items.Count(i => i.State == ResendItemState.Skipped),
            resend.Items.Count(i => i.State == ResendItemState.Stopped),
            resend.Items.Count(i => i.Failure!.Events.Any(e => e.TimesResent == i.TimesResent && e.Kind == FailureEventKind.Done)),
            resend.Items.Count(i => i.Failure!.Events.Any(e => e.TimesResent == i.TimesResent && e.Kind == FailureEventKind.Failed))));

    static IResult Conflict(string reason) => Results.Problem(reason, statusCode: StatusCodes.Status409Conflict);
}

/// <param name="UpTo">The newest failure the person had on screen. What failed after it was not part of the decision.</param>
/// <param name="Limit">How many, oldest first. Everything when absent.</param>
public sealed record ResendRequest(string Queue, string ErrorType, DateTimeOffset UpTo, int? Limit);

public sealed record ResendAccepted(Guid Id, int Requested);

/// <param name="Sent">Back in the queue, confirmed by the broker.</param>
/// <param name="Done">Of those, how many were processed.</param>
/// <param name="FailedAgain">Of those, how many failed once more and are open again.</param>
public sealed record ResendProgress(
    Guid Id,
    string Queue,
    string ErrorType,
    DateTimeOffset RequestedAt,
    DateTimeOffset? FinishedAt,
    int Requested,
    int Sent,
    int Refused,
    int Skipped,
    int Stopped,
    int Done,
    int FailedAgain);
