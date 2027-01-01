namespace ServiceDefaults;

/// <summary>Headers the console adds to a message it resends. They survive a second failure.</summary>
public static class ResendHeaders
{
    public const string FailureId = "MC-Failure-Id";
    public const string Times = "MC-Times-Resent";
}
