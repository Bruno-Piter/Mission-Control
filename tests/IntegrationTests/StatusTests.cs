using System.Net;
using AdminApi.Broker;
using AdminApi.Data;
using AdminApi.Situation;
using IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NotifierWorker.Data;
using OrderApi.Data;
using PaymentSimulator;

namespace IntegrationTests;

/// <summary>What the console says about the whole system, with the system really in that state.</summary>
public sealed class StatusTests
{
    static readonly TimeProvider Clock = new FastClock();

    [Fact]
    public async Task With_everything_working_nothing_is_shown_and_every_order_has_its_place()
    {
        await using var sandbox = await Sandbox.Create();
        var (orders, _, console) = await StartEverything(sandbox);

        await PutOrders(2, orders);
        await orders.PutOrder(Guid.CreateVersion7(), OrdersClient.AnOrder with { PaymentMethod = Ledger.DeclinedCard });

        await Eventually.Is(
            async () => (await console.GetStatus()).Orders == new OrdersLine(Accepted: 3, Charged: 2, Declined: 1, 0, 0, 0, 0),
            () => "two orders charged and one declined");
        // The last notice may still be on its way when the last charge is counted.
        await Eventually.Is(
            async () => (await console.GetStatus()).Stages.All(stage => stage is { Alive: true, Ready: 0, InProgress: 0 }),
            () => "every queue to be empty");
        await console.Shows();
    }

    [Fact]
    public async Task A_provider_outage_is_a_wait_and_a_dead_worker_is_a_fault_even_after_a_restart_of_the_console()
    {
        await using var sandbox = await Sandbox.Create();
        var (orders, billing, console) = await StartEverything(sandbox);
        sandbox.Provider.Scenario = Scenario.Offline;
        await PutOrders(3, orders);

        var waiting = Assert.Single((await console.Shows(ConditionKind.Waiting)).Conditions);
        Assert.Equal((Severity.Caution, "billing-worker", "ProviderUnavailableException"), (waiting.Severity, waiting.Subject, waiting.Reason));

        await billing.StopAsync();
        var down = Assert.Single((await console.Shows(ConditionKind.ServiceDown)).Conditions);
        Assert.Equal((Severity.Fault, "billing-worker", 3), (down.Severity, down.Subject, down.Count));

        await console.StopAsync();
        console = await sandbox.StartConsole(Hurry);

        // At once: it was already known, so there is no reason to wait and see.
        var status = await console.GetStatus();
        Assert.Equal(ConditionKind.ServiceDown, Assert.Single(status.Conditions).Kind);
        // PostgreSQL keeps microseconds.
        Assert.Equal(down.Since!.Value, status.Conditions[0].Since!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Contains(status.History!.Occurrences, past => past is { Kind: ConditionKind.Waiting, EndedAt: not null });
    }

    [Fact]
    public async Task An_order_saved_without_its_event_is_noticed()
    {
        const int count = 120;
        await using var sandbox = await Sandbox.Create();
        var (_, _, console) = await StartEverything(sandbox);

        await sandbox.Scalar<Guid>("orders",
            $"""
            INSERT INTO orders (id, customer_id, amount, payment_method, accepted_at)
            SELECT uuidv7(), 'ana', 120, 'card', now() - interval '2 minutes' FROM generate_series(1, {count}) RETURNING id
            """);

        var lost = Assert.Single((await console.Shows(ConditionKind.LostOrders)).Conditions);
        Assert.Equal(count, lost.Count);
        // There is no message to look at, so the order is where to start.
        Assert.Equal(1, await sandbox.Scalar<long>("orders", $"SELECT count(*) FROM orders WHERE id = '{lost.Order}'"));
    }

    [Fact]
    public async Task A_customer_who_was_charged_and_never_told_is_noticed()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        await sandbox.StartBilling();
        var (forgotten, failed) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        Task Charged(Guid id) => Eventually.Is(async () => (await orders.GetOrder(id)).Status is OrderStatus.Charged, () => "the order to be charged");

        // The broker takes this event because order-api has a queue for it. The notifier has none yet, and never gets a copy.
        await orders.PutOrder(forgotten);
        await Charged(forgotten);
        var defect = new BrokenWrites();
        await sandbox.StartNotifier(builder => builder.Services.ConfigureDbContext<NoticesDbContext>(options => options.AddInterceptors(defect)));
        var console = await sandbox.StartConsole(Hurry);
        defect.Broken = true;
        await orders.PutOrder(failed);
        await Charged(failed);
        await console.Shows(ConditionKind.Failures);
        await sandbox.Scalar<Guid>("orders", "UPDATE order_steps SET at = at - interval '2 minutes' RETURNING order_id");

        // Both are late, and one of them has a failure that says why.
        var lost = (await console.Shows(ConditionKind.Failures, ConditionKind.LostNotices)).Conditions[1];
        Assert.Equal((1, forgotten), (lost.Count, lost.Order));
    }

