using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace NetBond;

public sealed class KeyEntry
{
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
}

public sealed class ServerConfig
{
    public int Port { get; set; } = 7443;
    /// <summary>Allow clients to reach the server's own local network (off: safer).</summary>
    public bool AllowPrivateTargets { get; set; }
    public List<KeyEntry> Keys { get; set; } = new();
    /// <summary>Ask the router to forward the port (UPnP), refreshed every 20 minutes.</summary>
    public bool Upnp { get; set; }
    /// <summary>Token from @BotFather; empty = no bot.</summary>
    public string TelegramToken { get; set; } = "";
    /// <summary>Chats allowed to control the server.</summary>
    public List<long> TelegramOwners { get; set; } = new();
    /// <summary>Send "/start CODE" to the bot to become an owner.</summary>
    public string PairCode { get; set; } = "";
    /// <summary>Linux server: switched off from Telegram ("netbond-server enable" to switch on).</summary>
    public bool Disabled { get; set; }
    /// <summary>People who use the bot (full = like the owner, limited = status + own cloud).</summary>
    public List<BotUser> BotUsers { get; set; } = new();
    /// <summary>Invitation links that were not used yet.</summary>
    public List<BotInvite> Invites { get; set; } = new();
    /// <summary>Cloud for photos: on/off, folder (empty = "cloud" next to the config), port (0 = server port + 1).</summary>
    public bool Cloud { get; set; } = true;
    public string CloudDir { get; set; } = "";
    public int CloudPort { get; set; }
    public int CloudPortOrDefault => CloudPort > 0 ? CloudPort : Port + 1;

    /// <summary>DNS server for the home network: ad blocking and parental control.</summary>
    public bool Dns { get; set; } = true;
    public bool AdBlock { get; set; } = true;
    public DateTime AdBlockPausedUntil { get; set; }
    /// <summary>Sites blocked / always allowed for everyone.</summary>
    public List<string> BlockSites { get; set; } = new();
    public List<string> AllowSites { get; set; } = new();
    /// <summary>Phones, TVs and computers seen on the home network (parental control rules).</summary>
    public List<NetDevice> Devices { get; set; } = new();
    /// <summary>Watch the home internet: tell when it went down, check speed every few hours.</summary>
    public bool Monitor { get; set; } = true;
    public bool SpeedChecks { get; set; } = true;
    public VpnConfig Vpn { get; set; } = new();

    static readonly JsonSerializerOptions J = new() { WriteIndented = true };

    public static ServerConfig Load(string path)
    {
        if (!File.Exists(path)) return new ServerConfig();
        return JsonSerializer.Deserialize<ServerConfig>(File.ReadAllText(path)) ?? new();
    }

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(this, J));
        try { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
    }

    public KeyEntry AddKey(string name)
    {
        var k = new KeyEntry { Name = name, Key = SecureLink.NewKeyText() };
        Keys.Add(k);
        return k;
    }
}

public sealed class NetDevice
{
    /// <summary>MAC address (12 hex digits) or "ip:..." when the MAC is not known.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    /// <summary>Block adult sites on this device.</summary>
    public bool Adult { get; set; }
    /// <summary>No internet at night: hours from..to (local time); Night = false: off.</summary>
    public bool Night { get; set; }
    public int NightFrom { get; set; } = 23;
    public int NightTo { get; set; } = 7;
    /// <summary>Internet switched off until this time (DateTime.MaxValue = until switched on).</summary>
    public DateTime OffUntil { get; set; }

    public bool IsOff(DateTime now)
    {
        if (OffUntil > now) return true;
        if (!Night) return false;
        int h = now.Hour;
        return NightFrom <= NightTo ? h >= NightFrom && h < NightTo : h >= NightFrom || h < NightTo;
    }
}

/// <summary>VPN (WireGuard): phones and laptops reach the internet through the home connection.</summary>
public sealed class VpnConfig
{
    public int Port { get; set; } = 51820;
    public string ServerPrivate { get; set; } = "";
    public string ServerPublic { get; set; } = "";
    /// <summary>First three numbers of the VPN network, e.g. "10.77.0".</summary>
    public string Subnet { get; set; } = "10.77.0";
    /// <summary>How the traffic gets out: "netnat" or "ics" (Windows connection sharing).</summary>
    public string Nat { get; set; } = "";
    public List<VpnPeer> Peers { get; set; } = new();
}

public sealed class VpnPeer
{
    public string Name { get; set; } = "";
    public string Public { get; set; } = "";
    public string Ip { get; set; } = "";
    public DateTime Created { get; set; }
}

public sealed class BotUser
{
    public long Chat { get; set; }
    public string Name { get; set; } = "";
    public bool Full { get; set; }
    /// <summary>Folder name inside the cloud.</summary>
    public string Folder { get; set; } = "";
    /// <summary>Login/password for automatic upload from the phone (WebDAV).</summary>
    public string DavLogin { get; set; } = "";
    public string DavPassword { get; set; } = "";
}

public sealed class BotInvite
{
    public string Code { get; set; } = "";
    public bool Full { get; set; }
    public DateTime ExpiresUtc { get; set; }
}

/// <summary>Info about one connected person for the UI.</summary>
public sealed record ServerClientInfo(string KeyName, int Links, int Streams, string[] LinkNames);

