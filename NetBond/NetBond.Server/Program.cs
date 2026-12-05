using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using NetBond;

// NetBond server: runs on your VPS. Phones' links come in here, data is put back together and
// sent to the internet. Only people with one of the keys can connect.
//
//   netbond-server                 start (first start creates a key and prints it)
//   netbond-server add-key NAME    make a key for a person
//   netbond-server remove-key NAME take it away
//   netbond-server keys            list keys

var cfgPath = Environment.GetEnvironmentVariable("NETBOND_CONFIG")
    ?? Path.Combine(AppContext.BaseDirectory, "netbond-server.json");
var cfg = ServerConfig.Load(cfgPath);

string? cmd = args.Length > 0 ? args[0] : null;
switch (cmd)
{
    case "add-key":
    {
        var name = args.Length > 1 ? args[1] : "key" + (cfg.Keys.Count + 1);
        if (cfg.Keys.Any(k => k.Name == name)) { Console.WriteLine($"Ключ «{name}» уже есть"); return 1; }
        var k = new KeyEntry { Name = name, Key = SecureLink.NewKeyText() };
        cfg.Keys.Add(k);
        cfg.Save(cfgPath);
        Console.WriteLine($"Ключ для «{name}»: {k.Key}");
        Console.WriteLine("Перезапустите сервер, чтобы он начал действовать (systemctl restart netbond).");
        return 0;
    }
    case "remove-key":
    {
        if (args.Length < 2) { Console.WriteLine("Укажите имя: remove-key NAME"); return 1; }
        int n = cfg.Keys.RemoveAll(k => k.Name == args[1]);
        cfg.Save(cfgPath);
        Console.WriteLine(n > 0 ? $"Ключ «{args[1]}» удалён. Перезапустите сервер." : "Такого ключа нет");
        return 0;
    }
    case "keys":
        foreach (var k in cfg.Keys) Console.WriteLine($"{k.Name,-20} {k.Key}");
        return 0;
    case "help" or "--help" or "-h":
        Console.WriteLine("netbond-server [add-key NAME | remove-key NAME | keys]   (настройки: " + cfgPath + ")");
        return 0;
}

for (int i = 0; i < args.Length - 1; i++)
    if (args[i] == "--port") cfg.Port = int.Parse(args[i + 1]);

if (cfg.Keys.Count == 0)
{
    cfg.Keys.Add(new KeyEntry { Name = "me", Key = SecureLink.NewKeyText() });
    cfg.Save(cfgPath);
    Console.WriteLine("Создан первый ключ доступа (сохранён в " + cfgPath + "):");
    Console.WriteLine();
    Console.WriteLine("    " + cfg.Keys[0].Key);
    Console.WriteLine();
}

var keyBytes = cfg.Keys.Select(k => SecureLink.DeriveKey(k.Key)).ToList();
var groups = new ConcurrentDictionary<(int, Guid), MuxSession>();
void Log(string s) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {s}");

TcpListener listener;
try
{
    listener = new TcpListener(IPAddress.IPv6Any, cfg.Port);
    listener.Server.DualMode = true;
}
catch (SocketException)
{
    listener = new TcpListener(IPAddress.Any, cfg.Port); // no IPv6 on this machine
}
listener.Start(256);
Log($"NetBond сервер слушает порт {cfg.Port}, ключей: {cfg.Keys.Count}");

_ = Task.Run(async () =>
{
    while (true)
    {
        await Task.Delay(10_000);
        foreach (var (id, s) in groups)
        {
            s.Sweep();
            bool remove;
            lock (groups) remove = s.NoLinksMs > 120_000 && groups.TryRemove(id, out _);
            if (remove)
            {
                s.Close();
                Log($"[{cfg.Keys[id.Item1].Name}] сессия закрыта (нет каналов 2 мин)");
            }
        }
    }
});

while (true)
{
    var sock = await listener.AcceptSocketAsync();
    _ = Task.Run(() => HandleLink(sock));
}

async Task HandleLink(Socket sock)
{
    var remoteEp = sock.RemoteEndPoint?.ToString() ?? "?";
    try
    {
        sock.NoDelay = true;
        using var cts = new CancellationTokenSource(10_000);
        MuxSession? session = null;
        var (sl, group, keyIndex) = await SecureLink.ServerHandshakeAsync(sock, keyBytes, (ki, g) =>
        {
            lock (groups)
            {
                if (groups.TryGetValue((ki, g), out session)) return true;
                var s = new MuxSession(isServer: true);
                s.OpenRequested += st => _ = Task.Run(() => OpenTarget(st, cfg));
                groups[(ki, g)] = session = s;
                return false;
            }
        }, cts.Token);
        var link = new MuxLink(sl, remoteEp);
        await link.ReadConfirmAsync(cts.Token);
        session!.AddLink(link);
        var who = cfg.Keys[keyIndex].Name;
        Log($"[{who}] + канал {remoteEp} (всего {session.LinkCount})");
        await link.Completion;
        Log($"[{who}] − канал {remoteEp} ({link.CloseReason}), осталось {session.LinkCount}");
    }
    catch (Exception ex)
    {
        if (ex.Message == "wrong key") Log($"отклонено подключение {remoteEp}: неверный ключ");
        try { sock.Dispose(); } catch { }
    }
}

static async Task OpenTarget(MuxStream st, ServerConfig cfg)
{
    if (st.Host == null) { st.SendOpened(1); st.Abort(); return; }
    Socket? s = null;
    byte status = 1;
    try
    {
        using var cts = new CancellationTokenSource(15_000);
        IPAddress[] ips;
        if (IPAddress.TryParse(st.Host, out var ip)) ips = new[] { ip };
        else
        {
            try { ips = await Dns.GetHostAddressesAsync(st.Host, cts.Token); }
            catch { status = 3; throw; }
        }
        ips = ips.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
        if (!cfg.AllowPrivateTargets && ips.Any(IsPrivate)) { status = 2; throw new IOException("private"); }
        foreach (var a in ips)
        {
            var sk = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try { await sk.ConnectAsync(new IPEndPoint(a, st.Port), cts.Token); s = sk; break; }
            catch { sk.Dispose(); if (cts.IsCancellationRequested) break; }
        }
        if (s == null) throw new IOException("connect failed");
    }
    catch
    {
        st.SendOpened(status);
        await st.DisposeAsync();
        return;
    }
    st.SendOpened(0);
    await Relay.RunAsync(new SocketRemote(s), st);
}

static bool IsPrivate(IPAddress a)
{
    if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
    if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any)) return true;
    if (a.AddressFamily == AddressFamily.InterNetworkV6)
        return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6UniqueLocal;
    var b = a.GetAddressBytes();
    return b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 169 && b[1] == 254)
        || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
        || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
}

sealed class KeyEntry
{
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
}

sealed class ServerConfig
{
    public int Port { get; set; } = 7443;
    /// <summary>Allow clients to reach the server's own local network (off: safer).</summary>
    public bool AllowPrivateTargets { get; set; }
    public List<KeyEntry> Keys { get; set; } = new();

    static readonly JsonSerializerOptions J = new() { WriteIndented = true };

    public static ServerConfig Load(string path)
    {
        try { if (File.Exists(path)) return JsonSerializer.Deserialize<ServerConfig>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) { Console.WriteLine("Не удалось прочитать " + path + ": " + ex.Message); Environment.Exit(1); }
        return new ServerConfig();
    }

    public void Save(string path)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(this, J));
        try { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
    }
}
