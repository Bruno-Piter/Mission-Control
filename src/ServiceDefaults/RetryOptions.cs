namespace ServiceDefaults;

/// <summary>
/// How long a message waits for something that should come back by itself. Anything else fails on
/// the first attempt, so that a person hears about it in seconds.
/// </summary>
public sealed class RetryOptions
{
    public const string Section = "Retry";

    /// <summary>
    /// Messages handled at the same time. In an outage only these wait in memory and can run out
    /// of attempts; all the others never leave the queue.
    /// </summary>
    public const int AtOnce = 4;

    public TimeSpan Every { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Has to stay under 30 minutes, when RabbitMQ gives up on an unacknowledged message of a quorum queue.</summary>
    public TimeSpan For { get; set; } = TimeSpan.FromMinutes(20);
}
