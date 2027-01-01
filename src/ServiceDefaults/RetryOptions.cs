namespace ServiceDefaults;

/// <summary>
/// How long a message waits for something that should come back by itself. Anything else fails on
/// the first attempt, and the console shows it within seconds.
/// </summary>
public sealed class RetryOptions
{
    public const string Section = "Retry";

    /// <summary>
    /// Messages handled at the same time. In an outage only these wait in memory. When they run
    /// out of attempts, the next four take their place.
    /// </summary>
    public const int AtOnce = 4;

    public TimeSpan Every { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Counts the pauses. Each attempt adds its own time, up to three seconds at the provider. If
    /// these queues ever become quorum queues the total has to stay under 30 minutes, which is when
    /// RabbitMQ takes a message back.
    /// </summary>
    public TimeSpan For { get; set; } = TimeSpan.FromMinutes(20);
}