    [Fact]
    public async Task An_order_api_without_its_database_is_up_and_takes_no_orders()
    {
        await using var sandbox = await Sandbox.Create();
        var wire = sandbox.WireToDatabase();
        var orders = await sandbox.StartOrders(database: wire);
        await sandbox.StartBilling();
        await sandbox.StartNotifier();
        var console = await sandbox.StartConsole(Hurry);
        await console.Shows();

        wire.Cut();

        var status = await console.Shows(ConditionKind.OrdersRefused);
        Assert.True(status.Stages[0].Alive);
        Assert.Null(status.Orders);
        Assert.Equal(HttpStatusCode.InternalServerError, (await orders.PutOrder(Guid.CreateVersion7())).StatusCode);
    }

    [Fact]
    public async Task Without_the_broker_the_queues_are_unknown_and_the_events_are_counted()
    {
        await using var sandbox = await Sandbox.Create();
        var (amqp, management) = (sandbox.WireToBroker(), sandbox.WireToManagement());
        var orders = await sandbox.StartOrders(broker: amqp);
        await sandbox.StartBilling();
        await sandbox.StartNotifier();
        var console = await sandbox.StartConsole(Hurry, management: management);

        amqp.Cut();
        management.Cut();
        await PutOrders(2, orders);

        await Eventually.Is(async () => (await console.Shows(ConditionKind.BrokerDown)).Conditions[0].Count == 2, () => "two events waiting for the broker");
        Assert.All((await console.GetStatus()).Stages, stage => Assert.Null(stage.Ready));
    }

    [Fact]
    public async Task What_came_and_went_while_its_own_database_was_away_is_in_the_history_afterwards()
    {
        await using var sandbox = await Sandbox.Create();
        var wire = sandbox.WireToDatabase();
        var (orders, _, console) = await StartEverything(sandbox, database: wire);

        wire.Cut();
        var blind = await console.Shows(ConditionKind.DatabaseDown);
        Assert.Null(blind.Groups);
        Assert.Equal(new OrdersLine(0, 0, 0, Failing: null, Discarded: null, Waiting: null, 0), blind.Orders);
        sandbox.Provider.Scenario = Scenario.Offline;
        await PutOrders(1, orders);
        await console.Shows(ConditionKind.DatabaseDown, ConditionKind.Waiting);
        sandbox.Provider.Scenario = Scenario.Normal;
        await console.Shows(ConditionKind.DatabaseDown);
        wire.Restore();

        var past = (await console.Shows()).History!.Occurrences;
        Assert.Contains(past, occurrence => occurrence is { Kind: ConditionKind.DatabaseDown, EndedAt: not null });
        Assert.Contains(past, occurrence => occurrence is { Kind: ConditionKind.Waiting, EndedAt: not null });
    }

