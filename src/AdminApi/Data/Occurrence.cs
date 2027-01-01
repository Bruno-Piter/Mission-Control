using AdminApi.Situation;

namespace AdminApi.Data;

/// <summary>One stretch of time in which a condition held.</summary>
public sealed class Occurrence
{
    public required ConditionKind Kind { get; init; }
    public required string Subject { get; init; }
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>When the console saw that it was over. If the console was away, it was over before that.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>The highest it got to while it lasted.</summary>
    public int Count { get; set; }

    public Severity Severity => Kind.Severity();
}
