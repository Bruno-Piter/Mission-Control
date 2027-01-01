using System.Collections.Concurrent;
using MassTransit;

namespace IntegrationTests.Support;

public sealed class Subscription<T> where T : class
{
    readonly ConcurrentQueue<T> _received = new();

    public IReadOnlyCollection<T> Received => _received;

    public Task Add(ConsumeContext<T> context)
    {
        _received.Enqueue(context.Message);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyCollection<T>> Wait(int count)
    {
        await Eventually.Is(() => _received.Count >= count, () => $"{count} {typeof(T).Name}, got {_received.Count}");
        return _received;
    }
}
