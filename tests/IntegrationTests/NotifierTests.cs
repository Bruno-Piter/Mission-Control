using IntegrationTests.Support;
using OrderApi.Data;
using Shared.Contracts;

namespace IntegrationTests;

public sealed class NotifierTests
{
    [Fact]
    public async Task Ten_events_for_one_order_leave_one_notice()
    {
        await using var sandbox = await Sandbox.Create();
        var notified = await sandbox.Subscribe<CustomerNotified>();
        await sandbox.StartNotifier();
        var charge = new BillingCompleted(Guid.CreateVersion7(), "ana", 120, "ch_1", DateTimeOffset.UtcNow);

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => sandbox.Publish(charge)));

        // One event per delivery, all of them read from the same row.
        Assert.Single((await notified.Wait(10)).Distinct());
        Assert.Equal(1, await sandbox.Scalar<long>("notices", "SELECT count(*) FROM notices"));
    }

    [Fact]
    public async Task An_order_goes_all_the_way_to_the_notice()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartNotifier();
        await sandbox.StartBilling();
        var orders = await sandbox.StartOrders();
        var id = Guid.CreateVersion7();

        await orders.PutOrder(id);

        await Eventually.Is(async () => (await orders.GetOrder(id)).Status is OrderStatus.Notified, () => "the customer to be notified");
        Assert.Equal([StepKind.Charged, StepKind.Notified], (await orders.GetOrder(id)).Steps.Select(step => step.Kind));
    }

    [Fact]
    public async Task Events_that_repeat_or_arrive_out_of_order_end_in_the_same_place()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        var now = DateTimeOffset.UtcNow;
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.CreateVersion7()).ToArray();
        foreach (var id in ids)
            await orders.PutOrder(id);

        object Charged(Guid id) => new BillingCompleted(id, "ana", 120, "ch_1", now);
        object Notified(Guid id) => new CustomerNotified(id, now.AddSeconds(1));
        object[][] sequences =
        [
            [Charged(ids[0]), Notified(ids[0])],
            [Notified(ids[1]), Charged(ids[1])],
            [Charged(ids[2]), Notified(ids[2]), Notified(ids[2]), Charged(ids[2])]
        ];
        await Task.WhenAll(sequences.Select(async sequence =>
        {
            foreach (var message in sequence)
                await sandbox.Publish(message);
        }));

        await Eventually.Is(async () => await sandbox.Depth("orders-progress") == 0 && (await orders.GetTotals()) is { Waiting: 0, ToNotify: 0 }, () => "every event to be read");
        foreach (var id in ids)
        {
            var order = await orders.GetOrder(id);
            Assert.Equal(OrderStatus.Notified, order.Status);
            Assert.Equal([StepKind.Charged, StepKind.Notified], order.Steps.Select(step => step.Kind));
        }
        Assert.Null(await sandbox.Depth("orders-progress_error"));
    }
}
