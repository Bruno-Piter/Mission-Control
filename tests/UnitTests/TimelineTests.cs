using AdminApi.Data;
using AdminApi.Situation;

namespace UnitTests;

public class TimelineTests
{
    static readonly DateTimeOffset Start = new(2027, 1, 4, 3, 10, 0, TimeSpan.Zero);
    static readonly Condition WorkerDown = new(ConditionKind.ServiceDown, "billing-worker", 2);
    static readonly Condition Failed = new(ConditionKind.Failures, "billing-ordercreated", 12, Start.AddMinutes(-5));

    [Fact]
    public void A_worker_that_restarts_is_never_an_outage()
    {
        var timeline = new Timeline([]);

        Assert.Equal(([], []), Lists(timeline.Follow([WorkerDown], Start)));
        Assert.Equal(([], []), Lists(timeline.Follow([WorkerDown], Start.AddSeconds(9))));
        Assert.Equal(([], []), Lists(timeline.Follow([], Start.AddSeconds(11))));
        // The next restart does not count from this one.
        Assert.Equal(([], []), Lists(timeline.Follow([WorkerDown], Start.AddHours(1))));
    }

    [Fact]
    public void An_outage_counts_from_when_it_was_first_seen_and_not_from_when_it_was_shown()
    {
        var timeline = new Timeline([]);
        timeline.Follow([WorkerDown], Start);

        var (showing, changed) = timeline.Follow([WorkerDown], Start.AddSeconds(10));

        Assert.Equal(Start, Assert.Single(showing).Since);
        Assert.Equal((Start, null, 2), Row(Assert.Single(changed)));
    }

    [Fact]
    public void The_source_knows_better_than_the_console_when_it_started()
    {
        // This console was away for the first five minutes.
        var (showing, _) = new Timeline([]).Follow([Failed], Start);

        Assert.Equal(Failed.Since, Assert.Single(showing).Since);
    }

    [Fact]
    public void Settling_the_oldest_message_does_not_make_the_problem_younger()
    {
        var timeline = new Timeline([]);
        timeline.Follow([Failed], Start);

        var (showing, _) = timeline.Follow([Failed with { Count = 11, Since = Start }], Start.AddSeconds(1));

        Assert.Equal((11, Failed.Since), (showing[0].Count, showing[0].Since));
    }

    [Fact]
    public void What_is_written_down_is_the_start_every_time_it_gets_worse_and_the_end()
    {
        var timeline = new Timeline([]);

        Assert.Single(timeline.Follow([Failed], Start).Changed);
        Assert.Empty(timeline.Follow([Failed], Start.AddSeconds(1)).Changed);
        Assert.Empty(timeline.Follow([Failed with { Count = 3 }], Start.AddSeconds(2)).Changed);
        Assert.Equal(15, Assert.Single(timeline.Follow([Failed with { Count = 15 }], Start.AddSeconds(3)).Changed).Count);

        var ended = Assert.Single(timeline.Follow([], Start.AddSeconds(4)).Changed);
        Assert.Equal((Failed.Since, Start.AddSeconds(4), 15), Row(ended));
    }

    [Fact]
    public void A_restart_of_the_console_does_not_restart_the_clock()
    {
        var known = new Occurrence { Kind = ConditionKind.ServiceDown, Subject = "billing-worker", StartedAt = Start.AddHours(-2), Count = 2 };
        var timeline = new Timeline([known]);

        var (showing, changed) = timeline.Follow([WorkerDown], Start);

        Assert.Equal(known.StartedAt, Assert.Single(showing).Since);
        Assert.Empty(changed);
        Assert.Same(known, Assert.Single(timeline.Follow([], Start.AddSeconds(1)).Changed));
    }

    static (Condition[], Occurrence[]) Lists((IReadOnlyList<Condition> Showing, IReadOnlyList<Occurrence> Changed) result) =>
        ([.. result.Showing], [.. result.Changed]);

    static (DateTimeOffset?, DateTimeOffset?, int) Row(Occurrence occurrence) => (occurrence.StartedAt, occurrence.EndedAt, occurrence.Count);
}
