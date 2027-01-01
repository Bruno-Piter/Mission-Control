using System.Text;
using AdminApi.Data;
using IntegrationTests.Support;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using PaymentSimulator;
using Shared.Contracts;

namespace IntegrationTests;

public sealed class FailureIntakeTests
{
    const string Queue = "billing-ordercreated";
    const string ErrorQueue = "billing-ordercreated_error";

    [Fact]
    public async Task Failures_with_the_same_cause_become_one_group_and_leave_the_error_queue()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var orders = await sandbox.StartOrders();
        var console = await sandbox.StartConsole();
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.CreateVersion7()).ToArray();

        foreach (var id in ids)
            await orders.PutOrder(id);

        await Eventually.Is(async () => await console.GetGroups() is [{ Open: 3 }], () => "one group with three failures");
        var group = Assert.Single(await console.GetGroups());
        Assert.Equal((Queue, "UnexpectedProviderAnswerException", 360m), (group.Queue, group.ErrorType, group.Amount));
        await Eventually.Is(async () => await sandbox.Left(ErrorQueue) == 0, () => "an empty error queue");

        var messages = await console.GetMessages(group);
        Assert.Equal(ids.Order(), messages.Select(m => m.OrderId!.Value).Order());

        // The same trace, from the request that created the order to the failure on screen.
        var failure = await console.GetFailure(messages[0].Id);
        Assert.Equal((await orders.GetOrder(failure.OrderId!.Value)).TraceId, failure.TraceId);
        Assert.Contains("\"paymentMethod\": \"card\"", failure.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_message_nobody_can_read_is_kept_like_any_other_and_blocks_nothing()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        byte[][] bodies =
        [
            [],
            [0xff, 0x00, 0xfe],
            "[]"u8.ToArray(),
            // Valid JSON, with what a PostgreSQL column does not take: a NUL, half of a surrogate pair, a number too large.
            """{"messageType":["urn:message:\u0000"],"message":"\u0000"}"""u8.ToArray(),
            """{"messageType":["urn:message:x"],"message":"\ud800"}"""u8.ToArray(),
            """{"messageType":["urn:message:x"],"message":{"amount":"10000000000000000"}}"""u8.ToArray()
        ];

        foreach (var body in bodies)
            await sandbox.Send(Queue, body, new() { Headers = new Dictionary<string, object?> { ["no\0te"] = "one\0two" } });
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());

        await Eventually.Is(async () => (await console.GetGroups()).Sum(group => group.Open) == bodies.Length + 1, () => "every message in the console");
        // These names are what the screen looks up to say what to do about each one.
        Assert.Equal(
            ["JsonException", "JsonReaderException", "UnexpectedProviderAnswerException", "UnknownMessageType"],
            (await console.GetGroups()).Select(group => group.ErrorType).Order());
        foreach (var message in (await Task.WhenAll((await console.GetGroups()).Select(console.GetMessages))).SelectMany(page => page))
            Assert.Equal(FailureStatus.Open, (await console.GetFailure(message.Id)).Status);
    }

    [Fact]
    public async Task With_the_database_away_a_failure_stays_in_its_queue_and_is_stored_once_later()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var wire = sandbox.WireToDatabase();
        await sandbox.StartConsole(database: wire);
        sandbox.Provider.Scenario = Scenario.ContractChanged;

        wire.Cut();
        await sandbox.Publish(AnOrder());
        await Eventually.Is(() => sandbox.Log.Has("could not be stored and goes back"), () => "the console to give the failure back");
        wire.Restore();

        await Eventually.Is(async () => await sandbox.Left(ErrorQueue) == 0, () => "an empty error queue");
        Assert.Equal(1, await sandbox.Scalar<long>("console", "SELECT count(*) FROM failures"));
    }

    [Fact]
    public async Task An_error_queue_that_was_deleted_is_read_again_when_the_next_failure_creates_it()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());
        await console.OnlyGroup(open: 1);

        await sandbox.Delete(ErrorQueue);
        await sandbox.Publish(AnOrder());

        await console.OnlyGroup(open: 2);
    }

    [Fact]
    public async Task Without_the_list_of_queues_the_known_ones_are_still_read()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var wire = sandbox.WireToManagement();
        var console = await sandbox.StartConsole(management: wire);
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());
        await console.OnlyGroup(open: 1);

        wire.Cut();
        await Eventually.Is(() => sandbox.Log.Has("Not reading failures"), () => "the console to miss the list");
        await sandbox.Publish(AnOrder());

        await console.OnlyGroup(open: 2);
    }

    [Fact]
    public async Task The_same_copy_delivered_twice_is_one_failure()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        var body = Encoding.UTF8.GetBytes("not an envelope");

        await sandbox.Send(Queue, body, new() { MessageId = "same" });
        await sandbox.Send(Queue, body, new() { MessageId = "same" });
        await sandbox.Send(Queue, body, new() { MessageId = "other" });

        await Eventually.Is(async () => await console.GetGroups() is [{ Open: 2 }] && await sandbox.Left(ErrorQueue) == 0, () => "two failures");
        Assert.All(await console.GetMessages((await console.GetGroups())[0]), message => Assert.Equal(1, message.TimesFailed));
    }

    [Fact]
    public async Task The_console_answers_without_the_broker()
    {
        await using var sandbox = await Sandbox.Create();
        var wire = sandbox.WireToBroker();
        wire.Cut();

        var console = await sandbox.StartConsole(
            builder => builder.Services.Configure<MassTransitHostOptions>(host => host.WaitUntilStarted = false),
            broker: wire);

        Assert.Empty(await console.GetGroups());
    }

    static OrderCreated AnOrder() => new(Guid.CreateVersion7(), "ana", 120, "card", DateTimeOffset.UtcNow);
}
