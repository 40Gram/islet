using System.Threading.Channels;

namespace NetBond;

/// <summary>
/// One proxied TCP connection carried through the tunnel. Its data is chopped into frames that
/// may travel over different links (phones) and are put back in order here by sequence number.
/// </summary>
public sealed class MuxStream : IRemote
{
    /// <summary>Max bytes in flight per stream per direction (flow control).</summary>
    public const long Window = 4 * 1024 * 1024;
    const long CreditStep = 256 * 1024;

    public readonly uint Id;
    readonly MuxSession _s;
    readonly object _l = new();

    // sending
    uint _sendSeq;
    long _sent, _peerConsumed;
    TaskCompletionSource _creditTcs = NewTcs();

    // receiving
    uint _recvSeq;
    readonly SortedDictionary<uint, Frame> _ooo = new();
    readonly Channel<ReadOnlyMemory<byte>> _in =
        Channel.CreateUnbounded<ReadOnlyMemory<byte>>(new UnboundedChannelOptions { SingleReader = true });
    ReadOnlyMemory<byte> _cur;
    long _consumed, _creditSent;

    bool _finSent, _finRecv, _reset, _closed;
    readonly TaskCompletionSource<byte> _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string? Host { get; private set; }
    public int Port { get; private set; }
    public readonly long CreatedTicks = Environment.TickCount64;
    public bool OpenReceived { get; private set; }
    public bool IsDone { get { lock (_l) return _closed || _reset; } }

    static TaskCompletionSource NewTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal MuxStream(MuxSession s, uint id) { _s = s; Id = id; }

    /// <summary>Client: resolves with the server's status for Open (0 = connected).</summary>
    public Task<byte> Opened => _opened.Task;

    internal void SendOpen(string host, int port)
    {
        Host = host; Port = port;
        SendSequenced(FT.Open, Frame.EncodeTarget(host, port));
    }

    /// <summary>Server: answer the client's Open (0 = connected).</summary>
    public void SendOpened(byte status) => SendSequenced(FT.Opened, new[] { status });

    void SendSequenced(FT type, ReadOnlySpan<byte> payload)
    {
        Frame f;
        lock (_l) f = Frame.Create(type, Id, _sendSeq++, payload);
        _s.Enqueue(f, high: type != FT.Data);
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        while (data.Length > 0)
        {
            int n = Math.Min(data.Length, Frame.MaxPayload);
            while (true)
            {
                Task wait;
                lock (_l)
                {
                    if (_reset) throw new IOException("stream reset");
                    if (_finSent) throw new InvalidOperationException("write after shutdown");
                    if (_sent + n - _peerConsumed <= Window)
                    {
                        _sent += n;
                        break;
                    }
                    wait = _creditTcs.Task;
                }
                await wait.WaitAsync(ct);
            }
            SendSequenced(FT.Data, data.Span[..n]);
            data = data[n..];
        }
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        while (_cur.IsEmpty)
        {
            if (!await _in.Reader.WaitToReadAsync(ct)) return 0;
            _in.Reader.TryRead(out _cur);
        }
        int n = Math.Min(buffer.Length, _cur.Length);
        _cur.Span[..n].CopyTo(buffer.Span);
        _cur = _cur[n..];
        long credit = -1;
        lock (_l)
        {
            _consumed += n;
            if (!_reset && _consumed - _creditSent >= CreditStep)
            {
                _creditSent = _consumed;
                credit = _consumed;
            }
        }
        if (credit >= 0) _s.Enqueue(Frame.CreateU64(FT.Credit, Id, (ulong)credit), high: true);
        return n;
    }

    public void ShutdownSend()
    {
        lock (_l)
        {
            if (_finSent || _reset) return;
            _finSent = true;
        }
        SendSequenced(FT.Fin, ReadOnlySpan<byte>.Empty);
        CheckClosed();
    }

    public void Abort()
    {
        lock (_l)
        {
            if (_reset || _closed) return;
            _reset = true;
        }
        _s.Enqueue(Frame.Create(FT.Rst, Id, 0, ReadOnlySpan<byte>.Empty), high: true);
        Fail();
    }

    public ValueTask DisposeAsync()
    {
        bool abort;
        lock (_l) abort = !_closed && !_reset;
        if (abort) Abort();
        return ValueTask.CompletedTask;
    }

    /// <summary>Kill locally without telling the peer (session reset / peer is gone).</summary>
    internal void Kill()
    {
        lock (_l)
        {
            if (_reset) return;
            _reset = true;
        }
        Fail();
    }

    void Fail()
    {
        _in.Writer.TryComplete(new IOException("stream reset"));
        TaskCompletionSource t;
        lock (_l) t = _creditTcs;
        t.TrySetResult();
        _opened.TrySetResult(0xFF);
        _s.RemoveStream(this);
    }

    void CheckClosed()
    {
        lock (_l)
        {
            if (_closed || _reset || !_finSent || !_finRecv) return;
            _closed = true;
        }
        _s.RemoveStream(this);
    }

    internal void OnRst()
    {
        lock (_l)
        {
            if (_reset) return;
            _reset = true;
        }
        Fail();
    }

    internal void OnCredit(ulong consumed)
    {
        TaskCompletionSource? t = null;
        lock (_l)
        {
            if ((long)consumed > _peerConsumed)
            {
                _peerConsumed = (long)consumed;
                t = _creditTcs;
                _creditTcs = NewTcs();
            }
        }
        t?.TrySetResult();
    }

    /// <summary>Called from link readers (any link, any order). Delivers frames in seq order.</summary>
    internal void OnSequenced(Frame f)
    {
        bool open = false, fin = false;
        lock (_l)
        {
            if (_reset) return;
            uint seq = f.Seq;
            if (seq < _recvSeq || _ooo.ContainsKey(seq)) return; // duplicate (re-sent after a link died)
            _ooo[seq] = f;
            while (_ooo.Remove(_recvSeq, out var r))
            {
                _recvSeq++;
                switch (r.Type)
                {
                    case FT.Data:
                        if (r.Length > Frame.Header) _in.Writer.TryWrite(r.Payload);
                        break;
                    case FT.Fin:
                        _finRecv = true;
                        _in.Writer.TryComplete();
                        fin = true;
                        break;
                    case FT.Open:
                        if (!OpenReceived)
                        {
                            try { (var h, var p) = Frame.DecodeTarget(r.Payload.Span); Host = h; Port = p; }
                            catch { Host = null; }
                            OpenReceived = true;
                            open = true;
                        }
                        break;
                    case FT.Opened:
                        _opened.TrySetResult(r.Length > Frame.Header ? r.Buf[Frame.Header] : (byte)0xFF);
                        break;
                }
            }
        }
        if (open) _s.RaiseOpen(this);
        if (fin) CheckClosed();
    }
}
