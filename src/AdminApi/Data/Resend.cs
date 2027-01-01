namespace AdminApi.Data;

/// <summary>A request to put failed messages back in their queue: one of them, or a whole group.</summary>
public sealed class Resend
{
    public Guid Id { get; init; }
    public required string Queue { get; init; }
    public required string ErrorType { get; init; }
    public required DateTimeOffset RequestedAt { get; init; }

    /// <summary>When there was nothing left to send. How each message ended is known later.</summary>
    public DateTimeOffset? FinishedAt { get; init; }

    public List<ResendItem> Items { get; init; } = [];
}

public sealed class ResendItem
{
    public Guid ResendId { get; init; }
    public Guid FailureId { get; init; }
    public Failure? Failure { get; init; }
    public int Position { get; init; }
    public ResendItemState State { get; set; }

    /// <summary>Which resend of the message this was. The result is in the history of the failure, under this number.</summary>
    public int? TimesResent { get; set; }
}

public enum ResendItemState
{
    Pending,
    Sent,

    /// <summary>The broker gave it back because its queue no longer exists. The failure stays open.</summary>
    Refused,

    /// <summary>Already settled when its turn came.</summary>
    Skipped,

    /// <summary>The resend was stopped before its turn.</summary>
    Stopped
}
