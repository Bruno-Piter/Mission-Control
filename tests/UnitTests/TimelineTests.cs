using AdminApi.Data;
using AdminApi.Situation;

namespace UnitTests;

public class TimelineTests
{
    static readonly DateTimeOffset Start = new(2027, 1, 4, 3, 10, 0, TimeSpan.Zero);
    static readonly Condition WorkerDown = new(ConditionKind.ServiceDown, "billing-worker", 2);
    static readonly Condition Failed = new(ConditionKind.Failures, "billing-ordercreated", 12, Start.AddMinutes(-5));
    static readonly Condition NoDatabase = new(ConditionKind.DatabaseDown, "postgres");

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

    [Fact]
    public void What_cannot_be_checked_goes_on_as_it_was()
    {
        var timeline = new Timeline([]);
        timeline.Follow([Failed], Start);

        // Nobody can read the failures, and it is too soon to say that the database is down.
        var (showing, changed) = timeline.Follow([NoDatabase], Blind(ConditionKind.Failures), Start.AddSeconds(1));
        Assert.Equal([Failed], showing);
        Assert.Empty(changed);

        // The worst still comes first.
        (showing, changed) = timeline.Follow([NoDatabase], Blind(ConditionKind.Failures), Start.AddSeconds(4));
        Assert.Equal([NoDatabase with { Since = Start.AddSeconds(1) }, Failed], showing);
        Assert.Equal(ConditionKind.DatabaseDown, Assert.Single(changed).Kind);

        (showing, changed) = timeline.Follow([], Start.AddSeconds(5));
        Assert.Empty(showing);
        Assert.Equal([ConditionKind.Failures, ConditionKind.DatabaseDown], changed.Select(ended => ended.Kind).Order().Reverse());
    }

    [Fact]
    public void One_look_that_could_not_check_does_not_start_the_wait_again()
    {
        var lost = new Condition(ConditionKind.LostOrders, "orders", 1);
        var timeline = new Timeline([]);
        timeline.Follow([lost], Start);
        timeline.Follow([], Blind(ConditionKind.LostOrders), Start.AddSeconds(5));

        Assert.Equal(Start, Assert.Single(timeline.Follow([lost], Start.AddSeconds(10)).Showing).Since);
    }

    [Theory]
    [InlineData(ConditionKind.Waiting, ConditionKind.ServiceDown, 10)]
    [InlineData(ConditionKind.Waiting, ConditionKind.Disconnected, 15)]
    [InlineData(ConditionKind.ServiceDown, ConditionKind.Disconnected, 15)]
    public void A_service_that_goes_from_one_problem_to_another_is_never_fine_in_between(ConditionKind before, ConditionKind after, int patience)
    {
        var (first, second) = (new Condition(before, "billing-worker"), new Condition(after, "billing-worker"));
        var timeline = new Timeline([]);
        timeline.Follow([first], Start.AddMinutes(-1));
        timeline.Follow([first], Start.AddSeconds(-1));

        Assert.Equal(before, Assert.Single(timeline.Follow([second], Start).Showing).Kind);
        Assert.Equal(before, Assert.Single(timeline.Follow([second], Start.AddSeconds(patience - 1)).Showing).Kind);

        var (showing, changed) = timeline.Follow([second], Start.AddSeconds(patience));
        Assert.Equal((after, Start), (Assert.Single(showing).Kind, showing[0].Since));
        Assert.Equal([(after, null), (before, Start.AddSeconds(patience))], changed.Select(one => (one.Kind, one.EndedAt)));
    }

    [Fact]
    public void Another_service_changing_state_holds_nothing_back()
    {
        var timeline = new Timeline([]);
        timeline.Follow([new Condition(ConditionKind.Waiting, "billing-worker")], Start);

        Assert.Empty(timeline.Follow([new Condition(ConditionKind.ServiceDown, "notifier-worker")], Start.AddSeconds(1)).Showing);
    }

    [Fact]
    public void Two_consoles_that_wrote_the_same_outage_leave_one_row_going_on()
    {
        Occurrence Written(int second) =>
            new() { Kind = ConditionKind.ServiceDown, Subject = "billing-worker", StartedAt = Start.AddSeconds(second), Count = 2 };
        var timeline = new Timeline([Written(1), Written(0)]);

        var (showing, changed) = timeline.Follow([WorkerDown], Start.AddMinutes(1));

        Assert.Equal(Start, Assert.Single(showing).Since);
        Assert.Equal((Start.AddSeconds(1), Start.AddMinutes(1), 2), Row(Assert.Single(changed)));
        Assert.Empty(timeline.Follow([WorkerDown], Start.AddMinutes(2)).Changed);
    }

    static Func<ConditionKind, bool> Blind(params ConditionKind[] kinds) => kinds.Contains;

    static (Condition[], Occurrence[]) Lists((IReadOnlyList<Condition> Showing, IReadOnlyList<Occurrence> Changed) result) =>
        ([.. result.Showing], [.. result.Changed]);

    static (DateTimeOffset?, DateTimeOffset?, int) Row(Occurrence occurrence) => (occurrence.StartedAt, occurrence.EndedAt, occurrence.Count);
}

static class Looks
{
    /// <summary>A look in which every source answered.</summary>
    public static (IReadOnlyList<Condition> Showing, IReadOnlyList<Occurrence> Changed) Follow(
        this Timeline timeline, IReadOnlyList<Condition> seen, DateTimeOffset now) => timeline.Follow(seen, _ => false, now);
}
