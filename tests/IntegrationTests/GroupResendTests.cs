using System.Net;
using AdminApi.Data;
using AdminApi.Failures;
using IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentSimulator;
using Shared.Contracts;

namespace IntegrationTests;

/// <summary>Resending many messages at once: which ones go, and what interrupts it.</summary>
public sealed class GroupResendTests
{
    const string Queue = "billing-ordercreated";

    [Fact]
    public async Task One_message_goes_as_a_test_and_the_rest_follows_once_it_works()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.Subscribe<BillingCompleted>();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        var group = await AGroupOf(3, sandbox, console);

        // Nothing was fixed yet.
        var test = await console.Resend(group, limit: 1).Accepted();
        await Eventually.Is(async () => await console.GetResend(test) is { Requested: 1, Sent: 1, FailedAgain: 1 }, () => "the test to fail again");
        group = await console.OnlyGroup(open: 3);

        sandbox.Provider.Scenario = Scenario.Normal;
        var all = await console.Resend(group).Accepted();

        await Eventually.Is(async () => await console.GetResend(all) is { Requested: 3, Sent: 3, Done: 3, FailedAgain: 0 }, () => "all three to be processed");
        Assert.Empty(await console.GetGroups());
        var first = await console.GetResend(test);
        Assert.Equal((0, 1), (first.Done, first.FailedAgain));
        Assert.Equal(new LedgerTotals(Calls: 7, Charged: 3, DoubleCharges: 0), sandbox.Ledger);
    }

    [Fact]
    public async Task One_message_neither_waits_behind_a_group_nor_stays_in_progress_with_it()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var wire = sandbox.WireToBroker();
        var stall = new StallsWhileResending(after: 2);
        var console = await sandbox.StartConsole(
            builder => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(stall)), broker: wire);
        var group = await AGroupOf(3, sandbox, console);
        await sandbox.Send(Queue, "not an order"u8.ToArray());
        await Eventually.Is(async () => (await console.GetGroups()).Length == 2, () => "a second group");
        var other = (await console.GetGroups()).Single(one => one.ErrorType != group.ErrorType);
        await billing.StopAsync();

        wire.Cut();
        var three = await console.Resend(group).Accepted();
        var one = await console.Resend(other).Accepted();
        wire.Restore();
        await stall.Reached;

        var (quick, slow) = (await console.GetResend(one), await console.GetResend(three));
        Assert.Equal((1, 1), (quick.Sent, slow.Sent));
        Assert.NotNull(quick.FinishedAt);
        Assert.Null(slow.FinishedAt);
        stall.Release();
        Assert.Equal(3, (await console.Finished(three)).Sent);
    }

    [Fact]
    public async Task A_resend_cut_in_half_by_a_restart_goes_on_and_nobody_pays_twice()
    {
        const int count = 6;
        await using var sandbox = await Sandbox.Create();
        await sandbox.Subscribe<BillingCompleted>();
        var billing = await sandbox.StartBilling();
        var stall = new StallsWhileResending(after: 3);
        var console = await sandbox.StartConsole(builder => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(stall)));
        var group = await AGroupOf(count, sandbox, console);
        await billing.StopAsync();

        var resend = await console.Resend(group).Accepted();
        await stall.Reached;
        await console.StopAsync();
        console = await sandbox.StartConsole();

        Assert.Equal(count, (await console.Finished(resend)).Sent);
        // The fourth was in the queue with nothing to show for it, so it went again.
        Assert.Equal(count + 1u, await sandbox.Depth(Queue));

        sandbox.Provider.Scenario = Scenario.Normal;
        await sandbox.StartBilling();
        await Eventually.Is(async () => (await console.GetResend(resend)).Done == count, () => "every message to be processed");
        await Eventually.Is(() => sandbox.Ledger.Calls >= 2 * count, () => "the provider to be asked again");
        Assert.Equal((count, 0), (sandbox.Ledger.Charged, sandbox.Ledger.DoubleCharges));
    }

    [Fact]
    public async Task Failures_that_were_not_on_screen_are_left_alone()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        var seen = await AGroupOf(2, sandbox, console);
        await PublishOrders(3, sandbox);
        await console.OnlyGroup(open: 5);
        await billing.StopAsync();

        var resend = await console.Finished(await console.Resend(seen).Accepted());

        Assert.Equal((2, 2), (resend.Requested, resend.Sent));
        // The value is of what is still open. The other two may have been charged by now.
        var left = await console.OnlyGroup(open: 3);
        Assert.Equal((2, 3 * 120), (left.Resent, left.Amount));
    }

    [Fact]
    public async Task Nothing_leaves_after_a_resend_is_stopped()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var wire = sandbox.WireToBroker();
        var console = await sandbox.StartConsole(broker: wire);
        var group = await AGroupOf(2, sandbox, console);
        await billing.StopAsync();

        wire.Cut();
        var id = await console.Resend(group).Accepted();
        Assert.Equal(HttpStatusCode.NoContent, (await console.Post($"api/resends/{id}/stop")).StatusCode);
        Assert.NotNull((await console.GetResend(id)).FinishedAt);
        wire.Restore();

        var resend = await console.Finished(id);
        Assert.Equal((0, 2), (resend.Sent, resend.Stopped));
        Assert.Equal(0u, await sandbox.Depth(Queue));
        Assert.Equal(0, (await console.OnlyGroup(open: 2)).Resent);
        Assert.Equal(HttpStatusCode.Conflict, (await console.Post($"api/resends/{id}/stop")).StatusCode);
    }

    [Fact]
    public async Task Ten_people_resending_the_same_group_send_it_once()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var wire = sandbox.WireToBroker();
        var console = await sandbox.StartConsole(broker: wire);
        var group = await AGroupOf(3, sandbox, console);
        await billing.StopAsync();

        // Without the broker the first one cannot be over before the last one asks.
        wire.Cut();
        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => console.Resend(group)));
        wire.Restore();

        Assert.Equal(9, answers.Count(answer => answer.StatusCode is HttpStatusCode.Conflict));
        await console.Finished(await Assert.Single(answers, answer => answer.StatusCode is HttpStatusCode.Accepted).Accepted());
        Assert.Equal(3u, await sandbox.Depth(Queue));
    }

    [Fact]
    public async Task Two_consoles_share_a_resend_without_sending_anything_twice()
    {
        const int count = 20;
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var stall = new StallsWhileResending(after: 0);
        var console = await sandbox.StartConsole(builder => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(stall)));
        var group = await AGroupOf(count, sandbox, console);
        await billing.StopAsync();

        // The first one holds a message while the second one sends all the others.
        var resend = await console.Resend(group).Accepted();
        await stall.Reached;
        await sandbox.StartConsole();
        await Eventually.Is(async () => (await console.GetResend(resend)).Sent == count - 1, () => "the second console to send the rest");
        stall.Release();

        Assert.Equal(count, (await console.Finished(resend)).Sent);
        Assert.Equal((uint)count, await sandbox.Depth(Queue));
    }

    [Fact]
    public async Task Two_consoles_that_send_the_last_two_messages_at_once_still_end_the_resend()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        // To each of them, the message of the other one is still pending.
        var together = new CommitsTogether(messages: 2);
        void Together(WebApplicationBuilder builder) => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(together));
        var console = await sandbox.StartConsole(Together);
        await sandbox.StartConsole(Together);
        var group = await AGroupOf(2, sandbox, console);
        await billing.StopAsync();

        var resend = await console.Resend(group).Accepted();

        Assert.Equal(2, (await console.Finished(resend)).Sent);
    }

    static async Task<FailureGroup> AGroupOf(int count, Sandbox sandbox, WebApplication console)
    {
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        await PublishOrders(count, sandbox);
        return await console.OnlyGroup(open: count);
    }

    static Task PublishOrders(int count, Sandbox sandbox) => Task.WhenAll(Enumerable.Range(0, count).Select(_ =>
        sandbox.Publish(new OrderCreated(Guid.CreateVersion7(), "ana", 120, "card", DateTimeOffset.UtcNow))));
}
