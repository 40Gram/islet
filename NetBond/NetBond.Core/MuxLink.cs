using System.Collections.Concurrent;

namespace NetBond;

/// <summary>
/// One link of a bonded session (one TCP connection over one phone). Sends frames from the
/// session queue while its in-flight window allows; the window adapts to the link's measured
/// speed and delay so a slow phone does not hold back frames that a fast phone could carry.
/// </summary>
public sealed class MuxLink
{
    public readonly string Name;
    public readonly string IfId;
    public readonly TrafficCounter? Counter;
    readonly SecureLink _sl;
    MuxSession _s = null!;
    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    readonly ConcurrentQueue<Frame> _ctrl = new();

    readonly object _inLock = new();
    readonly Queue<(ulong idx, Frame f)> _inflight = new();
    long _inflightBytes;
    ulong _sentIdx;

    readonly object _ackLock = new();
    ulong _recvIdx, _ackSentIdx;
    long _bytesSinceAck;

    // adaptive window
    long _window = 512 * 1024;
    const long MinWindow = 128 * 1024, MaxWindow = 16 * 1024 * 1024;
    long _ackedBytesSample;
    readonly double[] _rates = new double[10];
    int _rateIdx;
    readonly Queue<(long t, double rtt)> _rtts = new();
    double _minRtt = 0.08;

    long _lastRecv = Environment.TickCount64;
    Task? _reader, _writer, _timer;
    int _closed;
    public Task Completion => _done.Task;
    readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string? CloseReason { get; private set; }

    public double RttMs => _minRtt * 1000;
    public long WindowBytes => Interlocked.Read(ref _window);
    public double RateBps => _rates.Max();

    public MuxLink(SecureLink sl, string name, string ifId = "", TrafficCounter? counter = null)
    {
        _sl = sl; Name = name; IfId = ifId; Counter = counter;
    }

    /// <summary>Client: first frame after the handshake.</summary>
    public ValueTask SendConfirmAsync(CancellationToken ct) =>
        _sl.WriteAsync(Frame.Create(FT.Confirm, 0, 0, ReadOnlySpan<byte>.Empty), ct);

    /// <summary>Server: wait for the client's Confirm before the link is trusted with data.</summary>
    public async Task ReadConfirmAsync(CancellationToken ct)
    {
        var f = await _sl.ReadAsync(ct);
        if (f.Type != FT.Confirm) throw new IOException("expected confirm");
    }

    internal void Start(MuxSession s)
    {
        _s = s;
        Counter?.Inc();
        var ct = _cts.Token;
        _reader = Task.Run(() => ReaderLoop(ct));
        _writer = Task.Run(() => WriterLoop(ct));
        _timer = Task.Run(() => TimerLoop(ct));
        _ = Task.WhenAny(_reader, _writer, _timer).ContinueWith(t =>
        {
            var ex = (t.Result.Exception?.InnerException);
            Close(ex is OperationCanceledException ? null : ex?.Message);
        });
    }

    internal void Wake()
    {
        if (_wake.CurrentCount == 0) try { _wake.Release(); } catch { }
    }

