using System.Buffers;
using System.Net.Sockets;

namespace NetBond;

/// <summary>A bidirectional byte pipe: a real socket or a tunnelled stream.</summary>
public interface IRemote : IAsyncDisposable
{
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);
    /// <summary>Half-close: we will send nothing more.</summary>
    void ShutdownSend();
    /// <summary>Kill the connection now.</summary>
    void Abort();
}

/// <summary>Thread-safe byte counters (for the speed display).</summary>
public sealed class TrafficCounter
{
    long _rx, _tx;
    int _active;
    public long Rx => Interlocked.Read(ref _rx);
    public long Tx => Interlocked.Read(ref _tx);
    public int Active => Volatile.Read(ref _active);
    public void AddRx(long n) => Interlocked.Add(ref _rx, n);
    public void AddTx(long n) => Interlocked.Add(ref _tx, n);
    public void Inc() => Interlocked.Increment(ref _active);
    public void Dec() => Interlocked.Decrement(ref _active);
}

public sealed class SocketRemote : IRemote
{
    public readonly Socket Socket;
    readonly NetworkStream _ns;
    readonly TrafficCounter? _counter;
    int _disposed;

    public SocketRemote(Socket s, TrafficCounter? counter = null)
    {
        Socket = s;
        s.NoDelay = true;
        _ns = new NetworkStream(s, ownsSocket: true);
        _counter = counter;
        _counter?.Inc();
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        int n = await _ns.ReadAsync(buffer, ct);
        _counter?.AddRx(n);
        return n;
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        await _ns.WriteAsync(data, ct);
        _counter?.AddTx(data.Length);
    }

    public void ShutdownSend() { try { Socket.Shutdown(SocketShutdown.Send); } catch { } }

    public void Abort()
    {
        try { Socket.LingerState = new LingerOption(true, 0); } catch { }
        try { Socket.Close(); } catch { }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _counter?.Dec();
            try { _ns.Dispose(); } catch { }
        }
        return ValueTask.CompletedTask;
    }
}

public static class Relay
{
    static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(15);

    /// <summary>Copies a→b and b→a until both sides are done, then disposes both.</summary>
    public static async Task RunAsync(IRemote a, IRemote b, CancellationToken outer = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        long lastActivity = Environment.TickCount64;

        async Task Copy(IRemote from, IRemote to)
        {
            var buf = ArrayPool<byte>.Shared.Rent(Frame.MaxPayload);
            try
            {
                while (true)
                {
                    int n = await from.ReadAsync(buf, cts.Token);
                    if (n == 0) break;
                    lastActivity = Environment.TickCount64;
                    await to.WriteAsync(buf.AsMemory(0, n), cts.Token);
                }
                to.ShutdownSend();
            }
            finally { ArrayPool<byte>.Shared.Return(buf); }
        }

        var t1 = Copy(a, b);
        var t2 = Copy(b, a);
        var both = Task.WhenAll(t1, t2);
        bool clean = false;
        try
        {
            while (true)
            {
                var done = await Task.WhenAny(both, t1.IsCompleted ? both : t1, t2.IsCompleted ? both : t2,
                    Task.Delay(30_000, cts.Token));
                if (done == both) { await both; clean = true; break; }
                if (done.IsFaulted || done.IsCanceled) break;
                if (Environment.TickCount64 - Volatile.Read(ref lastActivity) > IdleTimeout.TotalMilliseconds) break;
            }
        }
        catch { }
        if (!clean)
        {
            a.Abort();
            b.Abort();
            cts.Cancel();
            try { await both; } catch { }
        }
        await a.DisposeAsync();
        await b.DisposeAsync();
    }
}
