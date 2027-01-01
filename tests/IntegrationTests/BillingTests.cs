using System.Diagnostics;
using System.Text;
using BillingWorker;
using IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using PaymentSimulator;
using Shared.Contracts;

namespace IntegrationTests;

public sealed class BillingTests
{
    const string Queue = "billing-ordercreated";
    const string Failures = "billing-ordercreated_error";

    [Fact]
    public async Task Twenty_events_for_one_order_arriving_together_charge_once()
    {
        await using var sandbox = await Sandbox.Create();
        var completed = await sandbox.Subscribe<BillingCompleted>();
        await sandbox.StartBilling();
        var order = AnOrder();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => sandbox.Publish(order)));

        var events = await completed.Wait(20);
        Assert.Single(events.Select(e => e.ProviderReference).Distinct());
        Assert.Equal((1, 0), (sandbox.Ledger.Charged, sandbox.Ledger.DoubleCharges));
        Assert.Null(await sandbox.Depth(Failures));
    }

    [Theory]
    [InlineData(DiesAfter.Charging, 2, 1)]
    [InlineData(DiesAfter.Saving, 1, 1)]
    [InlineData(DiesAfter.Publishing, 1, 2)]
    public async Task A_worker_that_dies_after_any_step_charges_once_and_still_publishes(DiesAfter step, int calls, int events)
    {
        await using var sandbox = await Sandbox.Create();
        var completed = await sandbox.Subscribe<BillingCompleted>();
        using var freeze = new Freeze(step);
        var wire = sandbox.WireToBroker();
        await sandbox.StartBilling(freeze.Install, broker: wire);

        await sandbox.Publish(AnOrder());
        await freeze.Reached;
        wire.Cut();
        await sandbox.StartBilling();

        var published = await completed.Wait(events);
        Assert.Single(published.Select(e => e.ProviderReference).Distinct());
        Assert.Equal(new LedgerTotals(calls, Charged: 1, DoubleCharges: 0), sandbox.Ledger);
    }

    // The second case is there to show that the first one could fail.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task A_lost_answer_is_asked_again_and_only_the_key_prevents_a_double_charge(bool providerIgnoresKeys, int doubleCharges)
    {
        await using var sandbox = await Sandbox.Create(providerIgnoresKeys);
        var completed = await sandbox.Subscribe<BillingCompleted>();
        await sandbox.StartBilling();
        sandbox.Provider.Scenario = Scenario.LostAnswer;

        await sandbox.Publish(AnOrder());

        await completed.Wait(1);
        Assert.Equal(new LedgerTotals(Calls: 2, Charged: 1, doubleCharges), sandbox.Ledger);
    }

    [Fact]
    public async Task An_answer_that_takes_too_long_is_asked_for_again_with_the_same_key()
    {
        await using var sandbox = await Sandbox.Create();
        var completed = await sandbox.Subscribe<BillingCompleted>();
        var wire = sandbox.WireToProvider();
        var billing = await sandbox.StartBilling(provider: wire);

        wire.Lag = TimeSpan.FromSeconds(10);
        await sandbox.Publish(AnOrder());
        await Eventually.Is(async () => await Messages(billing) is ("Degraded", "ChargeOutcomeUnknownException"), () => "billing to give up on the answer");
        Assert.Equal(1, sandbox.Ledger.Charged);
        wire.Lag = TimeSpan.Zero;

        await completed.Wait(1);
        Assert.Equal((1, 0), (sandbox.Ledger.Charged, sandbox.Ledger.DoubleCharges));
        Assert.Null(await sandbox.Depth(Failures));
    }

    [Theory]
    [InlineData("provider", "BillingWorker.ProviderUnavailableException")]
    [InlineData("database", "ServiceDefaults.DatabaseUnavailableException")]
    public async Task When_the_wait_runs_out_the_failure_says_what_it_was_waiting_for(string away, string error)
    {
        await using var sandbox = await Sandbox.Create();
        var wire = sandbox.WireToDatabase();
        var billing = await sandbox.StartBilling(
            builder =>
            {
                builder.Configuration["Retry:For"] = "00:00:00.400";
                if (away is "provider")
                    builder.Configuration["PaymentProvider:Url"] = Sandbox.Nowhere;
            },
            database: wire);
        if (away is "database")
            wire.Cut();

        await sandbox.Publish(AnOrder());

        await Eventually.Is(async () => await sandbox.Depth(Failures) == 1, () => "the message in the error queue");
        var headers = (await sandbox.Take(Failures))!.BasicProperties.Headers!;
        Assert.Equal(2, headers["MT-Fault-RetryCount"]);
        // The SocketException at the bottom of it says nothing about billing.
        Assert.Equal(error, Encoding.UTF8.GetString((byte[])headers["MT-Fault-ExceptionType"]!));
        // Whatever it waited for is still away, and no message is waiting any more.
        Assert.Equal(("Healthy", null), await Messages(billing));
    }

    [Fact]
    public async Task An_outage_at_the_provider_ends_without_a_single_failure()
    {
        await using var sandbox = await Sandbox.Create();
        var completed = await sandbox.Subscribe<BillingCompleted>();
        var billing = await sandbox.StartBilling();
        sandbox.Provider.Scenario = Scenario.Offline;

        for (var i = 0; i < 6; i++)
            await sandbox.Publish(AnOrder());

        await Eventually.Is(async () => await Messages(billing) is ("Degraded", "ProviderUnavailableException"), () => "billing to say what it is waiting for");
        await Eventually.Is(async () => await sandbox.Depth(Queue) == 2, () => "four messages in hand and two in the queue");

        sandbox.Provider.Scenario = Scenario.Normal;

        await completed.Wait(6);
        await Eventually.Is(async () => await Messages(billing) is ("Healthy", null), () => "billing to stop waiting");
        Assert.Null(await sandbox.Depth(Failures));
    }

    [Fact]
    public async Task A_database_outage_waits_like_any_other()
    {
        await using var sandbox = await Sandbox.Create();
        var completed = await sandbox.Subscribe<BillingCompleted>();
        var wire = sandbox.WireToDatabase();
        var billing = await sandbox.StartBilling(database: wire);

        wire.Cut();
        await sandbox.Publish(AnOrder());
        await Eventually.Is(async () => await Messages(billing) is ("Degraded", _), () => "billing to notice the database is gone");
        wire.Restore();

        await completed.Wait(1);
        Assert.Null(await sandbox.Depth(Failures));
    }

    [Fact]
    public async Task Stopping_a_worker_that_is_waiting_gives_the_message_back()
    {
        await using var sandbox = await Sandbox.Create();
        var billing = await sandbox.StartBilling(builder => builder.Configuration["Retry:Every"] = "00:00:30");
        sandbox.Provider.Scenario = Scenario.Offline;
        await sandbox.Publish(AnOrder());
        await Eventually.Is(async () => await Messages(billing) is ("Degraded", _), () => "the first attempt to fail");

        var stopping = Stopwatch.StartNew();
        await billing.StopAsync();

        Assert.InRange(stopping.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(8));
        await Eventually.Is(async () => await sandbox.Depth(Queue) == 1, () => "the message back in the queue");
        Assert.Null(await sandbox.Depth(Failures));
    }

    [Fact]
    public async Task An_answer_this_version_does_not_know_fails_on_the_first_attempt()
    {
        await using var sandbox = await Sandbox.Create();
        // With nobody listening, taking the answer for an approval would end in the error queue too.
        var completed = await sandbox.Subscribe<BillingCompleted>();
        await sandbox.StartBilling();
        sandbox.Provider.Scenario = Scenario.ContractChanged;

        await sandbox.Publish(AnOrder());

        await Eventually.Is(async () => await sandbox.Depth(Failures) == 1, () => "the message in the error queue");
        Assert.Empty(completed.Received);
        Assert.Equal(1, sandbox.Ledger.Calls);
    }

    [Fact]
    public async Task A_declined_card_is_an_answer_and_not_a_failure()
    {
        await using var sandbox = await Sandbox.Create();
        var rejected = await sandbox.Subscribe<BillingRejected>();
        await sandbox.StartBilling();

        await sandbox.Publish(AnOrder() with { PaymentMethod = Ledger.DeclinedCard });

        Assert.Equal("insufficient_funds", Assert.Single(await rejected.Wait(1)).Reason);
        Assert.Equal(0, sandbox.Ledger.Charged);
        Assert.Null(await sandbox.Depth(Failures));
    }

    static OrderCreated AnOrder() => new(Guid.CreateVersion7(), "ana", 120, "card", DateTimeOffset.UtcNow);

    static async Task<(string Status, string? Reason)> Messages(WebApplication service)
    {
        var report = await service.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        var messages = report.Entries["messages"];
        return (messages.Status.ToString(), messages.Data.GetValueOrDefault("reason") as string);
    }
}
