using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NetBond;

public enum DnsVerdict { Allow, Ads, Adult, Site, Off }

/// <summary>
/// Small DNS server for the home network and the VPN: answers "this site does not exist" (0.0.0.0) for
/// blocked domains and passes everything else to public DNS servers. UDP and TCP, port 53.
/// </summary>
public sealed class DnsServer : IDisposable
{
    readonly Func<IPAddress, string, DnsVerdict> _decide;
    readonly Action<string> _log;
    readonly CancellationTokenSource _cts = new();
    readonly List<Socket> _udp = new();
    readonly List<TcpListener> _tcp = new();
    readonly ConcurrentDictionary<string, (byte[] resp, long expires)> _cache = new();
    static readonly IPEndPoint[] Upstreams =
    {
        new(IPAddress.Parse("1.1.1.1"), 53), new(IPAddress.Parse("8.8.8.8"), 53), new(IPAddress.Parse("77.88.8.8"), 53),
    };

    /// <summary>A query was answered: client, domain, verdict.</summary>
    public event Action<IPAddress, string, DnsVerdict>? Answered;
    public int Port { get; }
    public List<string> BoundTo { get; } = new();

    /// <summary>Where allowed questions go; null = public DNS servers without encryption.</summary>
    public Func<byte[], Task<byte[]?>>? Upstream;
    bool _anyBound;
    readonly HashSet<string> _bound = new();

    public DnsServer(int port, Func<IPAddress, string, DnsVerdict> decide, Action<string> log)
    {
        Port = port; _decide = decide; _log = log;
    }

    /// <summary>A new network appeared (e.g. the Wi-Fi hotspot was switched on): listen on it too.</summary>
    public void BindNewAddresses()
    {
        if (_anyBound || _cts.IsCancellationRequested) return;
        foreach (var a in LocalAddresses())
            if (!_bound.Contains(a.ToString()) && TryBind(a)) _log("DNS: слушаю ещё и " + a);
    }

    public bool ListensOn(string ip) => _anyBound || _bound.Contains(ip);

    public void ClearCache() => _cache.Clear();

    public void Start()
    {
        // one socket for all addresses; if something already uses port 53 on one address
        // (Windows connection sharing does), bind every other address separately
        // On Windows never take "all addresses": connection sharing (the Wi-Fi hotspot) needs port 53 on its own
        // address, and without it sharing does not start at all — phones hang on "obtaining IP address".
        if (OperatingSystem.IsWindows() || !TryBind(IPAddress.Any))
            foreach (var a in LocalAddresses()) TryBind(a);
        if (_udp.Count == 0) throw new IOException($"порт {Port} занят другой программой");
    }

    /// <summary>Windows connection sharing / Mobile hotspot network (192.168.137.x): its DNS belongs to Windows.</summary>
    public static bool IsSharingAddress(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return OperatingSystem.IsWindows() && b.Length == 4 && b[0] == 192 && b[1] == 168 && b[2] == 137;
    }

