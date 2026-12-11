using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NetBond;

/// <summary>Settings of the "Home router" function (separate from the server: own file, own bot).</summary>
public sealed class RouterConfig
{
    public bool Enabled { get; set; }
    // Wi-Fi hotspot
    public bool Hotspot { get; set; } = true;
    public string Ssid { get; set; } = "NetBond";
    public string WifiPassword { get; set; } = "";
    // DNS
    public bool AdBlock { get; set; } = true;
    public DateTime PausedUntil { get; set; }
    /// <summary>Block the ad networks of adult/casino/game sites (the sites themselves keep working).</summary>
    public bool BlockAdNetworks { get; set; } = true;
    public bool Encrypted { get; set; } = true;
    public string Provider { get; set; } = "quad9";
    /// <summary>If no encrypted DNS answers: use ordinary DNS (the provider sees the sites) instead of no internet.</summary>
    public bool PlainFallback { get; set; }
    public List<string> BlackList { get; set; } = new();
    public List<string> WhiteList { get; set; } = new();
    public DateTime ListsUpdated { get; set; }
    // devices
    public List<NetDevice> Devices { get; set; } = new();
    public bool NotifyNewDevices { get; set; } = true;
    // wake-on-LAN
    public List<WakeTarget> Computers { get; set; } = new();
    // Telegram: one owner, guests with rights
    public string BotToken { get; set; } = "";
    public long OwnerChat { get; set; }
    public string OwnerName { get; set; } = "";
    public string PairCode { get; set; } = "";
    public List<RouterGuest> Guests { get; set; } = new();
    public List<RouterInvite> Invites { get; set; } = new();
    // web page
    public int WebPort { get; set; } = 7445;
    /// <summary>Set by the app ("update lists now" button); the router clears it and downloads the lists.</summary>
    public bool UpdateListsNow { get; set; }
    public string WebPasswordHash { get; set; } = "";

    static readonly JsonSerializerOptions J = new() { WriteIndented = true };
    public static RouterConfig Load(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<RouterConfig>(File.ReadAllText(path)) ?? new() : new();
    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, J));
        File.Move(tmp, path, true);
    }

    public static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var h = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(h);
    }

    public bool CheckPassword(string password)
    {
        var p = WebPasswordHash.Split(':');
        if (p.Length != 2) return false;
        var h = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(p[0]), 100_000, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(p[1]));
    }
}

public sealed class WakeTarget
{
    public string Name { get; set; } = "";
    public string Mac { get; set; } = "";
}

/// <summary>What a guest of the router bot may do.</summary>
[Flags]
public enum GuestRights
{
    None = 0, Stats = 1, Devices = 2, Pause = 4, Wifi = 8, Wake = 16, Lists = 32,
}

public sealed class RouterGuest
{
    public long Chat { get; set; }
    public string Name { get; set; } = "";
    public GuestRights Rights { get; set; }
}

public sealed class RouterInvite
{
    public string Code { get; set; } = "";
    public GuestRights Rights { get; set; }
    public DateTime ExpiresUtc { get; set; }
}

/// <summary>The Windows part: the laptop's own Wi-Fi hotspot.</summary>
public interface IHotspot
{
    /// <summary>Switches the hotspot on with this name and password; null = OK, otherwise what went wrong (Russian).</summary>
    Task<string?> StartAsync(string ssid, string password);
    Task StopAsync();
    bool IsOn { get; }
    /// <summary>Address of this computer in the hotspot network (e.g. 192.168.137.1), or null.</summary>
    string? Address { get; }
    /// <summary>Connected devices: MAC (12 hex digits) and name.</summary>
    List<(string mac, string name)> Clients();
}

/// <summary>The Windows part: which Wi-Fi network the laptop itself is connected to.</summary>
public interface IWifiClient
{
    string? Current();
    Task<List<(string ssid, int signal, bool secured)>> ScanAsync();
    /// <summary>null = connected, otherwise what went wrong.</summary>
    Task<string?> ConnectAsync(string ssid, string password);
}

