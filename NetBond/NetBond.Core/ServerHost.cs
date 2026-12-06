using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NetBond;

/// <summary>What the Windows app shows about the autonomous server (written by the server every few seconds).</summary>
public sealed class ServerStatus
{
    public DateTime Time { get; set; }
    public DateTime Started { get; set; }
    public int Port { get; set; }
    public string? PublicIp { get; set; }
    public bool GreyIp { get; set; }
    public string? UpnpResult { get; set; }
    public double Mbps { get; set; }
    public List<ServerClientInfo> Clients { get; set; } = new();
    public string? Platform { get; set; }
    public bool TelegramOn { get; set; }
    public List<string> Log { get; set; } = new();
    /// <summary>Home network: DNS ad blocker running, address to type into the router, VPN state.</summary>
    public bool DnsOn { get; set; }
    public string? LanIp { get; set; }
    public string? Vpn { get; set; }
    public bool InternetDown { get; set; }
}

/// <summary>
/// A complete always-on server: the bonding server plus everything that lets it run unattended —
/// reloads keys when the config file changes, keeps the router port forwarded, watches the public IP,
/// and a Telegram bot to manage it from anywhere.
/// </summary>
public sealed partial class ServerHost : IDisposable
{
    readonly string _cfgPath;
    readonly string? _statusPath;
    ServerConfig _cfg;
    readonly BondServer _server;
    readonly CancellationTokenSource _cts = new();
    readonly LinkedList<string> _log = new();
    DateTime _cfgTime;
    TelegramBot? _bot;
    CancellationTokenSource? _botCts;
    string? _publicIp, _upnp;
    bool _grey;
    readonly DateTime _started = DateTime.Now;
    long _lastBytes, _lastT = Environment.TickCount64;
    double _mbps;
    readonly Dictionary<long, int> _pairTries = new();
    CloudServer? _cloud;

    /// <summary>Extra line for /status (battery etc.).</summary>
    public Func<string?>? PlatformStatus;
    /// <summary>Restart the computer (/reboot).</summary>
    public Action? Reboot;
    /// <summary>Switch the server off for good (until it is switched on again in the app).</summary>
    public Action? TurnOff;
    /// <summary>Also print the log somewhere (console).</summary>
    public Action<string>? Echo;

    public ServerHost(string cfgPath, string? statusPath)
    {
        _cfgPath = cfgPath;
        _statusPath = statusPath;
        _cfg = ServerConfig.Load(cfgPath);
        if (_cfg.Keys.Count == 0) _cfg.AddKey("me");
        if (string.IsNullOrEmpty(_cfg.PairCode)) _cfg.PairCode = RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString();
        // older configs: owners were a plain list of chats
        foreach (var chat in _cfg.TelegramOwners)
            if (!_cfg.BotUsers.Any(u => u.Chat == chat)) _cfg.BotUsers.Add(NewUser(chat, "владелец", true));
        _cfg.TelegramOwners.Clear();
        SaveConfig();
        _server = new BondServer(_cfg, Log);
    }

    public ServerConfig Config => _cfg;

    void Log(string s)
    {
        var line = $"{DateTime.Now:dd.MM HH:mm:ss} {s}";
        lock (_log)
        {
            _log.AddLast(line);
            while (_log.Count > 200) _log.RemoveFirst();
        }
        Echo?.Invoke(line);
    }

    void SaveConfig()
    {
        // the DNS part saves the device list from other threads
        lock (_netLock)
        {
            _cfg.Save(_cfgPath);
            _cfgTime = File.GetLastWriteTimeUtc(_cfgPath);
        }
    }

