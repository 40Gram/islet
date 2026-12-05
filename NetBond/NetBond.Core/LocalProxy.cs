using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NetBond;

/// <summary>
/// Local proxy on 127.0.0.1:port. Understands SOCKS5, SOCKS4/4a and HTTP (CONNECT and plain
/// http://) on the same port, so it works both as the Windows system proxy and in any program
/// that has proxy settings.
/// </summary>
public sealed class LocalProxy : IDisposable
{
    readonly TcpListener _listener;
    readonly IConnector _connector;
    readonly Action<string> _log;
    readonly CancellationTokenSource _cts = new();
    int _active;
    public int Active => Volatile.Read(ref _active);
    public int Port { get; }

    public LocalProxy(int port, bool allowLan, IConnector connector, Action<string> log)
    {
        _listener = new TcpListener(allowLan ? IPAddress.Any : IPAddress.Loopback, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
        _connector = connector;
        _log = log;
        Port = port;
    }

    public void Start()
    {
        _listener.Start(512);
        _ = Task.Run(AcceptLoop);
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            Socket s;
            try { s = await _listener.AcceptSocketAsync(_cts.Token); }
            catch { if (_cts.IsCancellationRequested) return; await Task.Delay(50); continue; }
            _ = Task.Run(() => Handle(s));
        }
    }

    async Task Handle(Socket sock)
    {
        Interlocked.Increment(ref _active);
        var client = new SocketRemote(sock);
        IRemote? remote = null;
        try
        {
            using var hs = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            hs.CancelAfter(30_000);
            var r = new HeadReader(client);
            byte first = await r.ByteAsync(hs.Token);
            if (first == 5) remote = await Socks5(r, client, hs.Token);
            else if (first == 4) remote = await Socks4(r, client, hs.Token);
            else remote = await Http(first, r, client, hs.Token);
            if (remote == null) { await client.DisposeAsync(); return; }
            // bytes the client sent right after its request
            var extra = r.Leftover();
            if (extra.Length > 0) await remote.WriteAsync(extra, hs.Token);
            await Relay.RunAsync(client, remote, _cts.Token);
        }
        catch
        {
            client.Abort();
            await client.DisposeAsync();
            if (remote != null) { remote.Abort(); await remote.DisposeAsync(); }
        }
        finally { Interlocked.Decrement(ref _active); }
    }

    async Task<IRemote?> Connect(string host, int port, CancellationToken ct)
    {
        try { return await _connector.ConnectAsync(host, port, ct); }
        catch (Exception ex)
        {
            LogError(host, port, ex.Message);
            return null;
        }
    }

    // the same error for many connections (a program retrying, a phone unplugged) is logged once
    // every 15 s with a count, not hundreds of times
    readonly Dictionary<string, (long last, int skipped)> _errors = new();
    void LogError(string host, int port, string msg)
    {
        long now = Environment.TickCount64;
        int skipped;
        lock (_errors)
        {
            if (_errors.TryGetValue(msg, out var e) && now - e.last < 15_000) { _errors[msg] = (e.last, e.skipped + 1); return; }
            skipped = e.skipped;
            _errors[msg] = (now, 0);
        }
        string hint = msg == "нет выбранных подключений" ? " (отметьте галочкой телефон или Wi-Fi в списке)" : "";
        _log($"Не удалось открыть {host}:{port} — {msg}{hint}" + (skipped > 0 ? $" (и ещё {skipped} таких же ошибок)" : ""));
    }

