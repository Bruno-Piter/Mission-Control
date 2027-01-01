using AdminApi.Broker;
using AdminApi.Failures;
using AdminApi.Situation;

namespace UnitTests;

public class DiagnosisTests
{
    static readonly DateTimeOffset Now = new(2027, 1, 4, 3, 10, 0, TimeSpan.Zero);
    static readonly Guid Order = Guid.Parse("0192f6a0-0000-7000-8000-000000000001");
    static readonly Guid Another = Guid.Parse("0192f6a0-0000-7000-8000-000000000002");

    [Fact]
    public void Nothing_is_wrong_when_every_queue_has_a_reader_and_nothing_failed() =>
        Assert.Empty(Diagnosis.Of(AllWell()));

    [Fact]
    public void A_queue_with_messages_is_just_work() =>
        Assert.Empty(Diagnosis.Of(AllWell() with { Queues = Queues(billing: 40) }));

    [Fact]
    public void A_broker_that_does_not_answer_is_not_an_empty_one()
    {
        var sample = AllWell() with { Queues = null, Orders = Totals() with { EventsToSend = 14 } };

        // Not also "14 events waiting to be sent", which would be the same problem twice.
        Assert.Equal([new Condition(ConditionKind.BrokerDown, "rabbitmq", 14)], Diagnosis.Of(sample));
    }

    [Fact]
    public void An_order_api_that_answers_and_cannot_read_its_orders_takes_no_orders_either()
    {
        var sample = AllWell() with { Orders = null };

        Assert.Equal([new Condition(ConditionKind.OrdersRefused, "order-api")], Diagnosis.Of(sample));

        // When it does not answer at all, that says everything.
        var dead = sample with { Services = new Dictionary<string, ServiceHealth?>(Services()) { ["order-api"] = null } };
        Assert.Equal([new Condition(ConditionKind.ServiceDown, "order-api")], Diagnosis.Of(dead));
    }

    [Fact]
    public void Without_consumers_it_is_the_worker_that_says_whether_it_is_dead_waiting_or_disconnected()
    {
        var unread = AllWell() with { Queues = Queues(billing: 40, billingConsumers: 0) };

        Assert.Equal(
            [new Condition(ConditionKind.ServiceDown, "billing-worker", 40)],
            Diagnosis.Of(unread with { Services = Services(billing: null) }));
        Assert.Equal(
            [new Condition(ConditionKind.Waiting, "billing-worker", 40, Now, "ProviderUnavailableException")],
            Diagnosis.Of(unread with { Services = Services(billing: new ServiceHealth(new Wait(Now, "ProviderUnavailableException"))) }));
        Assert.Equal(
            [new Condition(ConditionKind.Disconnected, "billing-worker", 40)],
            Diagnosis.Of(unread));
    }

    [Fact]
    public void A_queue_that_was_never_declared_has_nobody_reading_it() =>
        Assert.Equal(
            ConditionKind.Disconnected,
            Assert.Single(Diagnosis.Of(AllWell() with { Queues = [.. Queues().Where(queue => queue.Name != Stage.Billing.Queue)] })).Kind);

    [Fact]
    public void Failures_add_up_by_queue_and_count_from_the_first_one()
    {
        var sample = AllWell() with
        {
            Failures = Failures(
                Group("billing-ordercreated", "UnexpectedProviderAnswerException", open: 11, Now.AddMinutes(-2)),
                Group("billing-ordercreated", "UnknownMessageType", open: 1, Now.AddMinutes(-9)),
                Group("notifier-billingcompleted", "InvalidOperationException", open: 3, Now))
        };

        Assert.Equal(
            [
                new Condition(ConditionKind.Failures, "billing-ordercreated", 12, Now.AddMinutes(-9)),
                new Condition(ConditionKind.Failures, "notifier-billingcompleted", 3, Now)
            ],
            Diagnosis.Of(sample));
    }

    [Fact]
    public void A_group_that_is_all_on_its_way_is_not_a_fault()
    {
        var sample = AllWell() with { Failures = Failures(Group("billing-ordercreated", "X", open: 0, Now, resent: 4)) with { Sending = 7 } };

        Assert.Equal([new Condition(ConditionKind.Resending, "resends", 11)], Diagnosis.Of(sample));
    }

