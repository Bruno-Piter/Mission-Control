using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AdminApi.Data;
using Microsoft.EntityFrameworkCore;

namespace AdminApi.Failures;

public static class FailureEndpoints
{
    const int PageSize = 200;

    public static void MapFailures(this WebApplication app)
    {
        var failures = app.MapGroup("/api/failures");
        failures.MapGet("/", (ConsoleDbContext db, CancellationToken cancel) => db.UnsettledGroups().ToListAsync(cancel));
        failures.MapGet("/messages", Messages);
        failures.MapGet("/{id:guid}", Find);
    }

    /// <summary>
    /// Failures of the same type in the same queue usually share the cause and the fix, so they are
    /// shown and resent together. Settling a message does not change the order of the groups, or
    /// the rows would move under the cursor.
    /// </summary>
    public static IQueryable<FailureGroup> UnsettledGroups(this ConsoleDbContext db) =>
        db.Failures
            .Where(f => f.Status == FailureStatus.Open || f.Status == FailureStatus.Resent)
            .GroupBy(f => new { f.Queue, f.ErrorType })
            .OrderBy(group => group.Key.Queue).ThenBy(group => group.Key.ErrorType)
            .Select(group => new FailureGroup(
                group.Key.Queue,
                group.Key.ErrorType,
                group.Count(f => f.Status == FailureStatus.Open),
                group.Count(f => f.Status == FailureStatus.Resent),
                group.Min(f => f.FirstFailedAt),
                group.Max(f => f.LastFailedAt),
                group.Where(f => f.Status == FailureStatus.Open).Sum(f => f.Amount) ?? 0));

    static async Task<MessagePage> Messages(string queue, string errorType, ConsoleDbContext db, CancellationToken cancel)
    {
        var messages = db.Failures.Where(f =>
            f.Queue == queue && f.ErrorType == errorType && (f.Status == FailureStatus.Open || f.Status == FailureStatus.Resent));

        return new MessagePage(
            await messages.CountAsync(cancel),
            await messages
                .OrderBy(f => f.FirstFailedAt).ThenBy(f => f.Id)
                .Take(PageSize)
                .Select(f => new FailureItem(f.Id, f.OrderId, f.Amount, f.Status, f.TimesFailed, f.FirstFailedAt, f.LastFailedAt))
                .ToListAsync(cancel));
    }

    static async Task<IResult> Find(Guid id, ConsoleDbContext db, CancellationToken cancel)
    {
        if (await db.Failures.AsNoTracking().Include(f => f.Events).SingleOrDefaultAsync(f => f.Id == id, cancel) is not { } failure)
            return Results.NotFound();

        var discard = failure.Status is not FailureStatus.Discarded ? null : await db.Discards
            .Where(d => d.Id == failure.DiscardId)
            .Select(d => new FailureDiscard(d.Id, db.Failures.Count(f => f.DiscardId == d.Id && f.Status == FailureStatus.Discarded), d.Reason))
            .SingleAsync(cancel);

        return Results.Ok(new FailureDetail(
            failure.Id, failure.Queue, failure.MessageKey, failure.MessageType, failure.OrderId, failure.Amount, failure.Status,
            failure.ErrorType, failure.ErrorMessage, failure.StackTrace, failure.TraceId,
            Readable(failure.Body),
            JsonSerializer.Deserialize<Dictionary<string, string?>>(failure.Headers)!,
            [.. failure.Events.OrderBy(e => e.Id).Select(e => new FailureEventView(e.At, e.Kind, e.Detail))],
            discard));
    }

    /// <summary>The message without its envelope when there is one. Otherwise whatever came, as text.</summary>
    static string Readable(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var message = root.ValueKind is JsonValueKind.Object && root.TryGetProperty("message", out var inner) ? inner : root;
            return JsonSerializer.Serialize(message, Indented);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return Encoding.UTF8.GetString(body);
        }
    }

    // Goes to the browser inside another JSON, so there is no HTML here to protect.
    static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}

/// <param name="Amount">Of the open ones. What was resent may already have gone through.</param>
public sealed record FailureGroup(
    string Queue, string ErrorType, int Open, int Resent, DateTimeOffset FirstFailedAt, DateTimeOffset LastFailedAt, decimal Amount);

/// <param name="Total">Messages in the group, which can be more than the page shows.</param>
public sealed record MessagePage(int Total, IReadOnlyList<FailureItem> Messages);

public sealed record FailureItem(
    Guid Id, Guid? OrderId, decimal? Amount, FailureStatus Status, int TimesFailed, DateTimeOffset FirstFailedAt, DateTimeOffset LastFailedAt);

public sealed record FailureDetail(
    Guid Id,
    string Queue,
    string MessageKey,
    string MessageType,
    Guid? OrderId,
    decimal? Amount,
    FailureStatus Status,
    string ErrorType,
    string ErrorMessage,
    string? StackTrace,
    string? TraceId,
    string Body,
    IReadOnlyDictionary<string, string?> Headers,
    IReadOnlyList<FailureEventView> Events,
    FailureDiscard? Discard);

/// <summary>The decision that took a message off the screen, while it holds.</summary>
/// <param name="Count">How many messages come back if it is undone.</param>
public sealed record FailureDiscard(Guid Id, int Count, DiscardReason Reason);

public sealed record FailureEventView(DateTimeOffset At, FailureEventKind Kind, string? Detail);