    async Task<IRemote?> Socks5(HeadReader r, SocketRemote c, CancellationToken ct)
    {
        int nm = await r.ByteAsync(ct);
        await r.BytesAsync(nm, ct);
        await c.WriteAsync(new byte[] { 5, 0 }, ct); // no auth (listening on localhost)
        var h = await r.BytesAsync(4, ct);
        if (h[0] != 5) return null;
        string host;
        switch (h[3])
        {
            case 1: host = new IPAddress(await r.BytesAsync(4, ct)).ToString(); break;
            case 3: host = Encoding.ASCII.GetString(await r.BytesAsync(await r.ByteAsync(ct), ct)); break;
            case 4: host = new IPAddress(await r.BytesAsync(16, ct)).ToString(); break;
            default: return null;
        }
        int port = BinaryPrimitives.ReadUInt16BigEndian(await r.BytesAsync(2, ct));
        if (h[1] != 1) // only CONNECT
        {
            await c.WriteAsync(new byte[] { 5, 7, 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
            return null;
        }
        var remote = await Connect(host, port, ct);
        await c.WriteAsync(new byte[] { 5, (byte)(remote == null ? 5 : 0), 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
        return remote;
    }

    async Task<IRemote?> Socks4(HeadReader r, SocketRemote c, CancellationToken ct)
    {
        var h = await r.BytesAsync(7, ct);
        int port = BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(1));
        var ip = h.AsSpan(3, 4).ToArray();
        await r.LineAsync(0, ct); // user id
        string host = (ip[0] == 0 && ip[1] == 0 && ip[2] == 0 && ip[3] != 0)
            ? await r.LineAsync(0, ct) // SOCKS4a: domain follows
            : new IPAddress(ip).ToString();
        if (h[0] != 1) { await c.WriteAsync(new byte[] { 0, 0x5B, 0, 0, 0, 0, 0, 0 }, ct); return null; }
        var remote = await Connect(host, port, ct);
        await c.WriteAsync(new byte[] { 0, (byte)(remote == null ? 0x5B : 0x5A), 0, 0, 0, 0, 0, 0 }, ct);
        return remote;
    }

    async Task<IRemote?> Http(byte first, HeadReader r, SocketRemote c, CancellationToken ct)
    {
        var head = (char)first + await r.HeadAsync(ct);
        var lines = head.Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length < 3) return null;
        string method = parts[0], target = parts[1], version = parts[2];
        if (method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
        {
            var (host, port) = SplitHostPort(target, 443);
            var remote = await Connect(host, port, ct);
            await c.WriteAsync(Encoding.ASCII.GetBytes(remote == null
                ? "HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                : "HTTP/1.1 200 Connection established\r\n\r\n"), ct);
            return remote;
        }
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme != "http")
        {
            await c.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nConnection: close\r\n\r\nNetBond proxy is running.\r\n"), ct);
            return null;
        }
        var rem = await Connect(uri.Host, uri.Port, ct);
        if (rem == null)
        {
            await c.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), ct);
            return null;
        }
        var sb = new StringBuilder();
        sb.Append(method).Append(' ').Append(uri.PathAndQuery).Append(' ').Append(version).Append("\r\n");
        foreach (var l in lines.Skip(1))
        {
            if (l.Length == 0) continue;
            if (l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) || l.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)) continue;
            sb.Append(l).Append("\r\n");
        }
        sb.Append("Connection: close\r\n\r\n");
        await rem.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
        return rem;
    }

    static (string, int) SplitHostPort(string s, int def)
    {
        if (s.StartsWith('['))
        {
            int e = s.IndexOf(']');
            var h = s[1..e];
            return (h, e + 2 < s.Length && int.TryParse(s[(e + 2)..], out var p6) ? p6 : def);
        }
        int i = s.LastIndexOf(':');
        if (i > 0 && int.TryParse(s[(i + 1)..], out var p)) return (s[..i], p);
        return (s, def);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
    }

    /// <summary>Reads the proxy request byte by byte from a buffered chunk.</summary>
    sealed class HeadReader
    {
        readonly IRemote _r;
        readonly byte[] _buf = new byte[16 * 1024];
        int _pos, _len;
        public HeadReader(IRemote r) { _r = r; }

        async ValueTask Fill(CancellationToken ct)
        {
            if (_pos < _len) return;
            _pos = 0;
            _len = await _r.ReadAsync(_buf, ct);
            if (_len == 0) throw new EndOfStreamException();
        }

        public async ValueTask<byte> ByteAsync(CancellationToken ct)
        {
            await Fill(ct);
            return _buf[_pos++];
        }

        public async ValueTask<byte[]> BytesAsync(int n, CancellationToken ct)
        {
            var res = new byte[n];
            for (int i = 0; i < n; i++) res[i] = await ByteAsync(ct);
            return res;
        }

        public async ValueTask<string> LineAsync(byte end, CancellationToken ct)
        {
            var sb = new List<byte>();
            while (true)
            {
                byte b = await ByteAsync(ct);
                if (b == end) break;
                sb.Add(b);
                if (sb.Count > 1024) throw new InvalidDataException();
            }
            return Encoding.ASCII.GetString(sb.ToArray());
        }

        /// <summary>HTTP head up to the empty line (without it).</summary>
        public async ValueTask<string> HeadAsync(CancellationToken ct)
        {
            var sb = new StringBuilder();
            while (true)
            {
                sb.Append((char)await ByteAsync(ct));
                if (sb.Length >= 4 && sb[^1] == '\n' && sb[^2] == '\r' && sb[^3] == '\n' && sb[^4] == '\r')
                    return sb.ToString(0, sb.Length - 4);
                if (sb.Length > 64 * 1024) throw new InvalidDataException("header too large");
            }
        }

        public ReadOnlyMemory<byte> Leftover()
        {
            var m = _buf.AsMemory(_pos, _len - _pos).ToArray();
            _pos = _len;
            return m;
        }
    }
}
