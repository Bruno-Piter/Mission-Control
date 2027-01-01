namespace AdminApi.Situation;

/// <summary>What the console warns about, worst first.</summary>
public enum ConditionKind
{
    DatabaseDown,
    BrokerDown,

    /// <summary>order-api answers and cannot reach its own database, so it cannot take an order either.</summary>
    OrdersRefused,
    ServiceDown,

    /// <summary>Messages that failed and will not go through by themselves.</summary>
    Failures,

    /// <summary>Accepted orders with no result, and nothing in any queue or failure to explain why.</summary>
    LostOrders,

    /// <summary>Charged orders whose customer was not told, with nothing to explain that either.</summary>
    LostNotices,

    /// <summary>Messages retrying until something outside answers again.</summary>
    Waiting,

    /// <summary>The process answers and is not reading its queue.</summary>
    Disconnected,

    /// <summary>Failures still in the broker, which the console should have stored by now.</summary>
    UnreadFailures,

    /// <summary>Events saved with their orders that the broker is not taking.</summary>
    EventsNotSent,

    Resending
}

public enum Severity
{
    /// <summary>Will not recover by itself.</summary>
    Fault,

    /// <summary>Recovers by itself.</summary>
    Caution,

    /// <summary>Somebody is already dealing with it.</summary>
    Active
}

/// <param name="Subject">The service or the queue it is about, when it is about one.</param>
/// <param name="Count">How many messages or orders are affected, when that can be counted.</param>
/// <param name="Since">When the source knows it. Otherwise it counts from the first time it was seen.</param>
/// <param name="Order">The one to start from, when it is about orders that have no message to look at.</param>
public sealed record Condition(
    ConditionKind Kind, string Subject, int Count = 0, DateTimeOffset? Since = null, string? Reason = null, Guid? Order = null)
{
    public Severity Severity => Kind.Severity();
}

public static class Conditions
{
    public static Severity Severity(this ConditionKind kind) => kind switch
    {
        <= ConditionKind.LostNotices => Situation.Severity.Fault,
        < ConditionKind.Resending => Situation.Severity.Caution,
        _ => Situation.Severity.Active
    };

    /// <summary>
    /// How long it has to last before it is shown. A deploy, a reconnection or a slow answer looks
    /// like an outage for a few seconds.
    /// </summary>
    public static TimeSpan Patience(this ConditionKind kind) => TimeSpan.FromSeconds(kind switch
    {
        ConditionKind.DatabaseDown or ConditionKind.BrokerDown or ConditionKind.OrdersRefused => 3,
        ConditionKind.Failures or ConditionKind.Waiting or ConditionKind.Resending => 0,
        ConditionKind.Disconnected => 15,
        _ => 10
    });

    /// <summary>
    /// The ways in which a service is not fine. When it goes from one to another, the first stays on
    /// the screen until the second has lasted long enough to be shown.
    /// </summary>
    public static bool IsStateOfService(this ConditionKind kind) =>
        kind is ConditionKind.OrdersRefused or ConditionKind.ServiceDown or ConditionKind.Waiting or ConditionKind.Disconnected;
}
