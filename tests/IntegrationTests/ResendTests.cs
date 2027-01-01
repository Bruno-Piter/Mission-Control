using AdminApi.Data;
using AdminApi.Failures;
using IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NotifierWorker.Data;
using OrderApi.Data;
using PaymentSimulator;
using RabbitMQ.Client;
using Shared.Contracts;

namespace IntegrationTests;

/// <summary>What happens to one message that somebody puts back in its queue.</summary>
public sealed class ResendTests
{
    const string Queue = "billing-ordercreated";
    const string ErrorQueue = "billing-ordercreated_error";

    [Fact]
    public async Task A_resent_message_finishes_the_order_in_the_same_trace_and_without_a_second_charge()
    {
        await using var sandbox = await Sandbox.Create();
        var completed = await sandbox.Subscribe<BillingCompleted>();
        await sandbox.StartBilling();
        var orders = await sandbox.StartOrders();
        var console = await sandbox.StartConsole();
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        var id = Guid.CreateVersion7();
        await orders.PutOrder(id);
        var failure = await OnlyFailure(console);

        sandbox.Provider.Scenario = Scenario.Normal;
        await console.Resend(failure.Id).Accepted();

        await Eventually.Is(async () => (await console.GetFailure(failure.Id)).Status is FailureStatus.Done, () => "the failure to be closed");
        Assert.Equal(
            [FailureEventKind.Failed, FailureEventKind.Resent, FailureEventKind.Done],
            (await console.GetFailure(failure.Id)).Events.Select(e => e.Kind));
        await Eventually.Is(async () => (await orders.GetOrder(id)).Status is OrderStatus.Charged, () => "the order to be charged");

        // The provider had charged on the first attempt, before answering something unreadable.
        Assert.Equal(new LedgerTotals(Calls: 2, Charged: 1, DoubleCharges: 0), sandbox.Ledger);
        await completed.Wait(1);
        Assert.Equal((await orders.GetOrder(id)).TraceId, Assert.Single(completed.Traces));
    }

