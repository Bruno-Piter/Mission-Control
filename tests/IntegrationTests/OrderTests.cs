using System.Net;
using IntegrationTests.Support;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OrderApi.Data;
using PaymentSimulator;
using Shared.Contracts;

namespace IntegrationTests;

public sealed class OrderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_accepted_without_the_broker_is_announced_when_it_comes_back(bool restarted)
    {
        await using var sandbox = await Sandbox.Create();
        var created = await sandbox.Subscribe<OrderCreated>();
        var wire = sandbox.WireToBroker();
        wire.Cut();
        Task<WebApplication> Start() => sandbox.StartOrders(
            builder => builder.Services.Configure<MassTransitHostOptions>(host => host.WaitUntilStarted = false), broker: wire);
        var orders = await Start();
        var id = Guid.CreateVersion7();

        Assert.Equal(HttpStatusCode.Accepted, (await orders.PutOrder(id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await orders.Get("health/ready")).StatusCode);
        Assert.Equal(1, (await orders.GetTotals()).EventsToSend);

        // An event kept in memory would survive the outage, and not this.
        if (restarted)
        {
            await orders.StopAsync();
            orders = await Start();
        }

        wire.Restore();

        Assert.Equal(id, Assert.Single(await created.Wait(1)).OrderId);
        await Eventually.Is(async () => (await orders.GetTotals()).EventsToSend == 0, () => "an empty outbox");
    }

    [Fact]
    public async Task An_event_that_no_queue_receives_waits_until_there_is_one()
    {
        await using var sandbox = await Sandbox.Create();
        var attempts = new CountsFailedSends();
        var orders = await sandbox.StartOrders(builder => builder.Services.AddSendObserver(_ => attempts));
        var id = Guid.CreateVersion7();

        await orders.PutOrder(id);
        await Eventually.Is(() => attempts.Count > 0, () => "the broker to give the event back");
        Assert.Equal(1, (await orders.GetTotals()).EventsToSend);

        await sandbox.StartBilling();

        await Eventually.Is(async () => (await orders.GetOrder(id)).Status is OrderStatus.Charged, () => "the order to be charged");
    }

    [Fact]
    public async Task Twenty_identical_requests_arriving_together_create_one_order_and_one_event()
    {
        await using var sandbox = await Sandbox.Create();
        var created = await sandbox.Subscribe<OrderCreated>();
        var orders = await sandbox.StartOrders();
        var (repeated, next) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => orders.PutOrder(repeated)));
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode));

        // Events leave in order, so once this one is here any extra copy of the other would be too.
        await orders.PutOrder(next);
        await Eventually.Is(() => created.Received.Any(e => e.OrderId == next), () => "the event that closes the test");
        Assert.Single(created.Received, e => e.OrderId == repeated);
        Assert.Equal(2, (await orders.GetTotals()).Accepted);
    }

    [Fact]
    public async Task An_id_that_comes_back_with_another_amount_is_refused()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        var id = Guid.CreateVersion7();
        await orders.PutOrder(id);

        var answer = await orders.PutOrder(id, OrdersClient.AnOrder with { Amount = 999 });

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal(OrdersClient.AnOrder.Amount, (await orders.GetOrder(id)).Amount);
    }

    [Fact]
    public async Task An_order_whose_event_could_not_be_saved_does_not_exist_and_can_be_sent_again()
    {
        await using var sandbox = await Sandbox.Create();
        var created = await sandbox.Subscribe<OrderCreated>();
        var fault = new FailsTheFirstSave();
        var orders = await sandbox.StartOrders(builder =>
            builder.Services.ConfigureDbContext<OrdersDbContext>(options => options.AddInterceptors(fault)));
        var id = Guid.CreateVersion7();

        Assert.Equal(HttpStatusCode.InternalServerError, (await orders.PutOrder(id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await orders.Get($"orders/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.Accepted, (await orders.PutOrder(id)).StatusCode);
        Assert.Equal(id, Assert.Single(await created.Wait(1)).OrderId);
    }

    [Fact]
    public async Task An_order_that_makes_no_sense_is_refused_and_not_stored()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();

        var answer = await orders.PutOrder(Guid.CreateVersion7(), OrdersClient.AnOrder with { Amount = -50 });

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Equal(0, (await orders.GetTotals()).Accepted);
    }

    [Fact]
    public async Task The_order_shows_what_billing_decided()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartBilling();
        var orders = await sandbox.StartOrders();
        var (paid, refused) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await orders.PutOrder(paid);
        await orders.PutOrder(refused, OrdersClient.AnOrder with { PaymentMethod = Ledger.DeclinedCard });

        await Eventually.Is(async () => (await orders.GetTotals()).Waiting == 0, () => "an answer for both orders");
        Assert.Equal(OrderStatus.Charged, (await orders.GetOrder(paid)).Status);
        Assert.Equal(OrderStatus.Declined, (await orders.GetOrder(refused)).Status);
        Assert.Equal("insufficient_funds", Assert.Single((await orders.GetOrder(refused)).Steps).Detail);
    }

    sealed class CountsFailedSends : ISendObserver
    {
        int _count;

        public int Count => _count;

        public Task PreSend<T>(SendContext<T> context) where T : class => Task.CompletedTask;
        public Task PostSend<T>(SendContext<T> context) where T : class => Task.CompletedTask;

        public Task SendFault<T>(SendContext<T> context, Exception exception) where T : class
        {
            Interlocked.Increment(ref _count);
            return Task.CompletedTask;
        }
    }

    sealed class FailsTheFirstSave : SaveChangesInterceptor
    {
        int _saves;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Interlocked.Increment(ref _saves) == 1
                ? throw new IOException("the database went away in the middle")
                : ValueTask.FromResult(result);
    }
}
