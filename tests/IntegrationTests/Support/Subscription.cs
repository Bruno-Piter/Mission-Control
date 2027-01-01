using System.Collections.Concurrent;
using System.Diagnostics;
using MassTransit;

namespace IntegrationTests.Support;

public sealed class Subscription<T> where T : class
{
    readonly ConcurrentQueue<T> _received = new();
    readonly ConcurrentQueue<string> _traces = new();

    public IReadOnlyCollection<T> Received => _received;

    /// <summary>The trace each message travelled in.</summary>
    public IReadOnlyCollection<string> Traces => _traces;

    public Task Add(ConsumeContext<T> context)
    {
        if (ActivityContext.TryParse(context.ReceiveContext.TransportHeaders.Get<string>("MT-Activity-Id"), null, out var activity))
            _traces.Enqueue(activity.TraceId.ToString());
        _received.Enqueue(context.Message);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyCollection<T>> Wait(int count)
    {
        await Eventually.Is(() => _received.Count >= count, () => $"{count} {typeof(T).Name}, got {_received.Count}");
        return _received;
    }
}
