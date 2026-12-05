namespace NetBond;

/// <summary>
/// A bonded session: several links (one or more per phone) carrying many streams.
/// Every link pulls frames from one shared queue as fast as it can send them, so a fast link
/// carries more and a slow link less — that is what adds the speeds together.
/// Frames lost with a dead link are re-sent on the remaining links.
/// </summary>
public sealed class MuxSession
{
    public readonly bool IsServer;
    readonly object _lock = new();
    readonly Queue<Frame> _hi = new(), _lo = new();
    readonly List<MuxLink> _links = new();
    readonly Dictionary<uint, MuxStream> _streams = new();
    readonly Dictionary<uint, long> _closed = new(); // server: recently finished sids -> time
    uint _nextSid = 1;
    long _noLinksSince = Environment.TickCount64;

    /// <summary>Server: a client asked to open host:port on this stream.</summary>
    public event Action<MuxStream>? OpenRequested;
    public event Action<MuxLink>? LinkAdded, LinkRemoved;

    public MuxSession(bool isServer) { IsServer = isServer; }

    public int LinkCount { get { lock (_lock) return _links.Count; } }
    public int StreamCount { get { lock (_lock) return _streams.Count; } }
    public MuxLink[] Links { get { lock (_lock) return _links.ToArray(); } }
    /// <summary>Milliseconds without any link, 0 while at least one link is up.</summary>
    public long NoLinksMs { get { lock (_lock) return _links.Count > 0 ? 0 : Environment.TickCount64 - _noLinksSince; } }

    public void AddLink(MuxLink link)
    {
        lock (_lock) _links.Add(link);
        link.Start(this);
        LinkAdded?.Invoke(link);
    }

    internal void OnLinkDead(MuxLink link, List<Frame> unacked)
    {
        MuxLink[] wake;
        lock (_lock)
        {
            if (!_links.Remove(link)) return;
            if (_links.Count == 0) _noLinksSince = Environment.TickCount64;
            if (unacked.Count > 0)
            {
                // put the lost frames back at the front, keeping their order
                var rest = _hi.ToArray();
                _hi.Clear();
                foreach (var f in unacked) _hi.Enqueue(f);
                foreach (var f in rest) _hi.Enqueue(f);
            }
            wake = _links.ToArray();
        }
        foreach (var l in wake) l.Wake();
        LinkRemoved?.Invoke(link);
    }

    internal void Enqueue(Frame f, bool high)
    {
        MuxLink[] wake;
        lock (_lock)
        {
            (high ? _hi : _lo).Enqueue(f);
            wake = _links.ToArray();
        }
        foreach (var l in wake) l.Wake();
    }

    internal bool TryDequeue(out Frame f)
    {
        lock (_lock)
        {
            if (_hi.TryDequeue(out f!)) return true;
            return _lo.TryDequeue(out f!);
        }
    }

    internal bool HasQueued { get { lock (_lock) return _hi.Count > 0 || _lo.Count > 0; } }

    /// <summary>Client: start a new tunnelled connection to host:port.</summary>
    public MuxStream OpenStream(string host, int port)
    {
        MuxStream s;
        lock (_lock)
        {
            s = new MuxStream(this, _nextSid++);
            _streams[s.Id] = s;
        }
        s.SendOpen(host, port);
        return s;
    }

    internal void RaiseOpen(MuxStream s) => OpenRequested?.Invoke(s);

    internal void RemoveStream(MuxStream s)
    {
        lock (_lock)
        {
            if (_streams.TryGetValue(s.Id, out var cur) && cur == s)
            {
                _streams.Remove(s.Id);
                if (IsServer) _closed[s.Id] = Environment.TickCount64;
            }
        }
    }

    internal void OnFrame(Frame f)
    {
        switch (f.Type)
        {
            case FT.Open: case FT.Opened: case FT.Data: case FT.Fin:
            {
                MuxStream? s;
                lock (_lock)
                {
                    if (!_streams.TryGetValue(f.Sid, out s))
                    {
                        // Server: frames of a new stream may arrive before its Open (other link was slower).
                        if (!IsServer || f.Sid == 0 || _closed.ContainsKey(f.Sid) || _streams.Count >= 8192) return;
                        s = new MuxStream(this, f.Sid);
                        _streams[f.Sid] = s;
                    }
                }
                s.OnSequenced(f);
                break;
            }
            case FT.Rst:
            {
                MuxStream? s;
                lock (_lock) _streams.TryGetValue(f.Sid, out s);
                s?.OnRst();
                if (s == null && IsServer) lock (_lock) _closed[f.Sid] = Environment.TickCount64;
                break;
            }
            case FT.Credit:
            {
                MuxStream? s;
                lock (_lock) _streams.TryGetValue(f.Sid, out s);
                s?.OnCredit(f.U64);
                break;
            }
        }
    }

    /// <summary>Periodic cleanup (server): forget old closed ids, drop streams whose Open never came.</summary>
    public void Sweep()
    {
        var now = Environment.TickCount64;
        List<MuxStream> dead = new();
        lock (_lock)
        {
            foreach (var kv in _closed.Where(kv => now - kv.Value > 180_000).ToList()) _closed.Remove(kv.Key);
            foreach (var s in _streams.Values)
                if (!s.OpenReceived && IsServer && now - s.CreatedTicks > 60_000) dead.Add(s);
        }
        foreach (var s in dead) s.Kill();
    }

    /// <summary>Drops every stream and everything queued (peer lost the session).</summary>
    public void Reset()
    {
        List<MuxStream> all;
        lock (_lock)
        {
            all = _streams.Values.ToList();
            _hi.Clear();
            _lo.Clear();
        }
        foreach (var s in all) s.Kill();
        foreach (var l in Links) l.ClearUnacked();
    }

    public void Close()
    {
        foreach (var l in Links) l.Close();
        Reset();
    }
}
