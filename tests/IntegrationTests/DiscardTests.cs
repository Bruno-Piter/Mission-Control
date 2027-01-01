using System.Net;
using System.Net.Http.Json;
using AdminApi.Data;
using AdminApi.Discarding;
using AdminApi.Failures;
using IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentSimulator;
using Shared.Contracts;

namespace IntegrationTests;

public sealed class DiscardTests
{
    const string Queue = "billing-ordercreated";

    [Fact]
    public async Task A_discarded_group_leaves_the_screen_and_comes_back_whole_when_restored()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        var group = await AGroupOfTwo(sandbox, console);
        var message = (await console.GetMessages(group))[0].Id;

        var discard = (await (await console.Discard(group)).Content.ReadFromJsonAsync<DiscardAccepted>())!;

        Assert.Equal(2, discard.Count);
        Assert.Empty(await console.GetGroups());
        await Eventually.Is(async () => await InHistory(console) is { Count: 2, Left: 2, RestoredAt: null }, () => "the discard in the history");
        // The way back is also on the page of each message, however old the discard is.
        Assert.Equal(new FailureDiscard(discard.Id, 2, DiscardReason.TestData), (await console.GetFailure(message)).Discard);

        Assert.Equal(HttpStatusCode.NoContent, (await console.Post($"api/discards/{discard.Id}/restore")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await console.Post($"api/discards/{discard.Id}/restore")).StatusCode);

        Assert.Equal(group, await console.OnlyGroup(open: 2));
        await Eventually.Is(async () => await InHistory(console) is { RestoredAt: not null }, () => "the restore in the history");
        Assert.Equal(
            [(FailureEventKind.Failed, group.ErrorType), (FailureEventKind.Discarded, "testData"), (FailureEventKind.Restored, null)],
            (await console.GetFailure(message)).Events.Select(e => (e.Kind, e.Detail)));
    }

    [Fact]
    public async Task A_message_discarded_before_its_turn_is_not_sent()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var wire = sandbox.WireToBroker();
        var console = await sandbox.StartConsole(broker: wire);
        var group = await AGroupOfTwo(sandbox, console);
        await billing.StopAsync();

        wire.Cut();
        var resend = await console.Resend(group).Accepted();
        Assert.Equal(HttpStatusCode.OK, (await console.Discard(group)).StatusCode);
        wire.Restore();

        var end = await console.Finished(resend);
        Assert.Equal((0, 2), (end.Sent, end.Skipped));
        Assert.Equal(0u, await sandbox.Depth(Queue));
    }

    [Fact]
    public async Task A_discard_that_arrives_while_a_message_is_leaving_is_refused()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var stall = new StallsWhileResending(after: 0);
        var console = await sandbox.StartConsole(builder => builder.Services.ConfigureDbContext<ConsoleDbContext>(options => options.AddInterceptors(stall)));
        var group = await AGroupOfTwo(sandbox, console);
        await billing.StopAsync();

        await console.Resend(group, limit: 1).Accepted();
        await stall.Reached;
        var discard = console.Discard(group);
        await sandbox.SomebodyWaitsForARow("console");
        stall.Release();

        Assert.Equal(HttpStatusCode.Conflict, (await discard).StatusCode);
        Assert.Equal(1, (await console.OnlyGroup(open: 1)).Resent);
    }

    [Fact]
    public async Task A_message_that_was_resent_and_never_heard_of_again_can_be_discarded()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        var group = await AGroupOfTwo(sandbox, console);
        await billing.StopAsync();
        await console.Finished(await console.Resend(group, limit: 1).Accepted());
        Assert.NotNull(await sandbox.Take(Queue));
        var lost = (await console.GetMessages(group)).Single(message => message.Status is FailureStatus.Resent);

        var answer = await console.Post($"api/failures/{lost.Id}/discard", new MessageDiscard(DiscardReason.SolvedElsewhere));

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(0, (await console.OnlyGroup(open: 1)).Resent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_discarded_on_its_way_is_settled_once_it_is_processed(bool restored)
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.Subscribe<BillingCompleted>();
        var billing = await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        var group = await AGroupOfTwo(sandbox, console);
        await billing.StopAsync();
        await console.Finished(await console.Resend(group, limit: 1).Accepted());
        var id = (await console.GetMessages(group)).Single(message => message.Status is FailureStatus.Resent).Id;
        await console.Post($"api/failures/{id}/discard", new MessageDiscard(DiscardReason.SolvedElsewhere));
        var discard = (await console.GetFailure(id)).Discard!.Id;
        if (restored)
            Assert.Equal(HttpStatusCode.NoContent, (await console.Post($"api/discards/{discard}/restore")).StatusCode);

        sandbox.Provider.Scenario = Scenario.Normal;
        await sandbox.StartBilling();

        await Eventually.Is(async () => (await console.GetFailure(id)).Status is FailureStatus.Done, () => "the failure to be closed");
        // There is nothing left to bring back, and the history does not offer it.
        Assert.Equal(HttpStatusCode.Conflict, (await console.Post($"api/discards/{discard}/restore")).StatusCode);
        await Eventually.Is(async () => await InHistory(console) is { Count: 1, Left: 0 }, () => "the history to know that it went through");
        Assert.Equal(FailureStatus.Done, (await console.GetFailure(id)).Status);
    }

    [Fact]
    public async Task A_discard_without_a_reason_is_refused()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();
        var group = await AGroupOfTwo(sandbox, console);

        var answer = await console.Post("api/discards", new { group.Queue, group.ErrorType, UpTo = group.LastFailedAt });

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        await console.OnlyGroup(open: 2);
    }

    static async Task<FailureGroup> AGroupOfTwo(Sandbox sandbox, WebApplication console)
    {
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        foreach (var _ in Enumerable.Range(0, 2))
            await sandbox.Publish(new OrderCreated(Guid.CreateVersion7(), "ana", 120, "card", DateTimeOffset.UtcNow));
        return await console.OnlyGroup(open: 2);
    }

    static async Task<DiscardOutcome?> InHistory(WebApplication console) =>
        (await console.GetStatus()).History?.Discards.SingleOrDefault();
}
