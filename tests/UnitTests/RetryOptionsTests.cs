using ServiceDefaults;

namespace UnitTests;

public class RetryOptionsTests
{
    // The integration tests wait for less, and the readme promises this much.
    [Fact]
    public void Without_settings_a_message_waits_for_twenty_minutes_and_tries_every_ten_seconds()
    {
        var retry = new RetryOptions();

        Assert.Equal(TimeSpan.FromMinutes(20), retry.For);
        Assert.Equal(TimeSpan.FromSeconds(10), retry.Every);
    }
}
