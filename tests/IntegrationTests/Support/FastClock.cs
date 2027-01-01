using System.Diagnostics;

namespace IntegrationTests.Support;

/// <summary>Runs ten times faster, so the ten seconds that the console waits before a warning take one.</summary>
sealed class FastClock : TimeProvider
{
    readonly DateTimeOffset _start = DateTimeOffset.UtcNow;
    readonly long _started = Stopwatch.GetTimestamp();

    public override DateTimeOffset GetUtcNow() => _start + (10 * Stopwatch.GetElapsedTime(_started));
}