    string CloudRoot => _cfg.CloudDir.Length > 0 ? _cfg.CloudDir
        : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_cfgPath))!, "cloud");

    public void Start()
    {
        _server.Start();
        if (_cfg.Cloud)
        {
            try
            {
                Directory.CreateDirectory(CloudRoot);
                _cloud = new CloudServer(_cfg.CloudPortOrDefault,
                    Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_cfgPath))!, "cloud-cert.pfx"), DavAuth, Log);
                _cloud.Start();
            }
            catch (Exception ex) { Log("Облако не запустилось: " + ex.Message); _cloud = null; }
        }
        var ct = _cts.Token;
        _ = Task.Run(() => Loop(ct, 3000, WatchConfig));
        _ = Task.Run(() => Loop(ct, 3000, WriteStatus));
        _ = Task.Run(() => Loop(ct, 5 * 60_000, WatchIp));
        _ = Task.Run(() => Loop(ct, 20 * 60_000, RefreshUpnp));
        StartNetServices(ct);
        RestartBot();
    }

    async Task Loop(CancellationToken ct, int ms, Func<Task> f)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await f(); } catch (Exception ex) { Log("Ошибка: " + ex.Message); }
            try { await Task.Delay(ms, ct); } catch { return; }
        }
    }

    /// <summary>The Windows app (or a person) edited the config file: apply keys and bot token.</summary>
    Task WatchConfig()
    {
        if (!File.Exists(_cfgPath)) return Task.CompletedTask;
        var t = File.GetLastWriteTimeUtc(_cfgPath);
        if (t == _cfgTime) return Task.CompletedTask;
        ServerConfig n;
        try { n = ServerConfig.Load(_cfgPath); } catch { return Task.CompletedTask; } // half-written, next time
        _cfgTime = t;
        bool tokenChanged = n.TelegramToken != _cfg.TelegramToken;
        bool upnpOn = n.Upnp && !_cfg.Upnp;
        _cfg.Keys = n.Keys;
        _cfg.TelegramToken = n.TelegramToken;
        if (n.BotUsers.Count > 0 || n.TelegramOwners.Count == 0) _cfg.BotUsers = n.BotUsers;
        _cfg.Invites = n.Invites;
        if (n.CloudDir != _cfg.CloudDir) { _cfg.CloudDir = n.CloudDir; Log("Папка облака: " + CloudRoot); }
        _cfg.Upnp = n.Upnp;
        _cfg.AllowPrivateTargets = n.AllowPrivateTargets;
        if (!string.IsNullOrEmpty(n.PairCode) && n.PairCode != _cfg.PairCode) { _cfg.PairCode = n.PairCode; _pairTries.Clear(); }
        _server.UpdateKeys();
        Log("Настройки обновлены");
        if (tokenChanged) RestartBot();
        if (upnpOn) _ = RefreshUpnp();
        return Task.CompletedTask;
    }

    async Task WatchIp()
    {
        var ip = await PortTools.GetPublicIpAsync();
        if (ip == null) return;
        if (_publicIp != null && ip != _publicIp)
        {
            Log($"Внешний IP изменился: {_publicIp} → {ip}");
            await NotifyOwners($"⚠️ Адрес сервера изменился: {ip}:{_cfg.Port}\nДрузьям нужно указать новый адрес.");
        }
        _publicIp = ip;
    }

    async Task RefreshUpnp()
    {
        if (!_cfg.Upnp) return;
        var r = await PortTools.ForwardPortAsync(_cfg.Port);
        if (r.Ok && _cfg.Cloud) await PortTools.ForwardPortAsync(_cfg.CloudPortOrDefault, "NetBond cloud");
        if (r.Ok && Vpn != null && _cfg.Vpn.ServerPublic.Length > 0) await PortTools.ForwardPortAsync(_cfg.Vpn.Port, "NetBond VPN", "UDP");
        _grey = r.RouterExternalIp != null && PortTools.IsGrey(r.RouterExternalIp);
        var msg = r.Message + (_grey ? $" ⚠ У провайдера «серый» IP ({r.RouterExternalIp}) — попросите «белый»." : "");
        if (msg != _upnp) Log(msg);
        _upnp = msg;
    }

    Task WriteStatus()
    {
        long now = Environment.TickCount64, bytes = _server.Traffic.Rx + _server.Traffic.Tx;
        _mbps = (bytes - _lastBytes) * 8 / 1e6 / Math.Max(0.001, (now - _lastT) / 1000.0);
        _lastBytes = bytes; _lastT = now;
        if (_statusPath == null) return Task.CompletedTask;
        var st = new ServerStatus
        {
            Time = DateTime.UtcNow, Started = _started, Port = _cfg.Port, PublicIp = _publicIp, GreyIp = _grey,
            UpnpResult = _upnp, Mbps = _mbps, Clients = _server.Clients(), Platform = PlatformStatus?.Invoke(),
            TelegramOn = _bot != null,
            DnsOn = _dns != null, LanIp = LanIp(), InternetDown = _downSince != null,
            Vpn = Vpn == null ? null : Vpn.Problem ?? $"работает, устройств: {_cfg.Vpn.Peers.Count}",
        };
        lock (_log) st.Log = _log.TakeLast(60).ToList();
        var tmp = _statusPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(st));
        File.Move(tmp, _statusPath, true);
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _cts.Cancel();
        StopNetServices();
        _cloud?.Dispose();
        _server.Dispose();
    }
}
