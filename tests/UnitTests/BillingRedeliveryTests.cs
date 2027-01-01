using BillingWorker;
using BillingWorker.Data;
using MassTransit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Shared.Contracts;

namespace UnitTests;

public sealed class BillingRedeliveryTests : IDisposable
{
    readonly SqliteConnection _connection = new("Data Source=:memory:");
    readonly DbContextOptions<BillingDbContext> _options;
    readonly List<BillingCompleted> _published = [];
    bool _workerDiesBeforePublishing;

    public BillingRedeliveryTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<BillingDbContext>().UseSqlite(_connection).Options;
        using var db = new BillingDbContext(_options);
        db.Database.EnsureCreated();
    }

    // Today: the redelivery finds the charge, takes it for a duplicate and returns.
    // The order is charged and nobody downstream ever hears about it.
    [Fact]
    public async Task A_worker_that_dies_after_charging_never_publishes_the_event()
    {
        var order = new OrderCreated("order-1", "ana", 10, DateTimeOffset.UnixEpoch, "trace-1");

        _workerDiesBeforePublishing = true;
        await Assert.ThrowsAsync<IOException>(() => Deliver(order));

        _workerDiesBeforePublishing = false;
        await Deliver(order);

        await using var db = new BillingDbContext(_options);
        Assert.Equal(1, await db.ProcessedOrders.CountAsync(TestContext.Current.CancellationToken));
        Assert.Empty(_published);
    }

    async Task Deliver(OrderCreated order)
    {
        await using var db = new BillingDbContext(_options);

        var context = Substitute.For<ConsumeContext<OrderCreated>>();
        context.Message.Returns(order);

        var publisher = Substitute.For<IPublishEndpoint>();
        publisher.Publish(Arg.Any<BillingCompleted>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (_workerDiesBeforePublishing)
                throw new IOException("the process is gone");

            _published.Add(call.Arg<BillingCompleted>());
            return Task.CompletedTask;
        });

        await new OrderCreatedConsumer(db, publisher).Consume(context);
    }

    public void Dispose() => _connection.Dispose();
}
