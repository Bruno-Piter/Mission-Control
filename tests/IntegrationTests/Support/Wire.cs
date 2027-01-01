using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace IntegrationTests.Support;

/// <summary>
/// A TCP relay that can drop every connection and refuse new ones, or just be slow. Taking the
/// broker away from one service this way leaves it up for the tests running next to this one.
/// </summary>
public sealed class Wire : IAsyncDisposable
{
    public const string Host = "127.0.0.1";

    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly ConcurrentDictionary<TcpClient, bool> _open = new();
    readonly CancellationTokenSource _stop = new();
    readonly string _targetHost;
    readonly int _targetPort;
    readonly Task _accepting;
    volatile bool _cut;

    public Wire(string targetHost, int targetPort)
    {
        (_targetHost, _targetPort) = (targetHost, targetPort);
        _listener.Start();
        _accepting = Accept();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>How long an answer takes to come back.</summary>
    public TimeSpan Lag { get; set; }

    /// <summary>How many connections were made so far.</summary>
    public int Opened { get; private set; }

    public void Cut()
    {
        _cut = true;
        foreach (var client in _open.Keys)
            Reset(client);
    }

    public void Restore() => _cut = false;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        // First, because a connection may have just come in, and the loop would go back to a closed listener.
        await _accepting;
        _listener.Stop();
        Cut();
        _stop.Dispose();
    }

    async Task Accept()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                Opened++;
                if (_cut)
                    Reset(client);
                else
                    _ = Relay(client);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task Relay(TcpClient client)
    {
        using var target = new TcpClient();
        _open[client] = _open[target] = true;
        try
        {
            await target.ConnectAsync(_targetHost, _targetPort, _stop.Token);
            var (near, far) = (client.GetStream(), target.GetStream());
            await Task.WhenAny(near.CopyToAsync(far, _stop.Token), CopyAnswers(far, near));
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            // Cut() closed one side while the other was still copying.
        }
        finally
        {
            _open.TryRemove(client, out _);
            _open.TryRemove(target, out _);
            client.Dispose();
        }
    }

    async Task CopyAnswers(NetworkStream from, NetworkStream to)
    {
        var buffer = new byte[64 * 1024];
        while (await from.ReadAsync(buffer, _stop.Token) is > 0 and var count)
        {
            await Task.Delay(Lag, _stop.Token);
            await to.WriteAsync(buffer.AsMemory(0, count), _stop.Token);
        }
    }

    // Linger zero sends RST, which is what the other side sees when a process dies.
    static void Reset(TcpClient client)
    {
        try
        {
            client.LingerState = new LingerOption(true, 0);
            client.Close();
        }
        catch (Exception exception) when (exception is ObjectDisposedException or SocketException or NullReferenceException)
        {
        }
    }
}
