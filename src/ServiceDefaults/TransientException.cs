using Npgsql;

namespace ServiceDefaults;

/// <summary>Something outside this process is not answering and should come back by itself.</summary>
public abstract class TransientException(string message, Exception? inner) : Exception(message, inner)
{
    /// <summary>
    /// MassTransit describes a failure by its innermost exception. Without this, every provider
    /// outage would reach the console as a SocketException, which says nothing about billing.
    /// </summary>
    public override Exception GetBaseException() => this;

    /// <summary>The part of a failure that is worth waiting for, or null when waiting will not help.</summary>
    public static TransientException? Find(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TransientException transient)
                return transient;
            if (current is NpgsqlException { IsTransient: true })
                return new DatabaseUnavailableException(current);
        }

        return null;
    }
}

public sealed class DatabaseUnavailableException(Exception inner)
    : TransientException($"The database did not answer: {inner.Message}", inner);
