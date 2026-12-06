using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace NetBond;

/// <summary>
/// Small WebDAV server over HTTPS: a network folder that phone apps (FolderSync, PhotoSync…) upload
/// new photos and videos to automatically. Every person has their own folder and password.
/// </summary>
public sealed class CloudServer : IDisposable
{
    readonly int _port;
    readonly Func<string, string, string?> _auth; // (login, password) -> user's root folder or null
    readonly Action<string> _log;
    readonly X509Certificate2 _cert;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<string, (int fails, long until)> _bad = new();
    TcpListener? _listener;
    /// <summary>A file finished uploading: (root folder, full path).</summary>
    public event Action<string, string>? Uploaded;

    public CloudServer(int port, string certPath, Func<string, string, string?> auth, Action<string> log)
    {
        _port = port;
        _auth = auth;
        _log = log;
        _cert = LoadOrCreateCert(certPath);
    }

    public string CertFingerprint => _cert.GetCertHashString(HashAlgorithmName.SHA256);

    internal static X509Certificate2 LoadOrCreateCert(string path)
    {
        if (File.Exists(path))
        {
            try { return new X509Certificate2(File.ReadAllBytes(path), (string?)null, X509KeyStorageFlags.Exportable); } catch { }
        }
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=NetBond cloud", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
        var pfx = cert.Export(X509ContentType.Pfx);
        File.WriteAllBytes(path, pfx);
        // Windows needs the key loaded from PFX to use it in SslStream
        return new X509Certificate2(pfx, (string?)null, X509KeyStorageFlags.Exportable);
    }