    [Fact]
    public void A_late_order_with_no_message_anywhere_is_lost()
    {
        Assert.Equal([new Condition(ConditionKind.LostOrders, "orders", 2, Order: Order)], Diagnosis.Of(Late()));
        Assert.Equal([new Condition(ConditionKind.LostNotices, "notices", 2, Order: Order)], Diagnosis.Of(NotTold()));

        // A failure somewhere explains one of them, and the other is still lost.
        var explained = Failures() with { Explained = new HashSet<Guid> { Order } };
        Assert.Equal([new Condition(ConditionKind.LostOrders, "orders", 1, Order: Another)], Diagnosis.Of(Late() with { Failures = explained }));
        Assert.Equal([new Condition(ConditionKind.LostNotices, "notices", 1, Order: Another)], Diagnosis.Of(NotTold() with { Failures = explained }));
    }

    public static TheoryData<string, ConditionKind, Sample> Maybes => new()
    {
        { "its message is still in the queue", ConditionKind.LostOrders, Late() with { Queues = Queues(billing: 1) } },
        { "billing is done and the answer is on its way back", ConditionKind.LostOrders, Late() with { Queues = Queues(progress: 1) } },
        { "its event was not sent yet", ConditionKind.LostOrders, Late() with { Orders = Late().Orders! with { EventsToSend = 1 } } },
        { "it failed and was not read yet", ConditionKind.LostOrders, Late() with { Queues = [.. Queues(), Unread] } },
        { "the broker cannot be asked", ConditionKind.LostOrders, Late() with { Queues = null } },
        { "the failures cannot be read", ConditionKind.LostOrders, Late() with { Failures = null } },
        { "nobody says which orders are late", ConditionKind.LostOrders, Late() with { Orders = null } },
        { "its notice is still in the queue", ConditionKind.LostNotices, NotTold() with { Queues = Queues(notices: 1) } },
        { "the customer was told and the answer is on its way back", ConditionKind.LostNotices, NotTold() with { Queues = Queues(progress: 1) } },
        { "the notice failed and was not read yet", ConditionKind.LostNotices, NotTold() with { Queues = [.. Queues(), Unread] } },
        { "the broker cannot be asked about notices", ConditionKind.LostNotices, NotTold() with { Queues = null } },
        { "the failures cannot explain the notices", ConditionKind.LostNotices, NotTold() with { Failures = null } },
        { "nobody says who was not told", ConditionKind.LostNotices, NotTold() with { Orders = null } },
        { "the failures cannot be counted", ConditionKind.Failures, AllWell() with { Failures = null } },
        { "the resends cannot be counted", ConditionKind.Resending, AllWell() with { Failures = null } },
        { "nobody says who reads the queues", ConditionKind.Disconnected, AllWell() with { Queues = null } },
        { "nobody says if there are failures to read", ConditionKind.UnreadFailures, AllWell() with { Queues = null } },
        { "nobody says if the events were sent", ConditionKind.EventsNotSent, AllWell() with { Orders = null } },
        { "the broker is away and the events wait for it", ConditionKind.EventsNotSent, AllWell() with { Queues = null } }
    };

    [Theory, MemberData(nameof(Maybes), DisableDiscoveryEnumeration = true)]
    public void What_cannot_be_told_is_not_shown_and_is_not_called_over(string why, ConditionKind kind, Sample sample)
    {
        Assert.True(Diagnosis.Of(sample).All(condition => condition.Kind != kind), why);
        Assert.True(Diagnosis.CannotTell(sample, kind), why);
    }

    [Theory, MemberData(nameof(EveryKind))]
    public void With_every_answer_everything_can_be_told(ConditionKind kind)
    {
        Assert.False(Diagnosis.CannotTell(AllWell(), kind));
        // Messages on their way say nothing about orders when none of them is late.
        Assert.False(Diagnosis.CannotTell(AllWell() with { Queues = Queues(billing: 40, progress: 2, notices: 3) }, kind));
        Assert.False(Diagnosis.CannotTell(Late(), kind));
        Assert.False(Diagnosis.CannotTell(NotTold(), kind));
    }

    public static TheoryData<ConditionKind> EveryKind => [.. Enum.GetValues<ConditionKind>()];

