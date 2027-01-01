using PaymentSimulator;

namespace UnitTests;

public class LedgerTests
{
    static readonly ChargeRequest Order = new(Guid.NewGuid(), 120, "card");

    [Fact]
    public async Task The_same_key_charges_once_however_many_calls_arrive_together()
    {
        var ledger = new Ledger();

        var answers = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => ledger.Charge("key", Order))));

        Assert.Single(answers.Distinct());
        Assert.Equal(new LedgerTotals(Calls: 50, Charged: 1, DoubleCharges: 0), ledger.Totals());
    }

    [Fact]
    public void A_refusal_is_remembered_and_moves_no_money()
    {
        var ledger = new Ledger();
        var declined = Order with { PaymentMethod = Ledger.DeclinedCard };

        var first = ledger.Charge("key", declined);
        var second = ledger.Charge("key", Order);

        Assert.Equal("declined", first.Status);
        Assert.Equal(first, second);
        Assert.Equal(0, ledger.Totals().Charged);
    }

    // Without this, "zero double charges" could just mean the ledger has no way to show one.
    [Fact]
    public void A_provider_that_ignores_keys_shows_the_double_charge()
    {
        var ledger = new Ledger(ignoreKeys: true);

        ledger.Charge("key", Order);
        ledger.Charge("key", Order);

        Assert.Equal(1, ledger.Totals().DoubleCharges);
    }
}
