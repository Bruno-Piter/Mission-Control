namespace Shared.Contracts;

/// <summary>A message the console put back in a queue was processed this time.</summary>
public record MessageReprocessed(Guid FailureId, int TimesResent, DateTimeOffset ReprocessedAtUtc);