public sealed class RouterStatus
{
    public DateTime Time { get; set; }
    public bool DnsOn { get; set; }
    public string? DnsError { get; set; }
    public bool HotspotOn { get; set; }
    public string? HotspotError { get; set; }
    public string? HotspotAddress { get; set; }
    public int Clients { get; set; }
    public long QueriesToday { get; set; }
    public long BlockedToday { get; set; }
    public string? DnsUpstream { get; set; }
    public string? BotName { get; set; }
    public bool BotPaired { get; set; }
    public string? WebUrl { get; set; }
    public int ListDomains { get; set; }
    public List<string> Log { get; set; } = new();
}

/// <summary>
/// The home router: DNS with ad blocking and encryption for every device, the laptop's Wi-Fi hotspot,
/// devices with pause and schedules, wake-on-LAN, its own Telegram bot and a settings web page.
/// Independent from the bonding server (both can run, or only one).
/// </summary>
public sealed partial class RouterHost : IDisposable
{
    readonly string _cfgPath, _dir;
    readonly string? _statusPath;
    RouterConfig _cfg;
    DateTime _cfgTime;
    readonly CancellationTokenSource _cts = new();
    readonly LinkedList<string> _log = new();
    readonly object _lock = new();
    public IHotspot? Hotspot;
    public IWifiClient? Wifi;
    /// <summary>Hotspot devices can't reach our DNS directly: make this computer use it so they go through it (Windows).</summary>
    public Action<bool>? UseOwnDns;
    public Action<string>? Echo;

    DnsServer? _dns;
    string? _dnsError, _hotspotError;
    readonly DohClient _doh = new();
    RouterLists _lists;
    readonly DomainSet _black = new(), _white = new();
    TelegramBot? _bot;
    CancellationTokenSource? _botCts;
    WebAdmin? _web;
    bool _ownDnsOn;

    // today's numbers
    DateTime _day = DateTime.Today;
    long _q, _b;
    readonly Dictionary<string, int> _topBlocked = new(), _topAllowed = new();
    readonly Dictionary<string, (long q, long b)> _perDevice = new();
    readonly LinkedList<(DateTime t, string domain, string dev)> _recent = new();
    readonly Dictionary<string, string> _ipToDevice = new();
    DateTime _devSaved;

    public RouterHost(string cfgPath, string? statusPath)
    {
        _cfgPath = cfgPath;
        _statusPath = statusPath;
        _dir = Path.GetDirectoryName(Path.GetFullPath(cfgPath))!;
        _cfg = RouterConfig.Load(cfgPath);
        if (_cfg.PairCode.Length == 0) _cfg.PairCode = RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString();
        if (_cfg.WifiPassword.Length < 8) _cfg.WifiPassword = NewWifiPassword();
        Save();
        _lists = new RouterLists(Path.Combine(_dir, "router-lists"), Log);
        LoadNotes();
    }

    public RouterConfig Config => _cfg;
    /// <summary>A line in the router's log (for the Windows parts).</summary>
    public void LogLine(string s) => Log(s);

    public static string NewWifiPassword()
    {
        const string abc = "abcdefghjkmnpqrstuvwxyz23456789";
        return string.Concat(Enumerable.Range(0, 10).Select(_ => abc[RandomNumberGenerator.GetInt32(abc.Length)]));
    }

    void Log(string s)
    {
        var line = $"{DateTime.Now:dd.MM HH:mm:ss} {s}";
        lock (_log) { _log.AddLast(line); while (_log.Count > 200) _log.RemoveFirst(); }
        Echo?.Invoke(line);
    }

    void Save()
    {
        lock (_lock)
        {
            _cfg.Save(_cfgPath);
            _cfgTime = File.GetLastWriteTimeUtc(_cfgPath);
        }
    }

