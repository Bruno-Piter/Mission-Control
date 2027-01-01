namespace IntegrationTests.Support;

/// <summary>Waits for a condition, up to a deadline.</summary>
public static class Eventually
{
    // Far more than any test needs. It only matters on a slow machine, or when one fails.
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    public static Task Is(Func<bool> condition, Func<string> expected) =>
        Is(() => Task.FromResult(condition()), expected);

    public static async Task Is(Func<Task<bool>> condition, Func<string> expected)
    {
        var deadline = DateTime.UtcNow + Deadline;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Waited {Deadline.TotalSeconds} s for {expected()}");
            await Task.Delay(25);
        }
    }
}