    async Task WriterLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Frame? f = null;
            if (_ctrl.TryDequeue(out var c)) f = c;
            else if (Interlocked.Read(ref _inflightBytes) < Interlocked.Read(ref _window) && _s.TryDequeue(out var d))
            {
                lock (_inLock)
                {
                    _inflight.Enqueue((_sentIdx++, d));
                    _inflightBytes += d.Length;
                }
                f = d;
            }
            if (f == null)
            {
                await _wake.WaitAsync(250, ct);
                continue;
            }
            await _sl.WriteAsync(f, ct);
            Counter?.AddTx(f.Length + 20);
        }
    }

    async Task ReaderLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var f = await _sl.ReadAsync(ct);
            Volatile.Write(ref _lastRecv, Environment.TickCount64);
            Counter?.AddRx(f.Length + 20);
            switch (f.Type)
            {
                case FT.LinkAck: OnAck(f.U64); break;
                case FT.Ping:
                    _ctrl.Enqueue(Frame.CreateU64(FT.Pong, 0, f.U64));
                    Wake();
                    break;
                case FT.Pong: OnPong(f.U64); break;
                case FT.Confirm: break;
                default:
                    if (f.Reliable)
                    {
                        bool now;
                        lock (_ackLock)
                        {
                            _recvIdx++;
                            _bytesSinceAck += f.Length;
                            now = _bytesSinceAck >= 64 * 1024;
                        }
                        if (now) SendAck();
                    }
                    _s.OnFrame(f);
                    break;
            }
        }
    }

    void SendAck()
    {
        lock (_ackLock)
        {
            if (_recvIdx == _ackSentIdx) return;
            _ackSentIdx = _recvIdx;
            _bytesSinceAck = 0;
            _ctrl.Enqueue(Frame.CreateU64(FT.LinkAck, 0, _recvIdx));
        }
        Wake();
    }

    void OnAck(ulong n)
    {
        long acked = 0;
        lock (_inLock)
        {
            while (_inflight.Count > 0 && _inflight.Peek().idx < n)
            {
                var (_, f) = _inflight.Dequeue();
                _inflightBytes -= f.Length;
                acked += f.Length;
            }
        }
        Interlocked.Add(ref _ackedBytesSample, acked);
        Wake();
    }

    void OnPong(ulong sentTicks)
    {
        double rtt = (Environment.TickCount64 - (long)sentTicks) / 1000.0;
        if (rtt < 0 || rtt > 30) return;
        var now = Environment.TickCount64;
        lock (_rtts)
        {
            _rtts.Enqueue((now, rtt));
            while (_rtts.Count > 0 && now - _rtts.Peek().t > 10_000) _rtts.Dequeue();
            _minRtt = Math.Max(0.005, _rtts.Min(x => x.rtt));
        }
    }

    async Task TimerLoop(CancellationToken ct)
    {
        long tick = 0;
        long lastSample = Environment.TickCount64;
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(20, ct);
            tick++;
            SendAck();
            var now = Environment.TickCount64;
            if (tick % 50 == 1)
            {
                _ctrl.Enqueue(Frame.CreateU64(FT.Ping, 0, (ulong)now));
                Wake();
            }
            if (now - lastSample >= 200)
            {
                double secs = (now - lastSample) / 1000.0;
                lastSample = now;
                double rate = Interlocked.Exchange(ref _ackedBytesSample, 0) / secs;
                _rates[_rateIdx++ % _rates.Length] = rate;
                double maxRate = _rates.Max();
                double rttForBdp;
                lock (_rtts) rttForBdp = _minRtt;
                long w = (long)(2 * maxRate * rttForBdp) + 64 * 1024;
                // still in the first second: don't shrink below the starting window
                if (_rateIdx < 5) w = Math.Max(w, 512 * 1024);
                Interlocked.Exchange(ref _window, Math.Clamp(w, MinWindow, MaxWindow));
                Wake();
            }
            if (now - Volatile.Read(ref _lastRecv) > 8_000)
                throw new IOException("нет ответа 8 с");
        }
    }

    /// <summary>Drop the record of unacknowledged frames (session was reset).</summary>
    internal void ClearUnacked()
    {
        lock (_inLock) { _inflight.Clear(); _inflightBytes = 0; }
    }

    /// <summary>Test hook: kill this link as if the phone was unplugged.</summary>
    public void Close(string? reason = "закрыт")
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        CloseReason = reason;
        _ = Task.Run(async () =>
        {
            _cts.Cancel();
            _sl.Dispose();
            try { if (_writer != null) await _writer; } catch { }
            try { if (_reader != null) await _reader; } catch { }
            try { if (_timer != null) await _timer; } catch { }
            List<Frame> unacked;
            lock (_inLock) { unacked = _inflight.Select(x => x.f).ToList(); _inflight.Clear(); _inflightBytes = 0; }
            Counter?.Dec();
            if (_s != null) _s.OnLinkDead(this, unacked);
            _done.TrySetResult();
        });
    }
}
