using System.Net;
using AdminApi.Orders;
using IntegrationTests.Support;
using PaymentSimulator;

namespace IntegrationTests;

public sealed class OrderStoryTests
{
    [Fact]
    public async Task It_has_what_each_service_knows_about_the_order_in_the_order_it_happened()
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
