using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace NetBond;

/// <summary>Settings page of the router for the home network: HTTPS, admin password, plain HTML forms (no scripts).</summary>
public sealed class WebAdmin : IDisposable
{
    readonly RouterHost _host;
    readonly TcpListener _listener;
    readonly X509Certificate2 _cert;
    readonly Action<string> _log;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<string, DateTime> _sessions = new();
    readonly ConcurrentDictionary<string, (int fails, long until)> _bad = new();
    public int Port { get; }

    public WebAdmin(RouterHost host, int port, string certPath, Action<string> log)
    {
        _host = host; Port = port; _log = log;
        _cert = CloudServer.LoadOrCreateCert(certPath);
        _listener = new TcpListener(IPAddress.Any, port);
    }

    public void Start()
    {
        _listener.Start(32);
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                Socket s;
                try { s = await _listener.AcceptSocketAsync(_cts.Token); } catch { return; }
                _ = Task.Run(() => Handle(s));
            }
        });
        _log($"Веб-страница роутера: порт {Port}");
    }

    async Task Handle(Socket sock)
    {
        var ip = (sock.RemoteEndPoint as IPEndPoint)?.Address;
        try
        {
            // only from the home network / this computer
            if (ip == null || !(IPAddress.IsLoopback(ip) || IsPrivate(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip))) return;
            using var ns = new NetworkStream(sock, true);
            using var ssl = new SslStream(ns, false);
            using (var hs = new CancellationTokenSource(15_000))
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _cert }, hs.Token);
            var conn = new CloudServer.HttpConn(ssl);
            while (!_cts.IsCancellationRequested)
            {
                var req = await conn.ReadRequestAsync(TimeSpan.FromSeconds(60));
                if (req == null) return;
                await Serve(conn, req, ip.ToString());
                if (!req.KeepAlive) return;
            }
        }
        catch { }
        finally { try { sock.Dispose(); } catch { } }
    }

    static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254));
    }

    async Task Serve(CloudServer.HttpConn c, CloudServer.HttpReq r, string ip)
    {
        var form = new Dictionary<string, string>();
        if (r.Method == "POST")
        {
            var ms = new MemoryStream();
            long len = long.TryParse(r.Headers.GetValueOrDefault("content-length", "0"), out var l) ? l : 0;
            if (len > 256 * 1024) { await r.SkipBodyAsync(c); await Send(c, 413, "Слишком большой запрос"); return; }
            await r.CopyBodyAsync(c, ms);
            foreach (var kv in Encoding.UTF8.GetString(ms.ToArray()).Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var i = kv.IndexOf('=');
                var k = WebUtility.UrlDecode(i < 0 ? kv : kv[..i]);
                var v = i < 0 ? "" : WebUtility.UrlDecode(kv[(i + 1)..]);
                form[k] = form.TryGetValue(k, out var old) ? old + "\n" + v : v;
            }
            // forms only from this page (the cookie is SameSite=Strict too)
            var origin = r.Headers.GetValueOrDefault("origin", "");
            if (origin.Length > 0 && !origin.EndsWith(":" + Port)) { await Send(c, 403, "Запрос не с этой страницы"); return; }
        }
        else await r.SkipBodyAsync(c);

        var path = r.Path.Split('?')[0];
        var cookie = r.Headers.GetValueOrDefault("cookie", "");
        var sid = cookie.Split(';').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("nb="))?[3..];
        bool authed = sid != null && _sessions.TryGetValue(sid, out var exp) && exp > DateTime.UtcNow;

        if (path == "/login" && r.Method == "POST")
        {
            if (_bad.TryGetValue(ip, out var b) && b.fails >= 5 && Environment.TickCount64 < b.until)
            { await Send(c, 429, _host.WebLogin("Слишком много неверных паролей. Подождите 10 минут.")); return; }
            if (_host.Config.WebPasswordHash.Length > 0 && _host.Config.CheckPassword(form.GetValueOrDefault("password", "")))
            {
                _bad.TryRemove(ip, out _);
                var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                _sessions[id] = DateTime.UtcNow.AddDays(7);
                await Redirect(c, "/", $"nb={id}; Path=/; HttpOnly; Secure; SameSite=Strict; Max-Age=604800");
                return;
            }
            var cur = _bad.GetOrAdd(ip, (0, 0));
            _bad[ip] = (cur.fails + 1, Environment.TickCount64 + 600_000);
            await Send(c, 200, _host.WebLogin("Неверный пароль"));
            return;
        }
        if (path == "/logout") { if (sid != null) _sessions.TryRemove(sid, out _); await Redirect(c, "/", "nb=; Path=/; Max-Age=0"); return; }
        if (!authed) { await Send(c, 200, _host.WebLogin(null)); return; }

        if (r.Method == "POST")
        {
            var msg = await _host.WebAction(path, form);
            await Redirect(c, "/?m=" + WebUtility.UrlEncode(msg ?? "") + "#" + path.Trim('/'), null);
            return;
        }
        var q = r.Path.Contains("?m=") ? WebUtility.UrlDecode(r.Path[(r.Path.IndexOf("?m=") + 3)..]) : null;
        await Send(c, 200, _host.WebPage(q));
    }

    static Task Send(CloudServer.HttpConn c, int code, string html) =>
        c.SendAsync(code, code == 200 ? "OK" : "Error", new()
        {
            ["Content-Type"] = "text/html; charset=utf-8",
            ["Cache-Control"] = "no-store",
            ["X-Frame-Options"] = "DENY",
            ["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'",
        }, html);

    static Task Redirect(CloudServer.HttpConn c, string to, string? setCookie)
    {
        var h = new Dictionary<string, string> { ["Location"] = to, ["Cache-Control"] = "no-store" };
        if (setCookie != null) h["Set-Cookie"] = setCookie;
        return c.SendAsync(303, "See Other", h, "");
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
    }
}