    [Fact]
    public void The_events_of_new_orders_say_nothing_about_a_notice()
    {
        var sample = NotTold() with { Orders = NotTold().Orders! with { EventsToSend = 1, EventsToSendSince = Now } };

        Assert.Equal([ConditionKind.LostNotices, ConditionKind.EventsNotSent], Diagnosis.Of(sample).Select(condition => condition.Kind));
    }

    [Fact]
    public void The_worst_comes_first_and_gives_the_screen_its_colour()
    {
        var sample = AllWell() with
        {
            Services = Services(billing: null, notifier: new ServiceHealth(new Wait(Now, "DatabaseUnavailableException"))),
            Orders = null,
            Queues = [.. Queues(billing: 2), Unread],
            Failures = Failures(Group("billing-ordercreated", "X", open: 1, Now, resent: 1))
        };

        Assert.Equal(
            [
                (ConditionKind.OrdersRefused, Severity.Fault),
                (ConditionKind.ServiceDown, Severity.Fault),
                (ConditionKind.Failures, Severity.Fault),
                (ConditionKind.Waiting, Severity.Caution),
                (ConditionKind.UnreadFailures, Severity.Caution),
                (ConditionKind.Resending, Severity.Active)
            ],
            Diagnosis.Of(sample).Select(condition => (condition.Kind, condition.Severity)));
    }

    [Theory]
    [InlineData(12, 0, 0, 0, 0, 12)]
    [InlineData(12, 12, 0, 12, 0, 0)]
    [InlineData(12, 5, 3, 5, 3, 4)]
    // The console has not heard yet that these were charged, and order-api already has.
    [InlineData(4, 12, 0, 4, 0, 0)]
    [InlineData(4, 3, 9, 3, 1, 0)]
    public void Every_accepted_order_is_counted_exactly_once(
        int unsettled, int failed, int givenUp, int failing, int discarded, int waiting)
    {
        var orders = Totals() with { Accepted = 20 + unsettled, Charged = 19, Declined = 1, Waiting = unsettled };

        var line = OrdersLine.Of(orders, Failures() with { OrdersFailing = failed, OrdersDiscarded = givenUp });

        Assert.Equal(new OrdersLine(20 + unsettled, 19, 1, failing, discarded, waiting, 0), line);
        Assert.Equal(line.Accepted, line.Charged + line.Declined + line.Failing + line.Discarded + line.Waiting);
    }

    [Fact]
    public void Without_the_failures_nobody_can_say_which_orders_are_failing() =>
        Assert.Equal(
            new OrdersLine(32, 19, 1, Failing: null, Discarded: null, Waiting: null, 0),
            OrdersLine.Of(Totals() with { Accepted = 32, Charged = 19, Declined = 1, Waiting = 12 }, failures: null));

    static Sample AllWell() => new(Now, Queues(), Services(), Totals(), Failures());

    static Sample Late() => AllWell() with { Orders = Totals() with { Waiting = 2, Overdue = [Order, Another] } };

    static Sample NotTold() => AllWell() with { Orders = Totals() with { Charged = 2, OverdueNotices = [Order, Another] } };

    static readonly QueueDepth Unread = new("billing-ordercreated_error", 1, 0, 0);

    static QueueDepth[] Queues(int billing = 0, int billingConsumers = 1, int progress = 0, int notices = 0) =>
    [
        new("orders-progress", progress, 0, 1),
        new("billing-ordercreated", billing, 0, billingConsumers),
        new("notifier-billingcompleted", 0, notices, 1)
    ];

    static Dictionary<string, ServiceHealth?> Services() => Services(new ServiceHealth());

    static Dictionary<string, ServiceHealth?> Services(ServiceHealth? billing, ServiceHealth? notifier = null) => new()
    {
        ["order-api"] = new ServiceHealth(),
        ["billing-worker"] = billing,
        ["notifier-worker"] = notifier ?? new ServiceHealth()
    };

    static OrderTotals Totals() => new(0, 0, 0, 0, [], [], 0, null);

    static StoredFailures Failures(params FailureGroup[] groups) => new(groups, new HashSet<Guid>(), 0, 0, 0);

    static FailureGroup Group(string queue, string error, int open, DateTimeOffset since, int resent = 0) =>
        new(queue, error, open, resent, since, since, 120 * open);
}
