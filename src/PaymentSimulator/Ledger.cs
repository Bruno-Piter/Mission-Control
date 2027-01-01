using System.Collections.Concurrent;

namespace PaymentSimulator;

public sealed record ChargeRequest(Guid OrderId, decimal Amount, string PaymentMethod);

public sealed record ChargeAnswer(string Status, string? Reference, string? Reason);

/// <summary>
/// What the provider knows: every call it received and every time money moved. The two lists are
/// separate on purpose. If charges were keyed by order, a double charge could not be written
/// down, and the console would report "none" no matter what the worker did.
/// </summary>
public sealed class Ledger(bool ignoreKeys = false)
{
    public const string DeclinedCard = "card-without-limit";

    readonly ConcurrentDictionary<string, Lazy<ChargeAnswer>> _answers = new();
    readonly ConcurrentQueue<Guid> _movements = new();
    int _calls;

    /// <summary>The same key gets the first answer again, including a refusal, and moves no money.</summary>
    public ChargeAnswer Charge(string key, ChargeRequest request)
    {
        Interlocked.Increment(ref _calls);

        // Lazy makes a second call with the same key wait for the first one instead of racing it.
        return ignoreKeys
            ? Decide(request)
            : _answers.GetOrAdd(key, _ => new Lazy<ChargeAnswer>(() => Decide(request))).Value;
    }

    /// <summary>A call answered with 503, which decides nothing about the charge.</summary>
    public void TurnAway() => Interlocked.Increment(ref _calls);

    public LedgerTotals Totals()
    {
        var orders = _movements.ToArray();
        var charged = orders.Distinct().Count();
        return new LedgerTotals(_calls, charged, orders.Length - charged);
    }

    ChargeAnswer Decide(ChargeRequest request)
    {
        if (request.PaymentMethod == DeclinedCard)
            return new ChargeAnswer("declined", null, "insufficient_funds");

        _movements.Enqueue(request.OrderId);
        return new ChargeAnswer("approved", $"ch_{Guid.CreateVersion7():N}", null);
    }
}

/// <param name="Calls">Requests received, repeated ones included.</param>
/// <param name="Charged">Orders that had money moved at least once.</param>
/// <param name="DoubleCharges">Movements beyond the first for the same order. Should be zero.</param>
public sealed record LedgerTotals(int Calls, int Charged, int DoubleCharges);