    [Fact]
    public async Task What_could_not_be_written_down_at_the_time_is_in_the_history_afterwards()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        await sandbox.StartBilling();
        await sandbox.StartNotifier();
        // A full disk does this: everything can be read, and nothing saved.
        var defect = new BrokenWrites();
        var console = await sandbox.StartConsole(
            builder => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(defect)));

        defect.Broken = true;
        sandbox.Provider.Scenario = Scenario.Offline;
        await PutOrders(1, orders);
        await console.Shows(ConditionKind.Waiting);
        sandbox.Provider.Scenario = Scenario.Normal;
        await console.Shows();
        defect.Broken = false;

        await Eventually.Is(
            async () => (await console.GetStatus()).History?.Occurrences.Any(past => past is { Kind: ConditionKind.Waiting, EndedAt: not null }) is true,
            () => "the wait in the history");
    }

    [Fact]
    public async Task A_database_that_accepts_connections_and_never_answers_is_down_too()
    {
        await using var sandbox = await Sandbox.Create();
        var wire = sandbox.WireToDatabase();
        var (orders, _, console) = await StartEverything(sandbox, database: wire);
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await PutOrders(2, orders);
        await Eventually.Is(async () => (await console.Shows(ConditionKind.Failures)).Conditions[0].Count == 2, () => "two failures");

        wire.Lag = TimeSpan.FromHours(1);

        // The failures did not go away because nobody can read them.
        var status = await console.Shows(ConditionKind.DatabaseDown, ConditionKind.Failures);
        Assert.Equal(2, status.Conditions[1].Count);
        // The console goes on looking at the rest, and does not knock again at every look.
        var (at, opened) = (DateTime.UtcNow, wire.Opened);
        await console.LooksAgain(8);
        Assert.InRange(DateTime.UtcNow - at, TimeSpan.Zero, TimeSpan.FromSeconds(12));
        Assert.InRange(wire.Opened - opened, 0, 2);

        wire.Lag = TimeSpan.Zero;
        wire.Cut();
        wire.Restore();
        await console.Shows(ConditionKind.Failures);
    }

    [Fact]
    public async Task A_problem_that_comes_back_keeps_the_worst_it_got_to()
    {
        await using var sandbox = await Sandbox.Create();
        var console = await sandbox.StartConsole();
        await using var scope = console.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConsoleDbContext>();
        Occurrence Failures(int count, DateTimeOffset? endedAt = null) => new()
        {
            Kind = ConditionKind.Failures,
            Subject = Stage.Billing.Queue,
            StartedAt = DateTimeOffset.UnixEpoch,
            EndedAt = endedAt,
            Count = count
        };

        await db.Keep(Failures(12, DateTimeOffset.UnixEpoch.AddHours(1)));
        // Only the oldest one fails again after a resend, so it counts from the same moment.
        await db.Keep(Failures(1));

        var row = await db.Occurrences.AsNoTracking().SingleAsync(occurrence => occurrence.Kind == ConditionKind.Failures);
        Assert.Equal((12, null), (row.Count, row.EndedAt));
    }

    [Fact]
    public async Task The_count_of_a_queue_includes_the_message_that_just_arrived()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        await billing.StopAsync();

        foreach (var sent in Enumerable.Range(1, 3))
        {
            await sandbox.Send(Stage.Billing.Queue, [1]);

            var queues = await console.Services.GetRequiredService<ManagementApi>().Queues(CancellationToken.None);
            Assert.Equal(sent, queues.Single(queue => queue.Name == Stage.Billing.Queue).MessagesReady);
        }
    }

    static async Task<(WebApplication Orders, WebApplication Billing, WebApplication Console)> StartEverything(Sandbox sandbox, Wire? database = null)
    {
        var orders = await sandbox.StartOrders();
        var billing = await sandbox.StartBilling();
        await sandbox.StartNotifier();
        var console = await sandbox.StartConsole(Hurry, database: database);

        // Until the broker mentions them, they look disconnected, and this clock has no patience for that.
        var management = console.Services.GetRequiredService<ManagementApi>();
        await Eventually.Is(
            async () => (await management.Queues(CancellationToken.None)).Count(queue => queue.Consumers > 0) >= Stage.All.Count,
            () => "the broker to mention every consumer");
        return (orders, billing, console);
    }

    static void Hurry(WebApplicationBuilder builder) => builder.Services.AddSingleton(Clock);

    static async Task PutOrders(int count, WebApplication orders)
    {
        foreach (var _ in Enumerable.Range(0, count))
            await orders.PutOrder(Guid.CreateVersion7());
    }
}
