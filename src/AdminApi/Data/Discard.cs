namespace AdminApi.Data;

/// <summary>A decision not to resend some failures, and why. Nothing is deleted, so it can be undone.</summary>
public sealed class Discard
{
    public Guid Id { get; init; }
    public required string Queue { get; init; }
    public required string ErrorType { get; init; }
    public required int Count { get; init; }
    public required DiscardReason Reason { get; init; }
    public required DateTimeOffset DiscardedAt { get; init; }
    public DateTimeOffset? RestoredAt { get; init; }
}

public enum DiscardReason
{
    SolvedElsewhere,
    TestData,
    NoLongerNeeded,
    InvalidMessage
}
