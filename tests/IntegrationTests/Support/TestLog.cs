using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace IntegrationTests.Support;

/// <summary>Keeps what the services complain about, and shows it when their test fails.</summary>
public sealed class TestLog : ILoggerProvider
{
    readonly ITestOutputHelper? _output = TestContext.Current.TestOutputHelper;
    readonly ConcurrentQueue<string> _lines = new();

    public bool Has(string text) => _lines.Any(line => line.Contains(text, StringComparison.Ordinal));

    public ILogger CreateLogger(string categoryName) => new Log(this, categoryName);

    public void Dispose()
    {
    }

    void Write(string line)
    {
        _lines.Enqueue(line);
        try
        {
            _output?.WriteLine(line);
        }
        catch (InvalidOperationException)
        {
            // The test is over and its services are still stopping.
        }
    }

    sealed class Log(TestLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                log.Write($"{DateTime.Now:HH:mm:ss.fff} {category}: {formatter(state, exception)} {exception}");
        }
    }
}