    static IEnumerable<IPAddress> LocalAddresses()
    {
        yield return IPAddress.Loopback;
        foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            System.Net.NetworkInformation.IPInterfaceProperties p;
            try { p = ni.GetIPProperties(); } catch { continue; }
            foreach (var u in p.UnicastAddresses)
                if (u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address) && !IsSharingAddress(u.Address)) yield return u.Address;
        }
    }

    bool TryBind(IPAddress a)
    {
        Socket? s = null;
        TcpListener? t = null;
        try
        {
            s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            if (OperatingSystem.IsWindows())
            {
                s.ExclusiveAddressUse = true;
                try { s.IOControl(-1744830452 /* SIO_UDP_CONNRESET */, new byte[] { 0 }, null); } catch { }
            }
            s.Bind(new IPEndPoint(a, Port));
            t = new TcpListener(a, Port);
            t.Start(64);
        }
        catch
        {
            s?.Dispose();
            try { t?.Stop(); } catch { }
            if (s != null && s.IsBound && t == null) { } // UDP worked but TCP did not: give up on this address
            return false;
        }
        _udp.Add(s); _tcp.Add(t);
        if (a.Equals(IPAddress.Any)) _anyBound = true; else _bound.Add(a.ToString());
        BoundTo.Add(a.Equals(IPAddress.Any) ? "все адреса" : a.ToString());
        _ = Task.Run(() => UdpLoop(s));
        _ = Task.Run(() => TcpLoop(t));
        return true;
    }

    async Task UdpLoop(Socket s)
    {
        var buf = new byte[4096];
        EndPoint any = new IPEndPoint(IPAddress.Any, 0);
        while (!_cts.IsCancellationRequested)
        {
            SocketReceiveFromResult r;
            try { r = await s.ReceiveFromAsync(buf, SocketFlags.None, any, _cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch { continue; }
            var q = buf.AsSpan(0, r.ReceivedBytes).ToArray();
            var from = (IPEndPoint)r.RemoteEndPoint;
            _ = Task.Run(async () =>
            {
                var resp = await Answer(q, from.Address, false);
                if (resp != null) try { await s.SendToAsync(resp, SocketFlags.None, from); } catch { }
            });
        }
    }

    async Task TcpLoop(TcpListener l)
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(_cts.Token); } catch { return; }
            _ = Task.Run(async () =>
            {
                using var cl = c;
                try
                {
                    var st = cl.GetStream();
                    var from = ((IPEndPoint)cl.Client.RemoteEndPoint!).Address;
                    using var to = new CancellationTokenSource(10_000);
                    var len = new byte[2];
                    while (true)
                    {
                        await st.ReadExactlyAsync(len, to.Token);
                        var q = new byte[BinaryPrimitives.ReadUInt16BigEndian(len)];
                        await st.ReadExactlyAsync(q, to.Token);
                        var resp = await Answer(q, from, true);
                        if (resp == null) return;
                        var outb = new byte[resp.Length + 2];
                        BinaryPrimitives.WriteUInt16BigEndian(outb, (ushort)resp.Length);
                        resp.CopyTo(outb, 2);
                        await st.WriteAsync(outb, to.Token);
                    }
                }
                catch { }
            });
        }
    }

    async Task<byte[]?> Answer(byte[] q, IPAddress client, bool tcp)
    {
        if (q.Length < 12 || (q[2] & 0x80) != 0) return null; // not a query
        if (BinaryPrimitives.ReadUInt16BigEndian(q.AsSpan(4)) != 1) return Error(q, 4);
        int pos = 12;
        var name = ReadName(q, ref pos);
        if (name == null || pos + 4 > q.Length) return Error(q, 1);
        ushort qtype = BinaryPrimitives.ReadUInt16BigEndian(q.AsSpan(pos));
        int qEnd = pos + 4;
        if (client.IsIPv4MappedToIPv6) client = client.MapToIPv4();

        var verdict = DnsVerdict.Allow;
        try { verdict = _decide(client, name); } catch { }
        try { Answered?.Invoke(client, name, verdict); } catch { }
        if (verdict != DnsVerdict.Allow) return Blocked(q, qEnd, qtype);

        var key = name.ToLowerInvariant() + "/" + qtype + (tcp ? "/t" : "");
        long now = Environment.TickCount64;
        if (_cache.TryGetValue(key, out var c) && c.expires > now)
        {
            var copy = (byte[])c.resp.Clone();
            copy[0] = q[0]; copy[1] = q[1];
            return copy;
        }
        byte[]? resp;
        if (Upstream != null) resp = await Upstream(q);
        else
        {
            resp = await ForwardPlain(q, tcp);
            if (resp == null && tcp) resp = await ForwardPlain(q, false); // some networks block DNS over TCP
        }
        if (resp == null) return Error(q, 2); // SERVFAIL
        int ttl = MinTtl(resp);
        if (ttl > 0)
        {
            if (_cache.Count > 20_000) _cache.Clear();
            _cache[key] = (resp, now + Math.Clamp(ttl, 5, 600) * 1000L);
        }
        // too big for UDP (answers from DNS-over-HTTPS can be): tell the device to ask again over TCP
        if (!tcp && resp.Length > 1232)
        {
            var t = new byte[qEnd];
            Array.Copy(resp, t, Math.Min(qEnd, resp.Length));
            Array.Copy(q, 4, t, 4, qEnd - 4);
            t[2] = (byte)(resp[2] | 0x02);
            t[6] = t[7] = t[8] = t[9] = t[10] = t[11] = 0;
            return t;
        }
        return resp;
    }

    /// <summary>Asks public DNS servers directly (not encrypted).</summary>
    public static async Task<byte[]?> ForwardPlain(byte[] q, bool tcp)
    {
        foreach (var up in Upstreams)
        {
            try
            {
                using var to = new CancellationTokenSource(tcp ? 4000 : 1500);
                if (!tcp)
                {
                    using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    await s.ConnectAsync(up, to.Token);
                    await s.SendAsync(q, SocketFlags.None, to.Token);
                    var buf = new byte[4096];
                    while (true)
                    {
                        int n = await s.ReceiveAsync(buf, SocketFlags.None, to.Token);
                        if (n >= 12 && buf[0] == q[0] && buf[1] == q[1]) return buf[..n];
                    }
                }
                using var c = new TcpClient();
                await c.ConnectAsync(up, to.Token);
                var st = c.GetStream();
                var lenq = new byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(lenq, (ushort)q.Length);
                await st.WriteAsync(lenq, to.Token);
                await st.WriteAsync(q, to.Token);
                var len = new byte[2];
                await st.ReadExactlyAsync(len, to.Token);
                var r = new byte[BinaryPrimitives.ReadUInt16BigEndian(len)];
                await st.ReadExactlyAsync(r, to.Token);
                return r;
            }
            catch { }
        }
        return null;
    }

    /// <summary>"Blocked": 0.0.0.0 / :: for A / AAAA, empty answer for anything else.</summary>
    static byte[] Blocked(byte[] q, int qEnd, ushort qtype)
    {
        int rdlen = qtype == 1 ? 4 : qtype == 28 ? 16 : 0;
        var r = new byte[qEnd + (rdlen > 0 ? 12 + rdlen : 0)];
        Array.Copy(q, r, qEnd);
        r[2] = (byte)(0x80 | (q[2] & 0x01)); // QR, keep RD
        r[3] = 0x80;                          // RA, NOERROR
        r[6] = 0; r[7] = (byte)(rdlen > 0 ? 1 : 0);
        r[8] = r[9] = r[10] = r[11] = 0;
        if (rdlen > 0)
        {
            int p = qEnd;
            r[p++] = 0xC0; r[p++] = 12;        // name: pointer to the question
            BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(p), qtype); p += 2;
            BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(p), 1); p += 2;
            BinaryPrimitives.WriteUInt32BigEndian(r.AsSpan(p), 60); p += 4;
            BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(p), (ushort)rdlen); // address all zeros
        }
        return r;
    }

    /// <summary>A DNS question for name/type.</summary>
    public static byte[] BuildQuery(string name, ushort type)
    {
        var ms = new MemoryStream();
        var id = (ushort)Random.Shared.Next(1, 65535);
        ms.Write(new byte[] { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 });
        foreach (var part in name.TrimEnd('.').Split('.'))
        {
            var b = Encoding.ASCII.GetBytes(part);
            ms.WriteByte((byte)b.Length);
            ms.Write(b);
        }
        ms.Write(new byte[] { 0, (byte)(type >> 8), (byte)type, 0, 1 });
        return ms.ToArray();
    }

    /// <summary>IPv4 addresses in an answer.</summary>
    public static List<IPAddress> ReadA(byte[] r)
    {
        var list = new List<IPAddress>();
        try
        {
            int qd = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(4)), an = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(6));
            int pos = 12;
            for (int i = 0; i < qd; i++) { if (!SkipName(r, ref pos)) return list; pos += 4; }
            for (int i = 0; i < an; i++)
            {
                if (!SkipName(r, ref pos) || pos + 10 > r.Length) break;
                ushort type = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(pos));
                int len = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(pos + 8));
                if (type == 1 && len == 4 && pos + 14 <= r.Length) list.Add(new IPAddress(r.AsSpan(pos + 10, 4)));
                pos += 10 + len;
            }
        }
        catch { }
        return list;
    }

    static byte[] Error(byte[] q, int rcode)
    {
        var r = new byte[12];
        Array.Copy(q, r, 12);
        r[2] = (byte)(0x80 | (q[2] & 0x01));
        r[3] = (byte)(0x80 | rcode);
        for (int i = 4; i < 12; i++) r[i] = 0;
        return r;
    }

    static string? ReadName(byte[] m, ref int pos)
    {
        var sb = new StringBuilder();
        int jumps = 0, p = pos;
        bool jumped = false;
        while (p < m.Length)
        {
            int len = m[p];
            if (len == 0) { p++; if (!jumped) pos = p; return sb.Length == 0 ? "." : sb.ToString(); }
            if ((len & 0xC0) == 0xC0)
            {
                if (p + 1 >= m.Length || ++jumps > 10) return null;
                if (!jumped) pos = p + 2;
                p = ((len & 0x3F) << 8) | m[p + 1];
                jumped = true;
                continue;
            }
            if (p + 1 + len > m.Length) return null;
            if (sb.Length > 0) sb.Append('.');
            sb.Append(Encoding.ASCII.GetString(m, p + 1, len));
            p += 1 + len;
        }
        return null;
    }

    static bool SkipName(byte[] m, ref int pos)
    {
        while (pos < m.Length)
        {
            int len = m[pos];
            if (len == 0) { pos++; return true; }
            if ((len & 0xC0) == 0xC0) { pos += 2; return true; }
            pos += 1 + len;
        }
        return false;
    }

    /// <summary>Smallest TTL among the answers (0 = do not cache). Errors other than "no such name" are not cached.</summary>
    static int MinTtl(byte[] r)
    {
        try
        {
            int rcode = r[3] & 0x0F;
            if ((r[2] & 0x02) != 0) return 0; // truncated
            if (rcode == 3) return 30;
            if (rcode != 0) return 0;
            int qd = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(4)), an = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(6));
            int pos = 12;
            for (int i = 0; i < qd; i++) { if (!SkipName(r, ref pos)) return 0; pos += 4; }
            if (an == 0) return 30;
            int min = int.MaxValue;
            for (int i = 0; i < an; i++)
            {
                if (!SkipName(r, ref pos) || pos + 10 > r.Length) return 0;
                int ttl = (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32BigEndian(r.AsSpan(pos + 4)));
                min = Math.Min(min, ttl);
                pos += 10 + BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(pos + 8));
            }
            return min == int.MaxValue ? 0 : min;
        }
        catch { return 0; }
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var s in _udp) s.Dispose();
        foreach (var t in _tcp) try { t.Stop(); } catch { }
    }
}
