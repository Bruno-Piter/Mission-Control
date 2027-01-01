using System.Net;
using AdminApi.Orders;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderApi.Data;
using PaymentSimulator;
using Shared.Contracts;

namespace IntegrationTests;

public sealed class OrderStoryTests
{
    [Fact]
    public async Task The_story_of_an_order_shows_what_each_service_did_by_time()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        await sandbox.StartBilling();
        await sandbox.StartNotifier();
        var wire = sandbox.WireToBroker();
        var console = await sandbox.StartConsole(broker: wire);
        sandbox.Provider.Scenario = Scenario.ContractChanged;
        var id = Guid.CreateVersion7();
        Task<OrderStory> Story() => console.Read<OrderStory>($"api/orders/{id}");

        await orders.PutOrder(id);
        await console.Resend(await console.OnlyGroup(open: 1)).Accepted();
        await Eventually.Is(async () => (await Story()).Events.Count == 4, () => "the charge to fail again");

        // From here on the order is charged long before the console hears that the broker has the message.
        wire.Lag = TimeSpan.FromSeconds(1);
        sandbox.Provider.Scenario = Scenario.Normal;
        var group = await console.OnlyGroup(open: 1);
        await console.Resend(group).Accepted();
        await Eventually.Is(async () => await console.GetGroups() is [] && (await Story()).Status == "notified", () => "the end of the story");
        wire.Lag = TimeSpan.Zero;

        var story = await Story();
        Assert.Equal(["accepted", "failed", "resent", "failed", "resent", "charged", "notified"], story.Events.Select(e => e.Kind));
        Assert.Equal(("billing-ordercreated", group.ErrorType), (story.Events[1].Failure!.Queue, story.Events[1].Failure!.ErrorType));
        Assert.EndsWith((await orders.GetOrder(id)).TraceId!, story.Trace!.ToString());
    }

    [Fact]
    public async Task An_update_that_failed_says_when_it_went_through()
    {
        await using var sandbox = await Sandbox.Create();
        var defect = new BrokenWrites();
        var orders = await sandbox.StartOrders(builder => builder.Services.ConfigureDbContext<OrdersDbContext>(options => options.AddInterceptors(defect)));
        var console = await sandbox.StartConsole();
        var id = Guid.CreateVersion7();
        await orders.PutOrder(id);

        defect.Broken = true;
        await sandbox.Publish(new BillingCompleted(id, "ana", 120, "ch_1", DateTimeOffset.UtcNow));
        var group = await console.OnlyGroup(open: 1);
        defect.Broken = false;
        await console.Resend(group).Accepted();
        await Eventually.Is(async () => await console.GetGroups() is [], () => "the update to go through");

        var story = await console.Read<OrderStory>($"api/orders/{id}");
        Assert.Equal(["accepted", "charged", "failed", "resent", "done"], story.Events.Select(e => e.Kind));
    }

    [Fact]
    public async Task An_order_that_does_not_exist_is_not_the_same_as_one_that_cannot_be_read()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        var console = await sandbox.StartConsole();

        using var unknown = await console.Get($"api/orders/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        await orders.StopAsync();
        using var unreadable = await console.Get($"api/orders/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unreadable.StatusCode);
    }
}