    public void Start()
    {
        var ct = _cts.Token;
        RebuildLists();
        _doh.Provider = _cfg.Provider;
        _lists.LoadFromDisk();
        if (_lists.Block.Count == 0 || DateTime.Now - _cfg.ListsUpdated > TimeSpan.FromDays(8)) _ = Task.Run(UpdateLists);
        StartDns();
        _ = Task.Run(() => Loop(ct, 10_000, async () => { if (_dns == null) StartDns(); else _dns.BindNewAddresses(); await Task.CompletedTask; }));
        _ = Task.Run(() => Loop(ct, 60_000, WeeklyUpdate));
        _ = Task.Run(() => Loop(ct, 3000, WatchConfig));
        _ = Task.Run(() => Loop(ct, 3000, WriteStatus));
        _ = Task.Run(() => Loop(ct, 15_000, WatchClients));
        _ = Task.Run(() => Loop(ct, 60_000, ExpireNotes));
        if (_cfg.Hotspot)
            _ = Task.Run(async () =>
            {
                // restart the hotspot once: if sharing came up broken earlier (port 53 was taken), this heals it
                if (Hotspot is { IsOn: true }) { await Hotspot.StopAsync(); await Task.Delay(3000); }
                await StartHotspot();
            });
        RestartBot();
        try
        {
            _web = new WebAdmin(this, _cfg.WebPort, Path.Combine(_dir, "router-cert.pfx"), Log);
            _web.Start();
        }
        catch (Exception ex) { Log("Веб-страница не запустилась: " + ex.Message); _web = null; }
        Log("Роутер запущен");
    }