    public void Start()
    {
        TcpListener l;
        try { l = new TcpListener(IPAddress.IPv6Any, _port); l.Server.DualMode = true; l.Start(64); }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressFamilyNotSupported or SocketError.ProtocolNotSupported)
        { l = new TcpListener(IPAddress.Any, _port); l.Start(64); }
        _listener = l;
        _log($"Облако (автозагрузка с телефона) слушает порт {_port}");
        _ = Task.Run(AcceptLoop);
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            Socket s;
            try { s = await _listener!.AcceptSocketAsync(_cts.Token); }
            catch { if (_cts.IsCancellationRequested) return; await Task.Delay(100); continue; }
            _ = Task.Run(() => Handle(s));
        }
    }

    async Task Handle(Socket sock)
    {
        var ip = (sock.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
        try
        {
            using var ns = new NetworkStream(sock, true);
            using var ssl = new SslStream(ns, false);
            using (var hs = new CancellationTokenSource(15_000))
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _cert }, hs.Token);
            var conn = new HttpConn(ssl);
            while (!_cts.IsCancellationRequested)
            {
                var req = await conn.ReadRequestAsync(TimeSpan.FromSeconds(120));
                if (req == null) return;
                bool keep = await Serve(conn, req, ip);
                if (!keep) return;
            }
        }
        catch { }
        finally { try { sock.Dispose(); } catch { } }
    }

    async Task<bool> Serve(HttpConn c, HttpReq r, string ip)
    {
        if (_bad.TryGetValue(ip, out var b) && b.fails >= 10 && Environment.TickCount64 < b.until)
        {
            await r.SkipBodyAsync(c);
            await c.SendAsync(429, "Too Many Requests", null, "Слишком много неверных паролей, подождите 10 минут");
            return false;
        }
        string? root = null;
        if (r.Headers.TryGetValue("authorization", out var auth) && auth.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var pair = Encoding.UTF8.GetString(Convert.FromBase64String(auth[6..].Trim()));
                int i = pair.IndexOf(':');
                if (i > 0) root = _auth(pair[..i], pair[(i + 1)..]);
            }
            catch { }
            if (root == null)
            {
                var cur = _bad.GetOrAdd(ip, (0, 0));
                _bad[ip] = (cur.fails + 1, Environment.TickCount64 + 600_000);
            }
            else _bad.TryRemove(ip, out _);
        }
        if (root == null)
        {
            await r.SkipBodyAsync(c);
            await c.SendAsync(401, "Unauthorized", new() { ["WWW-Authenticate"] = "Basic realm=\"NetBond\"" }, "");
            return r.KeepAlive;
        }
        Directory.CreateDirectory(root);

        string rel = Uri.UnescapeDataString(r.Path.Split('?')[0]).Replace('\\', '/');
        string full;
        try { full = Path.GetFullPath(Path.Combine(root, rel.TrimStart('/'))); }
        catch { await r.SkipBodyAsync(c); await c.SendAsync(400, "Bad Request", null, ""); return r.KeepAlive; }
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!(full + Path.DirectorySeparatorChar).StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        { await r.SkipBodyAsync(c); await c.SendAsync(403, "Forbidden", null, ""); return r.KeepAlive; }

        switch (r.Method)
        {
            case "OPTIONS":
                await c.SendAsync(200, "OK", new() { ["DAV"] = "1,2", ["Allow"] = "OPTIONS, GET, HEAD, PUT, DELETE, MKCOL, MOVE, COPY, PROPFIND, PROPPATCH, LOCK, UNLOCK", ["MS-Author-Via"] = "DAV" }, "");
                return r.KeepAlive;
            case "PROPFIND":
            {
                await r.SkipBodyAsync(c);
                bool isDir = Directory.Exists(full), isFile = File.Exists(full);
                if (!isDir && !isFile) { await c.SendAsync(404, "Not Found", null, ""); return r.KeepAlive; }
                var depth = r.Headers.GetValueOrDefault("depth", "1");
                var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><D:multistatus xmlns:D=\"DAV:\">");
                string baseHref = "/" + string.Join('/', rel.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));
                AddProp(sb, isDir ? new DirectoryInfo(full) : new FileInfo(full), baseHref);
                if (isDir && depth != "0")
                    foreach (var e in new DirectoryInfo(full).EnumerateFileSystemInfos())
                        if (!e.Name.EndsWith(".part")) AddProp(sb, e, baseHref.TrimEnd('/') + "/" + Uri.EscapeDataString(e.Name));
                sb.Append("</D:multistatus>");
                await c.SendAsync(207, "Multi-Status", new() { ["Content-Type"] = "application/xml; charset=utf-8" }, sb.ToString());
                return r.KeepAlive;
            }
            case "GET": case "HEAD":
            {
                await r.SkipBodyAsync(c);
                if (Directory.Exists(full))
                {
                    var names = new DirectoryInfo(full).EnumerateFileSystemInfos().Select(e => WebUtility.HtmlEncode(e.Name));
                    await c.SendAsync(200, "OK", new() { ["Content-Type"] = "text/html; charset=utf-8" },
                        "<html><body><h3>NetBond</h3>" + string.Join("<br>", names) + "</body></html>", r.Method == "HEAD");
                    return r.KeepAlive;
                }
                if (!File.Exists(full)) { await c.SendAsync(404, "Not Found", null, ""); return r.KeepAlive; }
                await c.SendFileAsync(full, r.Headers.GetValueOrDefault("range"), r.Method == "HEAD");
                return r.KeepAlive;
            }
            case "PUT":
            {
                if (Directory.Exists(full)) { await r.SkipBodyAsync(c); await c.SendAsync(405, "Method Not Allowed", null, ""); return r.KeepAlive; }
                var dir = Path.GetDirectoryName(full)!;
                Directory.CreateDirectory(dir);
                bool existed = File.Exists(full);
                var tmp = full + ".part";
                await using (var f = File.Create(tmp)) await r.CopyBodyAsync(c, f);
                File.Move(tmp, full, true);
                Uploaded?.Invoke(root, full);
                await c.SendAsync(existed ? 204 : 201, existed ? "No Content" : "Created", null, "");
                return r.KeepAlive;
            }
            case "MKCOL":
                await r.SkipBodyAsync(c);
                if (Directory.Exists(full) || File.Exists(full)) { await c.SendAsync(405, "Method Not Allowed", null, ""); return r.KeepAlive; }
                Directory.CreateDirectory(full);
                await c.SendAsync(201, "Created", null, "");
                return r.KeepAlive;
            case "DELETE":
                await r.SkipBodyAsync(c);
                if (full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar == rootFull) { await c.SendAsync(403, "Forbidden", null, ""); return r.KeepAlive; }
                if (Directory.Exists(full)) Directory.Delete(full, true);
                else if (File.Exists(full)) File.Delete(full);
                else { await c.SendAsync(404, "Not Found", null, ""); return r.KeepAlive; }
                await c.SendAsync(204, "No Content", null, "");
                return r.KeepAlive;
            case "MOVE": case "COPY":
            {
                await r.SkipBodyAsync(c);
                if (!r.Headers.TryGetValue("destination", out var dst)) { await c.SendAsync(400, "Bad Request", null, ""); return r.KeepAlive; }
                var dpath = Uri.TryCreate(dst, UriKind.Absolute, out var du) ? du.AbsolutePath : dst;
                var dfull = Path.GetFullPath(Path.Combine(root, Uri.UnescapeDataString(dpath).TrimStart('/')));
                if (!(dfull + Path.DirectorySeparatorChar).StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) { await c.SendAsync(403, "Forbidden", null, ""); return r.KeepAlive; }
                bool overwrite = r.Headers.GetValueOrDefault("overwrite", "T") != "F";
                bool exists = File.Exists(dfull) || Directory.Exists(dfull);
                if (exists && !overwrite) { await c.SendAsync(412, "Precondition Failed", null, ""); return r.KeepAlive; }
                Directory.CreateDirectory(Path.GetDirectoryName(dfull)!);
                if (File.Exists(full))
                {
                    if (r.Method == "MOVE") File.Move(full, dfull, true); else File.Copy(full, dfull, true);
                    if (r.Method == "COPY") Uploaded?.Invoke(root, dfull);
                }
                else if (Directory.Exists(full) && r.Method == "MOVE")
                {
                    if (Directory.Exists(dfull)) Directory.Delete(dfull, true);
                    Directory.Move(full, dfull);
                }
                else { await c.SendAsync(404, "Not Found", null, ""); return r.KeepAlive; }
                await c.SendAsync(exists ? 204 : 201, exists ? "No Content" : "Created", null, "");
                return r.KeepAlive;
            }
            case "LOCK":
            {
                await r.SkipBodyAsync(c);
                var token = "opaquelocktoken:" + Guid.NewGuid();
                var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?><D:prop xmlns:D=\"DAV:\"><D:lockdiscovery><D:activelock>" +
                          "<D:locktype><D:write/></D:locktype><D:lockscope><D:exclusive/></D:lockscope><D:depth>0</D:depth>" +
                          $"<D:timeout>Second-3600</D:timeout><D:locktoken><D:href>{token}</D:href></D:locktoken></D:activelock></D:lockdiscovery></D:prop>";
                await c.SendAsync(200, "OK", new() { ["Lock-Token"] = $"<{token}>", ["Content-Type"] = "application/xml; charset=utf-8" }, xml);
                return r.KeepAlive;
            }
            case "UNLOCK": case "PROPPATCH":
                await r.SkipBodyAsync(c);
                if (r.Method == "PROPPATCH")
                    await c.SendAsync(207, "Multi-Status", new() { ["Content-Type"] = "application/xml; charset=utf-8" },
                        $"<?xml version=\"1.0\" encoding=\"utf-8\"?><D:multistatus xmlns:D=\"DAV:\"><D:response><D:href>{WebUtility.HtmlEncode(r.Path)}</D:href><D:propstat><D:prop/><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response></D:multistatus>");
                else await c.SendAsync(204, "No Content", null, "");
                return r.KeepAlive;
            default:
                await r.SkipBodyAsync(c);
                await c.SendAsync(405, "Method Not Allowed", null, "");
                return r.KeepAlive;
        }
    }

    static void AddProp(StringBuilder sb, FileSystemInfo e, string href)
    {
        bool dir = e is DirectoryInfo;
        if (dir && !href.EndsWith('/')) href += "/";
        sb.Append("<D:response><D:href>").Append(WebUtility.HtmlEncode(href)).Append("</D:href><D:propstat><D:prop>");
        sb.Append("<D:displayname>").Append(WebUtility.HtmlEncode(e.Name)).Append("</D:displayname>");
        sb.Append("<D:getlastmodified>").Append(e.LastWriteTimeUtc.ToString("R", CultureInfo.InvariantCulture)).Append("</D:getlastmodified>");
        sb.Append("<D:creationdate>").Append(e.CreationTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append("</D:creationdate>");
        if (dir) sb.Append("<D:resourcetype><D:collection/></D:resourcetype>");
        else
        {
            var f = (FileInfo)e;
            sb.Append("<D:resourcetype/><D:getcontentlength>").Append(f.Length).Append("</D:getcontentlength>");
            sb.Append("<D:getcontenttype>").Append(Mime(f.Name)).Append("</D:getcontenttype>");
            sb.Append("<D:getetag>\"").Append(f.Length.ToString("x")).Append('-').Append(f.LastWriteTimeUtc.Ticks.ToString("x")).Append("\"</D:getetag>");
        }
        sb.Append("</D:prop><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response>");
    }

    public static string Mime(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".heic" => "image/heic", ".gif" => "image/gif", ".webp" => "image/webp",
        ".mp4" => "video/mp4", ".mov" => "video/quicktime", ".txt" => "text/plain", _ => "application/octet-stream",
    };

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch { }
    }

    // ------------------------------------------------------------------ tiny HTTP/1.1

    internal sealed class HttpReq
    {
        public string Method = "", Path = "", Version = "";
        public Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
        public bool KeepAlive => !Headers.GetValueOrDefault("connection", "").Equals("close", StringComparison.OrdinalIgnoreCase) && Version == "HTTP/1.1";
        bool _bodyDone;

        public async Task CopyBodyAsync(HttpConn c, Stream dst)
        {
            if (_bodyDone) return;
            _bodyDone = true;
            if (Headers.GetValueOrDefault("expect", "").Equals("100-continue", StringComparison.OrdinalIgnoreCase))
                await c.WriteRawAsync("HTTP/1.1 100 Continue\r\n\r\n");
            if (Headers.GetValueOrDefault("transfer-encoding", "").Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                while (true)
                {
                    var line = await c.ReadLineAsync() ?? throw new EndOfStreamException();
                    var n = long.Parse(line.Split(';')[0].Trim(), NumberStyles.HexNumber);
                    if (n == 0) { while (!string.IsNullOrEmpty(await c.ReadLineAsync())) { } break; }
                    await c.CopyAsync(dst, n);
                    await c.ReadLineAsync();
                }
            }
            else if (long.TryParse(Headers.GetValueOrDefault("content-length", "0"), out var len) && len > 0)
                await c.CopyAsync(dst, len);
        }

        public Task SkipBodyAsync(HttpConn c) => CopyBodyAsync(c, Stream.Null);
    }

    internal sealed class HttpConn
    {
        readonly Stream _s;
        readonly byte[] _buf = new byte[64 * 1024];
        int _pos, _len;
        public HttpConn(Stream s) { _s = s; }

        async Task<bool> Fill()
        {
            if (_pos < _len) return true;
            _pos = 0;
            _len = await _s.ReadAsync(_buf);
            return _len > 0;
        }

        public async Task<string?> ReadLineAsync()
        {
            var sb = new List<byte>();
            while (true)
            {
                if (!await Fill()) return sb.Count == 0 ? null : Encoding.UTF8.GetString(sb.ToArray());
                byte b = _buf[_pos++];
                if (b == '\n') break;
                if (b != '\r') sb.Add(b);
                if (sb.Count > 16 * 1024) throw new InvalidDataException("line too long");
            }
            return Encoding.UTF8.GetString(sb.ToArray());
        }

        public async Task<HttpReq?> ReadRequestAsync(TimeSpan idle)
        {
            var lineTask = ReadLineAsync();
            if (await Task.WhenAny(lineTask, Task.Delay(idle)) != lineTask) return null;
            var line = await lineTask;
            if (string.IsNullOrEmpty(line)) return null;
            var p = line.Split(' ');
            if (p.Length < 3) return null;
            var r = new HttpReq { Method = p[0].ToUpperInvariant(), Path = p[1], Version = p[2] };
            for (int i = 0; i < 100; i++)
            {
                var h = await ReadLineAsync();
                if (string.IsNullOrEmpty(h)) break;
                int c = h.IndexOf(':');
                if (c > 0) r.Headers[h[..c].Trim()] = h[(c + 1)..].Trim();
            }
            return r;
        }

        public async Task CopyAsync(Stream dst, long n)
        {
            while (n > 0)
            {
                if (!await Fill()) throw new EndOfStreamException();
                int k = (int)Math.Min(n, _len - _pos);
                await dst.WriteAsync(_buf.AsMemory(_pos, k));
                _pos += k;
                n -= k;
            }
        }

        public Task WriteRawAsync(string s) => _s.WriteAsync(Encoding.ASCII.GetBytes(s)).AsTask();

        public async Task SendAsync(int code, string reason, Dictionary<string, string>? headers, string body, bool headOnly = false)
        {
            var b = Encoding.UTF8.GetBytes(body);
            var sb = new StringBuilder($"HTTP/1.1 {code} {reason}\r\nContent-Length: {b.Length}\r\nServer: NetBond\r\n");
            if (headers != null) foreach (var kv in headers) sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            sb.Append("\r\n");
            await _s.WriteAsync(Encoding.UTF8.GetBytes(sb.ToString()));
            if (!headOnly && b.Length > 0) await _s.WriteAsync(b);
            await _s.FlushAsync();
        }

        public async Task SendFileAsync(string path, string? range, bool headOnly)
        {
            await using var f = File.OpenRead(path);
            long len = f.Length, start = 0, end = len - 1;
            int code = 200;
            if (range != null && range.StartsWith("bytes=") && !range.Contains(','))
            {
                var r = range[6..].Split('-');
                if (r[0].Length > 0) { start = long.Parse(r[0]); if (r[1].Length > 0) end = Math.Min(long.Parse(r[1]), len - 1); }
                else if (r[1].Length > 0) start = Math.Max(0, len - long.Parse(r[1]));
                code = 206;
            }
            long count = Math.Max(0, end - start + 1);
            var sb = new StringBuilder($"HTTP/1.1 {code} {(code == 206 ? "Partial Content" : "OK")}\r\nContent-Length: {count}\r\n");
            sb.Append($"Content-Type: {Mime(path)}\r\nAccept-Ranges: bytes\r\nLast-Modified: {File.GetLastWriteTimeUtc(path).ToString("R", CultureInfo.InvariantCulture)}\r\n");
            if (code == 206) sb.Append($"Content-Range: bytes {start}-{end}/{len}\r\n");
            sb.Append("\r\n");
            await _s.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()));
            if (!headOnly)
            {
                f.Position = start;
                var buf = new byte[64 * 1024];
                while (count > 0)
                {
                    int n = await f.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, count)));
                    if (n == 0) break;
                    await _s.WriteAsync(buf.AsMemory(0, n));
                    count -= n;
                }
            }
            await _s.FlushAsync();
        }
    }
}
