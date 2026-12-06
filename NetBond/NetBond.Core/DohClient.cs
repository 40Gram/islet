using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace NetBond;

/// <summary>
/// Encrypted DNS (DNS-over-HTTPS): questions go to Quad9 / Cloudflare / Mullvad inside HTTPS,
/// so the internet provider does not see which sites are opened. If the chosen one fails, the others are tried.
/// </summary>
public sealed class DohClient
{
    public sealed record ProviderInfo(string Id, string Name, string Url, string Host, string[] Ips);

    public static readonly ProviderInfo[] Providers =
    {
        new("quad9", "Quad9 (Швейцария)", "https://dns.quad9.net/dns-query", "dns.quad9.net", new[] { "9.9.9.9", "149.112.112.112" }),
        new("cloudflare", "Cloudflare", "https://cloudflare-dns.com/dns-query", "cloudflare-dns.com", new[] { "1.1.1.1", "1.0.0.1" }),
        new("mullvad", "Mullvad (Швеция)", "https://dns.mullvad.net/dns-query", "dns.mullvad.net", new[] { "194.242.2.2" }),
    };

    readonly Dictionary<string, HttpClient> _clients = new();
    readonly Dictionary<string, (IPAddress[] ips, long until)> _boot = new();
    readonly Dictionary<string, long> _badUntil = new();

    /// <summary>Chosen provider id.</summary>
    string _provider = "quad9";
    /// <summary>The chosen provider; changing it forgets which one answered last.</summary>
    public string Provider { get => _provider; set { if (_provider != value) { _provider = value; LastUsed = null; } } }
    /// <summary>Which provider answered last, when, and the last error.</summary>
    public string? LastUsed { get; private set; }
    public DateTime LastOk { get; private set; }
    public string? LastError { get; private set; }
    public long Queries, Failures;

    public static ProviderInfo Find(string id) => Providers.FirstOrDefault(p => p.Id == id) ?? Providers[0];

    /// <summary>Asks the chosen provider, then the others. null = none answered.</summary>
    public async Task<byte[]?> QueryAsync(byte[] q)
    {
        Interlocked.Increment(ref Queries);
        var order = Providers.OrderBy(p => p.Id == Provider ? 0 : 1).ToList();
        long now = Environment.TickCount64;
        // a provider that just failed is tried last for a minute
        order = order.OrderBy(p => _badUntil.GetValueOrDefault(p.Id) > now ? 1 : 0).ToList();
        foreach (var p in order)
        {
            try
            {
                var r = await Ask(p, q);
                if (r != null)
                {
                    LastUsed = p.Name; LastOk = DateTime.Now;
                    return r;
                }
            }
            catch (Exception ex)
            {
                LastError = $"{p.Name}: {(ex.InnerException ?? ex).Message}";
                lock (_badUntil) _badUntil[p.Id] = Environment.TickCount64 + 60_000;
            }
        }
        Interlocked.Increment(ref Failures);
        return null;
    }

    async Task<byte[]?> Ask(ProviderInfo p, byte[] q)
    {
        var http = Client(p);
        // the query id is 0 in DNS-over-HTTPS; put the real one back in the answer
        var body = (byte[])q.Clone();
        body[0] = body[1] = 0;
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
        using var req = new HttpRequestMessage(HttpMethod.Post, p.Url) { Content = content };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-message"));
        using var cts = new CancellationTokenSource(4000);
        using var resp = await http.SendAsync(req, cts.Token);
        if (!resp.IsSuccessStatusCode) throw new IOException("HTTP " + (int)resp.StatusCode);
        var r = await resp.Content.ReadAsByteArrayAsync(cts.Token);
        if (r.Length < 12) throw new IOException("пустой ответ");
        r[0] = q[0]; r[1] = q[1];
        return r;
    }

    HttpClient Client(ProviderInfo p)
    {
        lock (_clients)
        {
            if (_clients.TryGetValue(p.Id, out var c)) return c;
            var h = new SocketsHttpHandler
            {
                UseProxy = false,
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                // connect to the provider by IP found without the system DNS: the system DNS may be us
                ConnectCallback = async (ctx, ct) =>
                {
                    Exception? last = null;
                    foreach (var ip in await Bootstrap(p))
                    {
                        var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            to.CancelAfter(3000);
                            await s.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), to.Token);
                            return new NetworkStream(s, true);
                        }
                        catch (Exception ex) { s.Dispose(); last = ex; }
                    }
                    throw last ?? new IOException("нет адреса");
                },
            };
            c = new HttpClient(h) { DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
            _clients[p.Id] = c;
            return c;
        }
    }

    /// <summary>The provider's addresses: asked once an hour from public DNS directly, built-in ones as a fallback.</summary>
    async Task<IPAddress[]> Bootstrap(ProviderInfo p)
    {
        lock (_boot) if (_boot.TryGetValue(p.Id, out var b) && b.until > Environment.TickCount64) return b.ips;
        var list = new List<IPAddress>();
        try
        {
            var q = DnsServer.BuildQuery(p.Host, 1);
            var r = await DnsServer.ForwardPlain(q, false);
            if (r != null) list.AddRange(DnsServer.ReadA(r));
        }
        catch { }
        foreach (var ip in p.Ips) { var a = IPAddress.Parse(ip); if (!list.Contains(a)) list.Add(a); }
        var arr = list.ToArray();
        lock (_boot) _boot[p.Id] = (arr, Environment.TickCount64 + 3600_000);
        return arr;
    }
}
