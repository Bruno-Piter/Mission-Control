namespace AdminApi.Situation;

/// <summary>A service an order goes through, and the one queue it reads.</summary>
public sealed record Stage(string Service, string Queue)
{
    public static readonly Stage Orders = new("order-api", "orders-progress");
    public static readonly Stage Billing = new("billing-worker", "billing-ordercreated");
    public static readonly Stage Notices = new("notifier-worker", "notifier-billingcompleted");

    public static readonly IReadOnlyList<Stage> All = [Orders, Billing, Notices];
}