    static async Task Loop(CancellationToken ct, int ms, Func<Task> f)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await f(); } catch { }
            try { await Task.Delay(ms, ct); } catch { return; }
        }
    }

    // ------------------------------------------------------------------ DNS

    void StartDns()
    {
        try
        {
            var d = new DnsServer(53, Decide, Log) { Upstream = Upstream };
            d.Answered += Counted;
            d.Start();
            _dns = d;
            _dnsError = null;
            Log("DNS роутера работает: " + string.Join(", ", d.BoundTo));
        }
        catch (Exception ex)
        {
            var msg = "порт 53 занят: " + ex.Message;
            if (_dnsError != msg) Log("DNS роутера не запустился (" + msg + "), пробую снова каждые 10 секунд");
            _dnsError = msg;
        }
    }

    async Task<byte[]?> Upstream(byte[] q)
    {
        if (_cfg.Encrypted)
        {
            var r = await _doh.QueryAsync(q);
            if (r != null || !_cfg.PlainFallback) return r;
        }
        var p = await DnsServer.ForwardPlain(q, false);
        return p ?? await DnsServer.ForwardPlain(q, true);
    }

    public void RebuildLists()
    {
        _black.Replace(new HashSet<string>(_cfg.BlackList, StringComparer.OrdinalIgnoreCase));
        _white.Replace(new HashSet<string>(_cfg.WhiteList, StringComparer.OrdinalIgnoreCase));
        _dns?.ClearCache();
    }

    DnsVerdict Decide(IPAddress ip, string name)
    {
        var dev = DeviceFor(ip);
        var now = DateTime.Now;
        if (dev != null && dev.IsOff(now)) return DnsVerdict.Off;
        if (_white.Match(name)) return DnsVerdict.Allow;
        if (_black.Match(name)) return DnsVerdict.Site;
        if (dev is { Adult: true } && _lists.AdultSet.Match(name)) return DnsVerdict.Adult;
        if (!_cfg.AdBlock || _cfg.PausedUntil > now) return DnsVerdict.Allow;
        if (_cfg.BlockAdNetworks && _lists.Networks.Match(name)) return DnsVerdict.Ads;
        if (IsAdultSite(name)) return DnsVerdict.Allow; // the site itself (and its video servers) must work
        if (_lists.Block.Match(name) && (_cfg.BlockAdNetworks || !_lists.Networks.Match(name))) return DnsVerdict.Ads;
        return DnsVerdict.Allow;
    }

    /// <summary>"pornhub.com", "www.pornhub.com" and video servers like "ev.phncdn.com" — but not "ads.pornhub.com".</summary>
    bool IsAdultSite(string name)
    {
        name = name.TrimEnd('.').ToLowerInvariant();
        if (name.StartsWith("www.")) name = name[4..];
        if (_lists.AdultOk.Match(name) && (name.Contains("cdn") || name.Split('.').Length <= 2)) return true;
        var parent = name.IndexOf('.') is var i and > 0 ? name[(i + 1)..] : "";
        return parent.Contains("cdn") && _lists.AdultOk.Match(parent);
    }

    NetDevice? DeviceFor(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return null;
        var key = ip.ToString();
        string? id;
        lock (_lock) _ipToDevice.TryGetValue(key, out id);
        if (id == null)
        {
            var mac = Neighbors.Cached(ip);
            if (mac == null)
            {
                _ = Task.Run(async () => { if (await Neighbors.LookupAsync(ip) != null) lock (_lock) _ipToDevice.Remove(key); });
                id = "ip:" + key;
            }
            else id = mac;
            lock (_lock) _ipToDevice[key] = id;
        }
        return Touch(id, key, null);
    }

    /// <summary>Marks a device as seen (adds it the first time and tells the owner).</summary>
    NetDevice Touch(string id, string? ip, string? name)
    {
        NetDevice? d;
        bool isNew = false;
        var now = DateTime.Now;
        lock (_lock)
        {
            d = _cfg.Devices.FirstOrDefault(x => x.Id == id);
            if (d == null)
            {
                // the same device seen first by IP, now with its MAC: keep its settings
                if (ip != null && !id.StartsWith("ip:")) d = _cfg.Devices.FirstOrDefault(x => x.Id == "ip:" + ip);
                if (d != null) d.Id = id;
                else
                {
                    d = new NetDevice { Id = id, Ip = ip ?? "", FirstSeen = now, Name = name ?? "" };
                    _cfg.Devices.Add(d);
                    isNew = true;
                }
                _devSaved = DateTime.MinValue;
            }
            d.LastSeen = now;
            if (ip != null) d.Ip = ip;
            if (name is { Length: > 0 } && d.Name.Length == 0) d.Name = name;
            if (now - _devSaved > TimeSpan.FromMinutes(5))
            {
                _devSaved = now;
                if (_cfg.Devices.Count > 300) _cfg.Devices.RemoveAll(x => now - x.LastSeen > TimeSpan.FromDays(30) && !x.Adult && !x.Night);
                _ = Task.Run(() => { try { Save(); } catch { } });
            }
        }
        if (isNew)
        {
            var dev = d;
            _ = Task.Run(async () =>
            {
                if (dev.Name.Length == 0 && dev.Ip.Length > 0)
                    try
                    {
                        var e = await Dns.GetHostEntryAsync(dev.Ip).WaitAsync(TimeSpan.FromSeconds(4));
                        var n = e.HostName.Split('.')[0];
                        if (n.Length > 0 && !char.IsDigit(n[0])) dev.Name = n;
                    }
                    catch { }
                Log($"Новое устройство: {DevName(dev)} ({dev.Ip})");
                if (_cfg.NotifyNewDevices && !id.StartsWith("ip:127."))
                    await Notify($"📱 Новое устройство в сети: {DevName(dev)}\nАдрес: {dev.Ip}" + (IsMac(dev.Id) ? $"\nMAC: {Mac(dev.Id)}" : ""),
                        new() { new() { ("⚙️ Настроить", "dev:" + dev.Id), ("⏸ Отключить интернет", "dpx:" + dev.Id) } }, GuestRights.Devices);
            });
        }
        return d;
    }

    static bool IsMac(string id) => id.Length == 12 && id.All(Uri.IsHexDigit);
    static string Mac(string id) => IsMac(id) ? string.Join(":", Enumerable.Range(0, 6).Select(i => id.Substring(i * 2, 2))).ToUpperInvariant() : "";
    static string DevName(NetDevice d) => d.Name.Length > 0 ? d.Name : $"Устройство {d.Ip}";

    void Counted(IPAddress ip, string name, DnsVerdict v)
    {
        lock (_lock)
        {
            if (_day != DateTime.Today) { _day = DateTime.Today; _q = _b = 0; _topBlocked.Clear(); _topAllowed.Clear(); _perDevice.Clear(); }
            _q++;
            var dev = IPAddress.IsLoopback(ip) ? "этот компьютер" : _ipToDevice.GetValueOrDefault(ip.ToString()) ?? ip.ToString();
            var pd = _perDevice.GetValueOrDefault(dev);
            pd.q++;
            var dom = name.TrimEnd('.').ToLowerInvariant();
            // a paused device is not "ads": keep it out of the top lists
            var top = v == DnsVerdict.Allow ? _topAllowed : v == DnsVerdict.Off ? null : _topBlocked;
            if (top != null)
            {
                top[dom] = top.GetValueOrDefault(dom) + 1;
                if (top.Count > 20_000) top.Clear();
            }
            if (v != DnsVerdict.Allow)
            {
                _b++; pd.b++;
                if (v != DnsVerdict.Off)
                {
                    _recent.AddFirst((DateTime.Now, dom, dev));
                    while (_recent.Count > 200) _recent.RemoveLast();
                }
            }
            _perDevice[dev] = pd;
        }
    }

    async Task UpdateLists()
    {
        await _lists.UpdateAsync();
        _cfg.ListsUpdated = DateTime.Now;
        Save();
    }

    /// <summary>Lists are refreshed every Sunday at 04:00.</summary>
    async Task WeeklyUpdate()
    {
        var now = DateTime.Now;
        if (now.DayOfWeek == DayOfWeek.Sunday && now.Hour == 4 && now - _cfg.ListsUpdated > TimeSpan.FromHours(20)) await UpdateLists();
    }

    static DateTime NextUpdate()
    {
        var d = DateTime.Today.AddHours(4);
        while (d.DayOfWeek != DayOfWeek.Sunday || d <= DateTime.Now) d = d.AddDays(1);
        return d;
    }

    // ------------------------------------------------------------------ hotspot and devices

    async Task StartHotspot()
    {
        if (Hotspot == null) { _hotspotError = "раздача Wi-Fi есть только на Windows"; return; }
        _hotspotError = await Hotspot.StartAsync(_cfg.Ssid, _cfg.WifiPassword);
        if (_hotspotError != null) { Log("Раздача Wi-Fi: " + _hotspotError); return; }
        Log($"Раздача Wi-Fi включена: «{_cfg.Ssid}»");
        await Task.Delay(4000);
        _dns?.BindNewAddresses();
        CheckHotspotDns();
    }

    async Task StopHotspot()
    {
        if (Hotspot != null) await Hotspot.StopAsync();
        Log("Раздача Wi-Fi выключена");
        if (_ownDnsOn) { UseOwnDns?.Invoke(false); _ownDnsOn = false; }
    }

    /// <summary>
    /// Windows connection sharing answers DNS for hotspot devices itself (port 53 on its address). If we could not take
    /// that address, make this computer use our DNS: then sharing passes the questions on to us.
    /// </summary>
    void CheckHotspotDns()
    {
        var addr = Hotspot?.Address;
        if (addr == null || _dns == null) return;
        bool direct = _dns.ListensOn(addr);
        if (!direct && !_ownDnsOn && UseOwnDns != null)
        {
            UseOwnDns(true);
            _ownDnsOn = true;
            Log("DNS: раздача Windows спрашивает DNS ноутбука, а он переключён на роутер — блокировка работает и для раздачи");
        }
    }

    DateTime _hotspotRetry;

    async Task WatchClients()
    {
        // Windows switches the hotspot off by itself (no devices for a while, sleep, network change): put it back
        if (_cfg.Hotspot && Hotspot is { IsOn: false } && DateTime.Now > _hotspotRetry)
        {
            _hotspotRetry = DateTime.Now.AddMinutes(1);
            await StartHotspot();
        }
        if (Hotspot is not { IsOn: true }) return;
        foreach (var (mac, name) in Hotspot.Clients())
        {
            string? ip = null;
            lock (_lock) ip = _ipToDevice.FirstOrDefault(x => x.Value == mac).Key;
            Touch(mac, ip, name);
        }
        CheckHotspotDns();
        await Task.CompletedTask;
    }

    // ------------------------------------------------------------------ wake-on-LAN

    /// <summary>Sends the "magic packet" that switches a computer on (it must allow this in BIOS / network card settings).</summary>
    public static string? Wake(string mac)
    {
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12) return "MAC-адрес должен быть вида AA:BB:CC:DD:EE:FF";
        var m = Convert.FromHexString(hex);
        var packet = new byte[6 + 16 * 6];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;
        for (int i = 0; i < 16; i++) m.CopyTo(packet, 6 + i * 6);
        using var u = new UdpClient { EnableBroadcast = true };
        foreach (var port in new[] { 9, 7 })
        {
            u.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, port));
            // also the broadcast address of every local network
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a.Address)) continue;
                        var ab = a.Address.GetAddressBytes(); var mb = a.IPv4Mask.GetAddressBytes();
                        var bc = new byte[4];
                        for (int i = 0; i < 4; i++) bc[i] = (byte)(ab[i] | ~mb[i]);
                        u.Send(packet, packet.Length, new IPEndPoint(new IPAddress(bc), port));
                    }
                }
                catch { }
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ config file, status

    /// <summary>The app (or the web page) changed the settings file.</summary>
    async Task WatchConfig()
    {
        if (!File.Exists(_cfgPath)) return;
        var t = File.GetLastWriteTimeUtc(_cfgPath);
        if (t == _cfgTime) return;
        RouterConfig n;
        try { n = RouterConfig.Load(_cfgPath); } catch { return; }
        _cfgTime = t;
        await Apply(n);
    }

    /// <summary>Applies settings edited outside (the app, the web page).</summary>
    public async Task Apply(RouterConfig n)
    {
        bool token = n.BotToken != _cfg.BotToken;
        bool wifi = n.Hotspot != _cfg.Hotspot || n.Ssid != _cfg.Ssid || n.WifiPassword != _cfg.WifiPassword;
        bool web = n.WebPort != _cfg.WebPort;
        lock (_lock)
        {
            n.Devices = _cfg.Devices; // the device list lives here
            if (n.OwnerChat == 0 && _cfg.OwnerChat != 0 && n.PairCode == _cfg.PairCode) { n.OwnerChat = _cfg.OwnerChat; n.OwnerName = _cfg.OwnerName; }
            _cfg = n;
        }
        if (_cfg.UpdateListsNow) { _cfg.UpdateListsNow = false; _ = Task.Run(UpdateLists); }
        _doh.Provider = _cfg.Provider;
        RebuildLists();
        Save();
        Log("Настройки роутера обновлены");
        if (token) RestartBot();
        if (wifi)
        {
            if (_cfg.Hotspot) { await StopHotspot(); await StartHotspot(); }
            else await StopHotspot();
        }
        if (web) Log("Порт веб-страницы применится после перезапуска роутера");
    }

    string? LanIp()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect("1.1.1.1", 53);
            return ((IPEndPoint)s.LocalEndPoint!).Address.ToString();
        }
        catch { return null; }
    }

    Task WriteStatus()
    {
        if (_statusPath == null) return Task.CompletedTask;
        var st = new RouterStatus
        {
            Time = DateTime.UtcNow, DnsOn = _dns != null, DnsError = _dnsError,
            HotspotOn = Hotspot?.IsOn == true, HotspotError = _hotspotError, HotspotAddress = Hotspot?.Address,
            Clients = Hotspot?.IsOn == true ? Hotspot.Clients().Count : 0,
            QueriesToday = _q, BlockedToday = _b, DnsUpstream = UpstreamText(), BotName = _bot?.Username,
            BotPaired = _cfg.OwnerChat != 0, WebUrl = _web != null && LanIp() is { } ip ? $"https://{ip}:{_cfg.WebPort}" : null,
            ListDomains = _lists.Block.Count,
        };
        lock (_log) st.Log = _log.TakeLast(60).ToList();
        var tmp = _statusPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(st));
        File.Move(tmp, _statusPath, true);
        return Task.CompletedTask;
    }

    string UpstreamText()
    {
        if (!_cfg.Encrypted) return "обычный (не зашифрован)";
        if (_doh.Queries == 0 || _doh.LastUsed == null) return "зашифрован: " + DohClient.Find(_cfg.Provider).Name;
        if (DateTime.Now - _doh.LastOk < TimeSpan.FromMinutes(5)) return "зашифрован: " + _doh.LastUsed + (_doh.LastUsed != DohClient.Find(_cfg.Provider).Name ? " (выбранный не ответил — работает запасной)" : "");
        return "⚠ шифрованный DNS не отвечает" + (_doh.LastError != null ? $" ({_doh.LastError})" : "");
    }

    public void Dispose()
    {
        _cts.Cancel();
        _botCts?.Cancel();
        _dns?.Dispose();
        _web?.Dispose();
        if (_ownDnsOn) UseOwnDns?.Invoke(false);
        try { Hotspot?.StopAsync().Wait(5000); } catch { }
    }
}