/// <summary>
/// The bonding server: accepts the phones' links, puts the data back together and sends it to
/// the internet. Used by the console server (VPS) and by the Windows app's "server" tab.
/// </summary>
public sealed class BondServer : IDisposable
{
    readonly ServerConfig _cfg;
    readonly Action<string> _log;
    readonly object _lock = new();
    readonly Dictionary<(string key, Guid group), MuxSession> _groups = new();
    List<(string name, byte[] psk)> _keys = new();
    TcpListener? _listener;
    readonly CancellationTokenSource _cts = new();
    public readonly TrafficCounter Traffic = new();

    public BondServer(ServerConfig cfg, Action<string> log)
    {
        _cfg = cfg;
        _log = log;
        UpdateKeys();
    }

    public int Port => _cfg.Port;

    /// <summary>Apply added/removed keys without restarting. People whose key was removed are disconnected.</summary>
    public void UpdateKeys()
    {
        var keys = _cfg.Keys.Where(k => k.Key.Length > 0).Select(k => (k.Name, SecureLink.DeriveKey(k.Key))).ToList();
        List<MuxSession> drop;
        lock (_lock)
        {
            _keys = keys;
            var names = keys.Select(k => k.Name).ToHashSet();
            var gone = _groups.Where(g => !names.Contains(g.Key.key)).ToList();
            foreach (var g in gone) _groups.Remove(g.Key);
            drop = gone.Select(g => g.Value).ToList();
        }
        foreach (var s in drop) s.Close();
    }

    public void Start()
    {
        TcpListener l;
        try
        {
            l = new TcpListener(IPAddress.IPv6Any, _cfg.Port);
            l.Server.DualMode = true;
            l.Start(256);
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressFamilyNotSupported or SocketError.ProtocolNotSupported)
        {
            l = new TcpListener(IPAddress.Any, _cfg.Port); // no IPv6 on this machine
            l.Start(256);
        }
        _listener = l;
        _log($"Сервер слушает порт {_cfg.Port}, ключей: {_keys.Count}");
        _ = Task.Run(AcceptLoop);
        _ = Task.Run(SweepLoop);
    }

    public List<ServerClientInfo> Clients()
    {
        lock (_lock)
            return _groups.Where(g => g.Value.LinkCount > 0)
                .Select(g => new ServerClientInfo(g.Key.key, g.Value.LinkCount, g.Value.StreamCount,
                    g.Value.Links.Select(l => l.Name).ToArray()))
                .ToList();
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            Socket sock;
            try { sock = await _listener!.AcceptSocketAsync(_cts.Token); }
            catch { if (_cts.IsCancellationRequested) return; await Task.Delay(100); continue; }
            _ = Task.Run(() => HandleLink(sock));
        }
    }

    async Task SweepLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try { await Task.Delay(10_000, _cts.Token); } catch { return; }
            List<((string, Guid) id, MuxSession s)> all;
            lock (_lock) all = _groups.Select(g => (g.Key, g.Value)).ToList();
            foreach (var (id, s) in all)
            {
                s.Sweep();
                bool remove;
                lock (_lock) remove = s.NoLinksMs > 120_000 && _groups.Remove(id);
                if (remove)
                {
                    s.Close();
                    _log($"[{id.Item1}] сессия закрыта (нет каналов 2 мин)");
                }
            }
        }
    }

    async Task HandleLink(Socket sock)
    {
        var remoteEp = sock.RemoteEndPoint?.ToString() ?? "?";
        try
        {
            sock.NoDelay = true;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            cts.CancelAfter(10_000);
            List<(string name, byte[] psk)> keys;
            lock (_lock) keys = _keys;
            MuxSession? session = null;
            var (sl, _, keyIndex) = await SecureLink.ServerHandshakeAsync(sock, keys.Select(k => k.psk).ToList(), (ki, g) =>
            {
                lock (_lock)
                {
                    var id = (keys[ki].name, g);
                    if (_groups.TryGetValue(id, out session)) return true;
                    var s = new MuxSession(isServer: true);
                    s.OpenRequested += st => _ = Task.Run(() => OpenTarget(st));
                    _groups[id] = session = s;
                    return false;
                }
            }, cts.Token);
            var link = new MuxLink(sl, remoteEp, "", Traffic);
            await link.ReadConfirmAsync(cts.Token);
            session!.AddLink(link);
            var who = keys[keyIndex].name;
            _log($"[{who}] + канал {remoteEp} (всего {session.LinkCount})");
            await link.Completion;
            _log($"[{who}] − канал {remoteEp} ({link.CloseReason}), осталось {session.LinkCount}");
        }
        catch (Exception ex)
        {
            if (ex.Message == "wrong key") _log($"отклонено подключение {remoteEp}: неверный ключ");
            try { sock.Dispose(); } catch { }
        }
    }

    async Task OpenTarget(MuxStream st)
    {
        if (st.Host == null) { st.SendOpened(1); await st.DisposeAsync(); return; }
        Socket? s = null;
        byte status = 1;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            cts.CancelAfter(15_000);
            IPAddress[] ips;
            if (IPAddress.TryParse(st.Host, out var ip)) ips = new[] { ip };
            else
            {
                try { ips = await Dns.GetHostAddressesAsync(st.Host, cts.Token); }
                catch { status = 3; throw; }
            }
            ips = ips.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
            if (!_cfg.AllowPrivateTargets && ips.Any(IsPrivate)) { status = 2; throw new IOException("private"); }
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

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch { }
        List<MuxSession> all;
        lock (_lock) { all = _groups.Values.ToList(); _groups.Clear(); }
        foreach (var s in all) s.Close();
        _log("Сервер остановлен");
    }
}
