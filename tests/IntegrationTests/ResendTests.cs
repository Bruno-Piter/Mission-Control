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

        await console.Resend(failure.Id).Accepted();

        await Eventually.Is(async () => (await console.GetFailure(failure.Id)).Events.Count == 3, () => "the second failure");
        Assert.Equal(
            [FailureEventKind.Failed, FailureEventKind.Resent, FailureEventKind.Failed],
            (await console.GetFailure(failure.Id)).Events.Select(e => e.Kind));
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
        await Eventually.Is(
            async () => await sandbox.Scalar<long>("console", "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 1,
            () => "the second failure to wait for the row");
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
    public async Task A_resent_message_survives_a_broker_restart_and_carries_nothing_from_the_failure()
    {
        await using var sandbox = await Sandbox.Create();
        var (console, failure) = await AFailureWithBillingStopped(sandbox);
        var messageId = (await console.GetFailure(failure.Id)).MessageKey;

        await console.Finished(await console.Resend(failure.Id).Accepted());

        var message = await sandbox.Take(Queue);
        Assert.NotNull(message);
        Assert.Equal((DeliveryModes.Persistent, messageId), (message.BasicProperties.DeliveryMode, message.BasicProperties.MessageId));
        Assert.DoesNotContain(message.BasicProperties.Headers!.Keys, header => header.StartsWith("MT-Fault", StringComparison.Ordinal));
        Assert.Contains("MT-Activity-Id", message.BasicProperties.Headers!.Keys);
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
        await console.Resend(failure.Id).Accepted();
        await stall.Reached;
        await console.StopAsync();
        console = await sandbox.StartConsole();

        await Eventually.Is(async () => (await console.GetFailure(failure.Id)).Status is FailureStatus.Done, () => "the failure to be closed");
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
