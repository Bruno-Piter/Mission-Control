namespace AdminApi.Data;

/// <summary>
/// A message that reached an error queue. It is unique by queue and message: one event can fail in
/// two queues, and a message that was resent and failed again is still the same failure.
/// </summary>
public sealed class Failure
{
    public Guid Id { get; init; }
    public required string Queue { get; init; }

    /// <summary>The message id, or a hash of the body when the message came without one.</summary>
    public required string MessageKey { get; init; }

    public required string MessageType { get; init; }
    public Guid? OrderId { get; init; }
    public decimal? Amount { get; init; }
    public required string ErrorType { get; init; }
    public required string ErrorMessage { get; init; }
    public string? StackTrace { get; init; }
    public FailureStatus Status { get; set; }
    public int TimesFailed { get; init; }
    public int TimesResent { get; set; }
    public DateTimeOffset FirstFailedAt { get; init; }
    public DateTimeOffset LastFailedAt { get; init; }
    public string? TraceId { get; init; }
    public string? ContentType { get; init; }
    public string? CorrelationId { get; init; }

    /// <summary>Kept as bytes, because a body that is not valid text or JSON may be the reason it failed.</summary>
    public required byte[] Body { get; init; }

    public required string Headers { get; init; }

    public Guid? DiscardId { get; init; }

    public List<FailureEvent> Events { get; init; } = [];
}

public sealed class FailureEvent
{
    public long Id { get; init; }
    public Guid FailureId { get; init; }
    public required DateTimeOffset At { get; init; }
    public required FailureEventKind Kind { get; init; }

    /// <summary>How many times the message had been resent by then, which ties a result to its resend.</summary>
    public required int TimesResent { get; init; }

    public string? Detail { get; init; }
}

public enum FailureStatus
{
    /// <summary>Waiting for a decision.</summary>
    Open,

    /// <summary>Back in its queue, with no result yet.</summary>
    Resent,

    /// <summary>Resent, and the consumer said it was processed.</summary>
    Done,

    Discarded
}

public enum FailureEventKind
{
    Failed,
    Resent,
    Done,
    Discarded,
    Restored
}