    [Fact]
    public async Task A_message_that_fails_again_reopens_its_own_failure()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());
        var failure = await OnlyFailure(console);
        var before = await console.GetFailure(failure.Id);

        await console.Resend(failure.Id).Accepted();

        await Eventually.Is(async () => (await console.GetFailure(failure.Id)).Events.Count == 3, () => "the second failure");
        var after = await console.GetFailure(failure.Id);
        Assert.Equal([FailureEventKind.Failed, FailureEventKind.Resent, FailureEventKind.Failed], after.Events.Select(e => e.Kind));
        Assert.NotEqual(before.Headers["MT-Fault-Timestamp"], after.Headers["MT-Fault-Timestamp"]);
        Assert.Equal((failure.Id, FailureStatus.Open, 2), await OnlyFailure(console) is var again ? (again.Id, again.Status, again.TimesFailed) : default);
    }

    [Fact]
    public async Task A_message_that_fails_again_before_its_resend_is_noted_down_still_reopens()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var stall = new StallsWhileResending(after: 0);
        var console = await sandbox.StartConsole(builder => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(stall)));
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());
        var failure = await OnlyFailure(console);

        await console.Resend(failure.Id).Accepted();
        await stall.Reached;
        await sandbox.SomebodyWaitsForARow("console");
        stall.Release();

        await Eventually.Is(async () => await OnlyFailure(console) is { Status: FailureStatus.Open, TimesFailed: 2 }, () => "the failure to be open again");
    }

    [Fact]
    public async Task A_failure_whose_queue_is_gone_stays_open()
    {
        await using var sandbox = await Sandbox.Create();
        var (console, failure) = await AFailureWithBillingStopped(sandbox);
        await sandbox.Delete(Queue);

        var resend = await console.Finished(await console.Resend(failure.Id).Accepted());

        Assert.Equal((0, 1), (resend.Sent, resend.Refused));
        Assert.Equal(FailureStatus.Open, (await OnlyFailure(console)).Status);
    }

    [Fact]
    public async Task A_resent_message_is_persistent_and_carries_nothing_from_the_failure()
    {
        await using var sandbox = await Sandbox.Create();
        var (console, failure) = await AFailureWithBillingStopped(sandbox);
        var messageId = (await console.GetFailure(failure.Id)).MessageKey;

        await console.Finished(await console.Resend(failure.Id).Accepted());

        var message = await sandbox.Take(Queue);
        Assert.NotNull(message);
        Assert.Equal((DeliveryModes.Persistent, messageId), (message.BasicProperties.DeliveryMode, message.BasicProperties.MessageId));
        // The last one is how the client library tells its confirmations apart.
        Assert.Equal(
            ["MC-Failure-Id", "MC-Times-Resent", "MT-Activity-Id", "x-dotnet-pub-seq-no"],
            message.BasicProperties.Headers!.Keys.Order());
    }

    [Fact]
    public async Task Resending_reaches_only_the_service_that_failed()
    {
        await using var sandbox = await Sandbox.Create();
        var others = await sandbox.Subscribe<BillingCompleted>();
        var notified = await sandbox.Subscribe<CustomerNotified>();
        var defect = new BrokenWrites();
        await sandbox.StartNotifier(builder => builder.Services.ConfigureDbContext<NoticesDbContext>(options => options.AddInterceptors(defect)));
        var console = await sandbox.StartConsole();
        defect.Broken = true;
        await sandbox.Publish(new BillingCompleted(Guid.CreateVersion7(), "ana", 120, "ch_1", DateTimeOffset.UtcNow));
        var failure = await OnlyFailure(console);

        defect.Broken = false;
        await console.Resend(failure.Id).Accepted();

        await notified.Wait(1);
        Assert.Single(others.Received);
    }

    [Fact]
    public async Task A_message_that_was_processed_closes_its_failure_even_if_the_note_about_the_resend_was_lost()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.Subscribe<BillingCompleted>();
        await sandbox.StartBilling();
        var stall = new StallsWhileResending(after: 0);
        var console = await sandbox.StartConsole(builder => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(stall)));
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());
        var failure = await OnlyFailure(console);

        sandbox.Provider.Scenario = Scenario.Normal;
        var resend = await console.Resend(failure.Id).Accepted();
        await stall.Reached;
        // Billing has processed it, and the answer is waiting for the row that the resend holds.
        await sandbox.SomebodyWaitsForARow("console");
        await console.StopAsync();
        console = await sandbox.StartConsole();

        Assert.Equal((0, 1), await console.Finished(resend) is var end ? (end.Sent, end.Skipped) : default);
        Assert.Equal([FailureEventKind.Failed, FailureEventKind.Done], (await console.GetFailure(failure.Id)).Events.Select(e => e.Kind));
    }

    [Fact]
    public async Task What_arrives_late_about_an_earlier_resend_changes_nothing()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());
        var failure = await OnlyFailure(console);
        var body = await sandbox.Scalar<byte[]>("console", "SELECT body FROM failures");
        var messageId = (await console.GetFailure(failure.Id)).MessageKey;
        await console.Resend(failure.Id).Accepted();
        await Eventually.Is(async () => (await console.GetFailure(failure.Id)).Events.Count == 3, () => "the second failure");
        await billing.StopAsync();
        await console.Finished(await console.Resend(failure.Id).Accepted());

        // The very first failure, delivered again, and then the news that the first resend went well.
        await sandbox.Send(ErrorQueue, body, new() { MessageId = messageId });
        await sandbox.Publish(new MessageReprocessed(failure.Id, 1, DateTimeOffset.UtcNow));

        await Eventually.Is(async () => await sandbox.Left(ErrorQueue, "console-reprocessed") == 0, () => "both to be read");
        var after = await console.GetFailure(failure.Id);
        Assert.Equal(FailureStatus.Resent, after.Status);
        Assert.Equal(
            [FailureEventKind.Failed, FailureEventKind.Resent, FailureEventKind.Failed, FailureEventKind.Resent],
            after.Events.Select(e => e.Kind));
    }

    [Fact]
    public async Task The_work_is_done_even_if_the_console_cannot_be_told()
    {
        await using var sandbox = await Sandbox.Create();
        var completed = await sandbox.Subscribe<BillingCompleted>();
        var (console, failure) = await AFailureWithBillingStopped(sandbox);
        await console.Finished(await console.Resend(failure.Id).Accepted());
        await console.StopAsync();
        await sandbox.Delete("console-reprocessed");
        await sandbox.Delete(ErrorQueue);

        sandbox.Provider.Scenario = Scenario.Normal;
        await sandbox.StartBilling();

        await completed.Wait(1);
        await Eventually.Is(() => sandbox.Log.Has("the console was not told"), () => "billing to give up on telling");
        await Eventually.Is(async () => await sandbox.Left(Queue) == 0, () => "the message to leave the queue");
        Assert.Null(await sandbox.Depth(ErrorQueue));
    }

    static async Task<(WebApplication Console, FailureItem Failure)> AFailureWithBillingStopped(Sandbox sandbox)
    {
        var billing = await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await sandbox.Publish(AnOrder());
        var failure = await OnlyFailure(console);
        await billing.StopAsync();
        return (console, failure);
    }

    static async Task<FailureItem> OnlyFailure(WebApplication console) =>
        Assert.Single(await console.GetMessages(await console.OnlyGroup(open: 1)));

    static OrderCreated AnOrder() => new(Guid.CreateVersion7(), "ana", 120, "card", DateTimeOffset.UtcNow);
}
