using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace NetBond;

/// <summary>The part of the VPN that depends on the operating system (WireGuard for Windows).</summary>
public interface IVpnBackend
{
    /// <summary>null = VPN works; otherwise why not (shown in the bot).</summary>
    string? Problem { get; }
    (string priv, string pub) NewKeys();
    /// <summary>Apply the peer list to the running tunnel and save it for the next start.</summary>
    void Apply(VpnConfig cfg);
    /// <summary>DNS server address for VPN devices.</summary>
    string DnsAddress(VpnConfig cfg);
}

// Home network services: DNS ad blocker, parental control, VPN, watching the home internet.
public sealed partial class ServerHost
{
    public IVpnBackend? Vpn;
    /// <summary>True while the home router (its own module) runs on this computer: it owns port 53 and the ad blocking then.</summary>
    public Func<bool>? DnsOwnedElsewhere;
    bool _dnsYielded;

    DnsServer? _dns;
    Blocklists? _lists;
    readonly DomainSet _blockSites = new(), _allowSites = new();
    readonly object _netLock = new();
    // today's numbers
    DateTime _statDay = DateTime.Today;
    long _qToday, _blockedToday;
    readonly Dictionary<string, int> _topBlocked = new();
    readonly Dictionary<string, (long q, long b)> _perDevice = new();
    readonly LinkedList<(DateTime t, string domain, string dev, DnsVerdict v)> _recentBlocked = new();
    List<string> _recentList = new(); // what "what is blocked" showed (buttons refer to it by number)
    readonly Dictionary<string, string> _ipToDevice = new(); // ip -> device id
    DateTime _devicesSaved;

    // home internet
    sealed class NetHistory
    {
        public List<Outage> Outages { get; set; } = new();
        public List<Speed> Speeds { get; set; } = new();
    }
    sealed record Outage(DateTime From, DateTime To);
    sealed record Speed(DateTime Time, double Mbps);
    NetHistory _hist = new();
    DateTime? _downSince;
    DateTime _upSince = DateTime.Now;
    int _fails;
    bool _speedRunning;

    string NetHistoryPath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_cfgPath))!, "internet.json");

    void StartNetServices(CancellationToken ct)
    {
        RebuildSiteLists();
        if (_cfg.Dns)
        {
            _lists = new Blocklists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_cfgPath))!, "blocklists"), Log);
            _lists.LoadFromDisk();
            _ = Task.Run(() => Loop(ct, 6 * 3600_000, () => _lists.RefreshAsync()));
            SyncDns(true);
            _ = Task.Run(() => Loop(ct, 10_000, () => { SyncDns(false); return Task.CompletedTask; }));
        }
        try { if (File.Exists(NetHistoryPath)) _hist = JsonSerializer.Deserialize<NetHistory>(File.ReadAllText(NetHistoryPath)) ?? new(); } catch { }
        _ = Task.Run(() => Loop(ct, 20_000, WatchInternet));
        _ = Task.Run(() => Loop(ct, 15 * 60_000, async () =>
        {
            var last = _hist.Speeds.LastOrDefault();
            if (_cfg.Monitor && _cfg.SpeedChecks && _downSince == null && (last == null || DateTime.Now - last.Time > TimeSpan.FromHours(3)))
                await SpeedCheck(null);
        }));
        if (Vpn != null) Log(Vpn.Problem == null ? $"VPN работает (порт {_cfg.Vpn.Port} UDP, устройств: {_cfg.Vpn.Peers.Count})" : "VPN: " + Vpn.Problem);
    }

    void StopNetServices() => _dns?.Dispose();

    /// <summary>Runs the server's DNS unless the router module has it; hands it over / takes it back as the router starts and stops.</summary>
    void SyncDns(bool first)
    {
        bool router = DnsOwnedElsewhere?.Invoke() == true;
        if (router)
        {
            if (!_dnsYielded) Log("Блокировка рекламы и устройства — теперь в модуле «Роутер» (у него свой бот)");
            _dnsYielded = true;
            _dns?.Dispose();
            _dns = null;
            return;
        }
        if (_dns != null) return;
        try
        {
            var d = new DnsServer(53, Decide, Log);
            d.Answered += Counted;
            d.Start();
            _dns = d;
            Log("Блокировщик рекламы (DNS) работает: " + string.Join(", ", d.BoundTo));
        }
        catch (Exception ex) { if (first || _dnsYielded) Log("Блокировщик рекламы не запустился: " + ex.Message); }
        _dnsYielded = false;
    }

    void RebuildSiteLists()
    {
        _blockSites.Replace(new HashSet<string>(_cfg.BlockSites, StringComparer.OrdinalIgnoreCase));
        _allowSites.Replace(new HashSet<string>(_cfg.AllowSites, StringComparer.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ DNS decisions

    DnsVerdict Decide(IPAddress ip, string name)
    {
        var dev = DeviceFor(ip);
        var now = DateTime.Now;
        if (dev != null && dev.IsOff(now)) return DnsVerdict.Off;
        if (_allowSites.Match(name)) return DnsVerdict.Allow;
        if (_blockSites.Match(name)) return DnsVerdict.Site;
        var lists = _lists;
        if (lists == null) return DnsVerdict.Allow;
        if (dev is { Adult: true } && lists.Adult.Match(name)) return DnsVerdict.Adult;
        if (_cfg.AdBlock && _cfg.AdBlockPausedUntil < now && lists.Ads.Match(name) && !lists.AdsAllow.Match(name)) return DnsVerdict.Ads;
        return DnsVerdict.Allow;
    }

    /// <summary>The device this IP belongs to (by MAC address), added to the list the first time it is seen.</summary>
    NetDevice? DeviceFor(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return null;
        var key = ip.ToString();
        string? id;
        lock (_netLock) _ipToDevice.TryGetValue(key, out id);
        if (id == null)
        {
            var peer = _cfg.Vpn.Peers.FirstOrDefault(p => p.Ip == key);
            if (peer != null) id = "vpn:" + peer.Ip;
            else
            {
                var mac = Neighbors.Cached(ip);
                if (mac == null)
                {
                    // not in the table yet: look it up in the background, this query goes without rules
                    _ = Task.Run(async () => { if (await Neighbors.LookupAsync(ip) != null) lock (_netLock) _ipToDevice.Remove(key); });
                    id = IsLocal(ip) ? null : "ip:" + key;
                    if (id == null) return null;
                }
                else id = mac;
            }
            lock (_netLock) _ipToDevice[key] = id;
        }
        lock (_netLock)
        {
            var d = _cfg.Devices.FirstOrDefault(x => x.Id == id);
            var now = DateTime.Now;
            if (d == null)
            {
                d = new NetDevice { Id = id, Ip = key, FirstSeen = now, LastSeen = now, Name = _cfg.Vpn.Peers.FirstOrDefault(p => "vpn:" + p.Ip == id) is { } vp ? "VPN: " + vp.Name : "" };
                _cfg.Devices.Add(d);
                if (d.Name.Length == 0) _ = Task.Run(() => GuessName(d));
                _devicesSaved = DateTime.MinValue;
            }
            d.LastSeen = now;
            if (d.Ip != key) { d.Ip = key; }
            if (now - _devicesSaved > TimeSpan.FromMinutes(5))
            {
                _devicesSaved = now;
                if (_cfg.Devices.Count > 300) _cfg.Devices.RemoveAll(x => now - x.LastSeen > TimeSpan.FromDays(30) && !x.Adult && !x.Night);
                _ = Task.Run(() => { try { lock (_netLock) SaveConfig(); } catch { } });
            }
            return d;
        }
    }

    static bool IsLocal(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
    }

    /// <summary>Name the router gave the device (e.g. "Galaxy-S21"), if it knows one.</summary>
    async Task GuessName(NetDevice d)
    {
        try
        {
            var e = await Dns.GetHostEntryAsync(d.Ip).WaitAsync(TimeSpan.FromSeconds(5));
            var n = e.HostName.Split('.')[0];
            if (n.Length > 0 && n != d.Ip && !char.IsDigit(n[0])) lock (_netLock) if (d.Name.Length == 0) d.Name = n;
        }
        catch { }
    }

    static string DevName(NetDevice d) => d.Name.Length > 0 ? d.Name : $"Устройство {d.Ip}";

    void Counted(IPAddress ip, string name, DnsVerdict v)
    {
        lock (_netLock)
        {
            if (_statDay != DateTime.Today) { _statDay = DateTime.Today; _qToday = _blockedToday = 0; _topBlocked.Clear(); _perDevice.Clear(); }
            _qToday++;
            string dev = _ipToDevice.GetValueOrDefault(ip.ToString()) ?? ip.ToString();
            var pd = _perDevice.GetValueOrDefault(dev);
            pd.q++;
            if (v != DnsVerdict.Allow)
            {
                _blockedToday++;
                pd.b++;
                if (v != DnsVerdict.Off)
                {
                    var dom = name.TrimEnd('.').ToLowerInvariant();
                    _topBlocked[dom] = _topBlocked.GetValueOrDefault(dom) + 1;
                    if (_topBlocked.Count > 5000) _topBlocked.Clear();
                    _recentBlocked.AddFirst((DateTime.Now, dom, dev, v));
                    while (_recentBlocked.Count > 200) _recentBlocked.RemoveLast();
                }
            }
            _perDevice[dev] = pd;
        }
    }

    /// <summary>LAN address of this computer: what to type as DNS in the router.</summary>
    static string LanIp()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect("1.1.1.1", 53);
            return ((IPEndPoint)s.LocalEndPoint!).Address.ToString();
        }
        catch { return "IP-этого-компьютера"; }
    }

    // ------------------------------------------------------------------ home internet

    async Task WatchInternet()
    {
        if (!_cfg.Monitor) return;
        bool up = false;
        foreach (var ip in new[] { "1.1.1.1", "8.8.8.8", "77.88.8.8" })
        {
            try
            {
                using var c = new TcpClient();
                using var to = new CancellationTokenSource(3000);
                await c.ConnectAsync(IPAddress.Parse(ip), 443, to.Token);
                up = true;
                break;
            }
            catch { }
        }
        if (!up)
        {
            if (++_fails == 3 && _downSince == null) { _downSince = DateTime.Now.AddSeconds(-40); Log("Домашний интернет пропал"); }
            return;
        }
        _fails = 0;
        if (_downSince is { } from)
        {
            _downSince = null;
            _upSince = DateTime.Now;
            var o = new Outage(from, DateTime.Now);
            _hist.Outages.Add(o);
            if (_hist.Outages.Count > 100) _hist.Outages.RemoveAt(0);
            SaveHistory();
            Log($"Домашний интернет вернулся (не было {Dur(o.To - o.From)})");
            await NotifyOwners($"📶 Домашний интернет пропадал: {o.From:HH:mm}–{o.To:HH:mm} ({Dur(o.To - o.From)}). Сейчас снова работает.");
        }
    }

    void SaveHistory()
    {
        try { File.WriteAllText(NetHistoryPath, JsonSerializer.Serialize(_hist)); } catch { }
    }

    static string Dur(TimeSpan t) =>
        t.TotalMinutes < 1 ? $"{Math.Max(1, (int)t.TotalSeconds)} с" :
        t.TotalHours < 1 ? $"{(int)t.TotalMinutes} мин" :
        t.TotalDays < 1 ? $"{(int)t.TotalHours} ч {t.Minutes} мин" : $"{(int)t.TotalDays} д {t.Hours} ч";

    double? UsualSpeed()
    {
        var last = _hist.Speeds.TakeLast(10).Select(s => s.Mbps).OrderBy(x => x).ToList();
        return last.Count < 3 ? null : last[last.Count / 2];
    }

    /// <summary>Downloads from Cloudflare for ~10 s in 4 streams. chat != null: someone asked, answer them.</summary>
    async Task<double?> SpeedCheck(long? chat)
    {
        if (_speedRunning) return null;
        _speedRunning = true;
        try
        {
            var usual = UsualSpeed();
            long total = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var stopAt = TimeSpan.FromSeconds(10);
            var tasks = Enumerable.Range(0, 4).Select(async i =>
            {
                var buf = new byte[64 * 1024];
                try
                {
                    while (sw.Elapsed < stopAt)
                    {
                        using var resp = await http.GetAsync($"https://speed.cloudflare.com/__down?bytes=25000000&r={i}{Random.Shared.Next()}", HttpCompletionOption.ResponseHeadersRead);
                        using var s = await resp.Content.ReadAsStreamAsync();
                        int n;
                        while (sw.Elapsed < stopAt && (n = await s.ReadAsync(buf)) > 0) Interlocked.Add(ref total, n);
                    }
                }
                catch { }
            }).ToArray();
            await Task.WhenAll(tasks);
            double secs = Math.Max(0.5, sw.Elapsed.TotalSeconds);
            double mbps = Interlocked.Read(ref total) * 8 / secs / 1e6;
            if (mbps < 0.05) return null;
            _hist.Speeds.Add(new Speed(DateTime.Now, Math.Round(mbps, 1)));
            if (_hist.Speeds.Count > 200) _hist.Speeds.RemoveAt(0);
            SaveHistory();
            Log($"Скорость домашнего интернета: {mbps:F1} Мбит/с");
            if (chat == null && usual is double u && mbps < u * 0.4)
                await NotifyOwners($"🐢 Домашний интернет медленный: {mbps:F1} Мбит/с (обычно около {u:F0}).");
            return mbps;
        }
        finally { _speedRunning = false; }
    }

    // ------------------------------------------------------------------ bot screens

    const string BBlock = "🛡 Блокировка рекламы", BDevices = "👨‍👩‍👧 Устройства и дети", BVpn = "🔐 VPN", BNet = "📶 Интернет дома";

    BotReply BlockScreen()
    {
        var sb = new StringBuilder();
        var now = DateTime.Now;
        if (_dnsYielded)
            return "🛡 Блокировкой рекламы и устройствами сейчас управляет модуль «Роутер» на этом компьютере — у него свой бот (смотрите вкладку «Роутер» в программе).";
        if (_dns == null)
        {
            sb.AppendLine("🛡 Блокировщик рекламы сейчас не работает" + (_cfg.Dns ? " — порт 53 занят другой программой (журнал покажет подробнее)." : "."));
            return sb.ToString();
        }
        sb.AppendLine(!_cfg.AdBlock ? "🛡 Блокировка рекламы: выключена"
            : _cfg.AdBlockPausedUntil > now ? $"🛡 Блокировка рекламы: на паузе до {_cfg.AdBlockPausedUntil:HH:mm}"
            : "🛡 Блокировка рекламы: включена ✅");
        long q, b;
        List<KeyValuePair<string, int>> top;
        lock (_netLock) { q = _qToday; b = _blockedToday; top = _topBlocked.OrderByDescending(x => x.Value).Take(5).ToList(); }
        sb.AppendLine($"Сегодня запросов: {q:N0}, заблокировано: {b:N0}" + (q > 0 ? $" ({b * 100 / q}%)" : ""));
        if (top.Count > 0) sb.AppendLine("Чаще всего: " + string.Join(", ", top.Select(t => $"{t.Key} ({t.Value})")));
        if (_lists != null) sb.AppendLine($"В списке: {_lists.Ads.Count:N0} рекламных адресов");
        if (_cfg.BlockSites.Count + _cfg.AllowSites.Count > 0) sb.AppendLine($"Ваши правила: запрещено {_cfg.BlockSites.Count}, разрешено {_cfg.AllowSites.Count}");
        if (q < 50) sb.AppendLine($"\n⚠️ Домашние устройства ещё не ходят через сервер. Нажмите «Как включить дома».");
        var rows = new List<List<(string, string)>>();
        if (!_cfg.AdBlock || _cfg.AdBlockPausedUntil > now) rows.Add(new() { ("▶ Включить", "ab:on") });
        else rows.Add(new() { ("⏸ 10 минут", "ab:p10"), ("⏸ 1 час", "ab:p60"), ("⏹ Выключить", "ab:off") });
        rows.Add(new() { ("🕵 Что блокируется сейчас", "ab:recent") });
        rows.Add(new() { ("⛔ Запретить сайт", "ab:block"), ("✅ Разрешить сайт", "ab:allow") });
        if (_cfg.BlockSites.Count + _cfg.AllowSites.Count > 0) rows.Add(new() { ("📋 Мои правила", "ab:rules") });
        rows.Add(new() { ("❓ Как включить дома", "ab:howto") });
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    string HowToRouter() =>
        $"Как включить блокировку для всех устройств дома (один раз, 5 минут):\n\n" +
        $"1) Откройте настройки роутера: в браузере 192.168.0.1 или 192.168.1.1 (логин и пароль — на наклейке снизу роутера).\n" +
        $"2) Найдите «DHCP» → «Резервирование адресов» и закрепите за этим компьютером адрес {LanIp()} (чтобы он не менялся).\n" +
        $"3) Там же в DHCP, в поле «DNS-сервер» (первичный) впишите: {LanIp()}\n" +
        $"   Вторичный DNS оставьте пустым — иначе реклама будет проскакивать.\n" +
        $"4) Сохраните. Телефоны подхватят после переподключения к Wi-Fi.\n\n" +
        $"Если роутер не даёт сменить DNS — впишите {LanIp()} как DNS в настройках Wi-Fi на каждом устройстве.\n" +
        $"⚠️ Если этот компьютер выключить, дома перестанут открываться сайты, пока его не включат (или пока не вернёте DNS в роутере).";

    BotReply Rules()
    {
        var rows = new List<List<(string, string)>>();
        foreach (var s in _cfg.BlockSites.Take(20)) rows.Add(new() { ("🗑 ⛔ " + s, "rmb:" + Cut(s)) });
        foreach (var s in _cfg.AllowSites.Take(20)) rows.Add(new() { ("🗑 ✅ " + s, "rma:" + Cut(s)) });
        return new BotReply { Text = "Ваши правила (⛔ запрещено, ✅ разрешено). Нажмите, чтобы удалить:", Inline = rows };
    }

    static string Cut(string s) => s.Length > 58 ? s[..58] : s;

    BotReply Recent()
    {
        List<(DateTime t, string domain, string dev, DnsVerdict v)> list;
        lock (_netLock) list = _recentBlocked.ToList();
        var uniq = list.GroupBy(x => x.domain).Select(g => g.First()).Take(12).ToList();
        if (uniq.Count == 0) return "Пока ничего не заблокировано.";
        _recentList = uniq.Select(u => u.domain).ToList();
        var sb = new StringBuilder("Последнее заблокированное. Если сломался нужный сайт — нажмите «✅», чтобы разрешить:\n");
        var rows = new List<List<(string, string)>>();
        for (int i = 0; i < uniq.Count; i++)
        {
            var (t, domain, dev, v) = uniq[i];
            var devName = _cfg.Devices.FirstOrDefault(d => d.Id == dev) is { } d ? DevName(d) : dev;
            string why = v switch { DnsVerdict.Adult => "18+", DnsVerdict.Site => "ваш запрет", _ => "реклама" };
            sb.AppendLine($"{i + 1}. {domain} — {why}, {devName}, {t:HH:mm}");
            rows.Add(new() { ($"✅ {i + 1}. {Cut(domain)}", $"alw#{i}") });
        }
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    BotReply DevicesScreen()
    {
        if (_dnsYielded) return "👨‍👩‍👧 Устройствами и детским режимом сейчас управляет модуль «Роутер» — в его боте.";
        List<NetDevice> list;
        lock (_netLock) list = _cfg.Devices.Where(d => DateTime.Now - d.LastSeen < TimeSpan.FromDays(7) || d.Adult || d.Night || d.OffUntil > DateTime.Now)
            .OrderByDescending(d => d.LastSeen).Take(25).ToList();
        if (list.Count == 0)
            return "Устройств пока не видно. Они появятся здесь, когда в роутере будет указан DNS этого сервера (🛡 Блокировка рекламы → «Как включить дома»).";
        var rows = list.Select(d => new List<(string, string)> { (DevLine(d), "dev:" + d.Id) }).ToList();
        return new BotReply
        {
            Text = "Устройства дома. Нажмите, чтобы настроить: 🔞 блок 18+, 🌙 ночью без интернета, ⛔ выключить интернет.\n🟢 — в сети последние 10 минут.",
            Inline = rows,
        };
    }

    string DevLine(NetDevice d)
    {
        var now = DateTime.Now;
        var marks = (d.OffUntil > now ? "⛔" : "") + (d.Adult ? "🔞" : "") + (d.Night ? "🌙" : "");
        return $"{(now - d.LastSeen < TimeSpan.FromMinutes(10) ? "🟢" : "⚪")} {DevName(d)} {marks}".Trim();
    }

    BotReply DeviceScreen(NetDevice d)
    {
        var now = DateTime.Now;
        var sb = new StringBuilder($"{DevName(d)}\n");
        sb.AppendLine(d.Id.StartsWith("vpn:") ? "Через VPN" : $"Адрес: {d.Ip}" + (System.Text.RegularExpressions.Regex.IsMatch(d.Id, "^[0-9a-f]{12}$") ? $" · MAC {string.Join(":", Enumerable.Range(0, 6).Select(i => d.Id.Substring(i * 2, 2)))}" : ""));
        sb.AppendLine(now - d.LastSeen < TimeSpan.FromMinutes(10) ? "🟢 В сети" : $"Был в сети: {d.LastSeen:dd.MM HH:mm}");
        (long q, long b) st;
        lock (_netLock) st = _perDevice.GetValueOrDefault(d.Id);
        if (st.q > 0) sb.AppendLine($"Сегодня запросов: {st.q:N0}, заблокировано: {st.b:N0}");
        sb.AppendLine();
        sb.AppendLine(d.OffUntil > now ? (d.OffUntil == DateTime.MaxValue ? "⛔ Интернет выключен" : $"⛔ Интернет выключен до {d.OffUntil:dd.MM HH:mm}") : "Интернет: есть");
        sb.AppendLine(d.Adult ? "🔞 Сайты 18+: заблокированы" : "🔞 Сайты 18+: не блокируются");
        sb.AppendLine(d.Night ? $"🌙 Ночью без интернета: {d.NightFrom:00}:00–{d.NightTo:00}:00" : "🌙 Ночной режим: выключен");
        sb.AppendLine("\nℹ️ Работает через DNS: если сменить DNS на самом устройстве, ограничения можно обойти.");
        var id = d.Id;
        var rows = new List<List<(string, string)>>();
        if (d.OffUntil > now) rows.Add(new() { ("▶ Включить интернет", "don:" + id) });
        else rows.Add(new() { ("⛔ На 1 час", "doff1:" + id), ("⛔ До утра", "doffm:" + id), ("⛔ Совсем", "doffx:" + id) });
        rows.Add(new() { (d.Adult ? "🔞 Разрешить 18+" : "🔞 Блокировать 18+", "dad:" + id) });
        rows.Add(new() { ("🌙 Ночной режим…", "dnt:" + id) });
        rows.Add(new() { ("✏️ Переименовать", "dren:" + id), ("🗑 Забыть", "ddel:" + id) });
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    BotReply NightMenu(NetDevice d) => new()
    {
        Text = $"Когда {DevName(d)} остаётся без интернета?",
        Inline = new()
        {
            new() { ("21:00–07:00", $"dns:21:7:{d.Id}"), ("22:00–07:00", $"dns:22:7:{d.Id}") },
            new() { ("23:00–07:00", $"dns:23:7:{d.Id}"), ("00:00–08:00", $"dns:0:8:{d.Id}") },
            new() { ("Выключить ночной режим", $"dns:off:0:{d.Id}") },
        },
    };

    BotReply NetScreen()
    {
        var sb = new StringBuilder();
        if (!_cfg.Monitor) sb.AppendLine("📶 Наблюдение за интернетом выключено");
        else if (_downSince != null) sb.AppendLine($"📶 Домашний интернет: НЕ работает с {_downSince:HH:mm}");
        else sb.AppendLine($"📶 Домашний интернет: работает ✅ (без перебоев {Dur(DateTime.Now - (_hist.Outages.LastOrDefault()?.To ?? _upSince))})");
        var last = _hist.Speeds.LastOrDefault();
        if (last != null) sb.AppendLine($"Скорость: {last.Mbps:F1} Мбит/с ({last.Time:dd.MM HH:mm})" + (UsualSpeed() is double u ? $", обычно {u:F0}" : ""));
        var week = _hist.Outages.Where(o => DateTime.Now - o.From < TimeSpan.FromDays(7)).ToList();
        sb.AppendLine(week.Count == 0 ? "Перебоев за 7 дней: нет" : $"Перебоев за 7 дней: {week.Count}");
        foreach (var o in week.TakeLast(8)) sb.AppendLine($"• {o.From:dd.MM HH:mm}–{o.To:HH:mm} ({Dur(o.To - o.From)})");
        var speeds = _hist.Speeds.Where(s => DateTime.Now - s.Time < TimeSpan.FromDays(2)).TakeLast(8).ToList();
        if (speeds.Count > 1) sb.AppendLine("Замеры: " + string.Join(" · ", speeds.Select(s => $"{s.Time:HH:mm} {s.Mbps:F0}")));
        sb.AppendLine(_cfg.SpeedChecks ? "\nСкорость проверяется каждые 3 часа (≈50–150 МБ трафика за раз)." : "\nАвтопроверка скорости выключена.");
        return new BotReply
        {
            Text = sb.ToString(),
            Inline = new()
            {
                new() { ("🚀 Проверить скорость сейчас", "net:speed") },
                new() { (_cfg.SpeedChecks ? "⏸ Не проверять скорость сама" : "▶ Проверять скорость каждые 3 ч", "net:auto") },
                new() { (_cfg.Monitor ? "🔕 Выключить наблюдение" : "🔔 Включить наблюдение", "net:mon") },
            },
        };
    }

    BotReply VpnScreen()
    {
        if (Vpn == null) return "🔐 VPN есть только на Windows-сервере.";
        if (Vpn.Problem != null) return "🔐 VPN не работает: " + Vpn.Problem + "\n\nНа компьютере-сервере в NetBond → «Сервер» → «⚡ Применить настройки заново».";
        var sb = new StringBuilder("🔐 VPN — интернет через дом откуда угодно: в кафе, в поездке, за границей. Плюс блокировка рекламы и в мобильном интернете.\n\n");
        if (_grey) sb.AppendLine("⚠️ У провайдера «серый» IP — из интернета к дому не подключиться. Нужен «белый» IP.\n");
        sb.AppendLine(_cfg.Vpn.Peers.Count == 0 ? "Устройств пока нет." : "Устройства:");
        foreach (var p in _cfg.Vpn.Peers) sb.AppendLine($"• {p.Name} ({p.Created:dd.MM.yyyy})");
        var rows = new List<List<(string, string)>> { new() { ("➕ Подключить устройство", "vpn:new") } };
        foreach (var p in _cfg.Vpn.Peers) rows.Add(new() { ("🗑 " + p.Name, "vpnrm:" + p.Ip) });
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    async Task<BotReply?> VpnAdd(long chat, string name)
    {
        if (Vpn == null || Vpn.Problem != null) return VpnScreen();
        name = name.Trim();
        if (name.Length > 40) name = name[..40];
        if (name.Length == 0) return null;
        var vc = _cfg.Vpn;
        if (vc.Peers.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return $"Устройство «{name}» уже есть — придумайте другое имя.";
        var used = vc.Peers.Select(p => p.Ip).ToHashSet();
        var ip = Enumerable.Range(2, 252).Select(i => $"{vc.Subnet}.{i}").FirstOrDefault(x => !used.Contains(x));
        if (ip == null) return "Больше устройств добавить нельзя.";
        (string priv, string pub) keys;
        try { keys = Vpn.NewKeys(); }
        catch (Exception ex) { return "Не получилось создать ключи: " + ex.Message; }
        var peer = new VpnPeer { Name = name, Public = keys.pub, Ip = ip, Created = DateTime.Now };
        vc.Peers.Add(peer);
        try { Vpn.Apply(vc); }
        catch (Exception ex) { vc.Peers.Remove(peer); return "VPN не принял устройство: " + ex.Message; }
        SaveConfig();
        Log($"Telegram: VPN — добавлено устройство «{name}»");
        if (_publicIp == null) await WatchIp();
        var conf =
            "[Interface]\n" +
            $"PrivateKey = {keys.priv}\n" +
            $"Address = {ip}/32\n" +
            $"DNS = {Vpn.DnsAddress(vc)}\n\n" +
            "[Peer]\n" +
            $"PublicKey = {vc.ServerPublic}\n" +
            $"Endpoint = {_publicIp ?? "АДРЕС-СЕРВЕРА"}:{vc.Port}\n" +
            "AllowedIPs = 0.0.0.0/0\n" +
            "PersistentKeepalive = 25\n";
        var bot = _bot;
        if (bot == null) return null;
        await bot.SendAsync(chat, new BotReply
        {
            Text = $"✅ VPN для «{name}» готов.\n\n" +
                   "1) Установите приложение WireGuard (Google Play / App Store / wireguard.com для компьютера).\n" +
                   "2) Телефон: откройте файл ниже и выберите WireGuard. Или в приложении «+» → «Сканировать QR-код» и наведите на QR (если он открыт на другом экране).\n" +
                   "   Компьютер: WireGuard → «Импорт туннеля из файла».\n" +
                   "3) Включите переключатель — весь интернет пойдёт через дом.\n\n" +
                   "⚠️ Файл и QR — это ключ. Не показывайте посторонним; одно устройство — один файл.",
            Keyboard = FullMenu,
        });
        var safe = new string(name.Where(char.IsLetterOrDigit).ToArray());
        if (safe.Length == 0) safe = "vpn";
        var tmp = Path.Combine(Path.GetTempPath(), "netbond-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var confPath = Path.Combine(tmp, $"home-{safe}.conf");
            await File.WriteAllTextAsync(confPath, conf);
            await bot.SendFileAsync(chat, confPath, null, "Файл для WireGuard");
            var png = Path.Combine(tmp, "qr.png");
            using (var gen = new QRCoder.QRCodeGenerator())
            using (var data = gen.CreateQrCode(conf, QRCoder.QRCodeGenerator.ECCLevel.L))
                await File.WriteAllBytesAsync(png, new QRCoder.PngByteQRCode(data).GetGraphic(8));
            await bot.SendFileAsync(chat, png, null, $"QR-код для WireGuard ({name})");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        return null;
    }

    // ------------------------------------------------------------------ bot: buttons and typed answers

    /// <summary>A typed answer to a question asked by these screens; null = not ours.</summary>
    async Task<BotReply?> NetText(BotUser user, string waiting, string text)
    {
        switch (waiting)
        {
            case "blocksite":
            case "allowsite":
            {
                var d = DomainSet.Normalize(text);
                if (d == null) return "Не похоже на адрес сайта. Пример: tiktok.com";
                var (add, other) = waiting == "blocksite" ? (_cfg.BlockSites, _cfg.AllowSites) : (_cfg.AllowSites, _cfg.BlockSites);
                other.Remove(d);
                if (!add.Contains(d)) add.Add(d);
                RebuildSiteLists();
                SaveConfig();
                Log($"Telegram: {(waiting == "blocksite" ? "запрещён" : "разрешён")} сайт {d}");
                return waiting == "blocksite"
                    ? $"⛔ {d} запрещён на всех устройствах дома (и в VPN). Через минуту-две перестанет открываться."
                    : $"✅ {d} разрешён — блокировка его больше не трогает.";
            }
            case "vpnname": return await VpnAdd(user.Chat, text);
        }
        if (waiting.StartsWith("devname:"))
        {
            var dev = _cfg.Devices.FirstOrDefault(x => x.Id == waiting[8..]);
            if (dev == null) return "Это устройство уже забыто";
            dev.Name = text.Trim().Length > 30 ? text.Trim()[..30] : text.Trim();
            SaveConfig();
            return DeviceScreen(dev);
        }
        return null;
    }

    /// <summary>Buttons of these screens; (false, _) = not ours.</summary>
    async Task<(bool, BotReply?)> NetButton(BotUser user, string data)
    {
        var now = DateTime.Now;
        NetDevice? Dev(string id) { lock (_netLock) return _cfg.Devices.FirstOrDefault(x => x.Id == id); }
        BotReply Saved(NetDevice d) { SaveConfig(); return DeviceScreen(d); }
        int colon = data.IndexOf(':');
        string head = colon < 0 ? data : data[..colon], arg = colon < 0 ? "" : data[(colon + 1)..];
        switch (head)
        {
            case "ab":
                switch (arg)
                {
                    case "on": _cfg.AdBlock = true; _cfg.AdBlockPausedUntil = default; SaveConfig(); return (true, BlockScreen());
                    case "off": _cfg.AdBlock = false; SaveConfig(); return (true, BlockScreen());
                    case "p10": _cfg.AdBlockPausedUntil = now.AddMinutes(10); SaveConfig(); return (true, BlockScreen());
                    case "p60": _cfg.AdBlockPausedUntil = now.AddHours(1); SaveConfig(); return (true, BlockScreen());
                    case "recent": return (true, Recent());
                    case "rules": return (true, Rules());
                    case "howto": return (true, HowToRouter());
                    case "block": _waiting[user.Chat] = "blocksite"; return (true, "Какой сайт запретить? Напишите адрес, например tiktok.com");
                    case "allow": _waiting[user.Chat] = "allowsite"; return (true, "Какой сайт разрешить? Напишите адрес, например example.com");
                }
                return (true, null);
            case "rmb":
            case "rma":
            {
                var list = head == "rmb" ? _cfg.BlockSites : _cfg.AllowSites;
                list.RemoveAll(s => Cut(s) == arg);
                RebuildSiteLists();
                SaveConfig();
                return (true, _cfg.BlockSites.Count + _cfg.AllowSites.Count > 0 ? Rules() : "Правил больше нет.");
            }
            case "dev": return (true, Dev(arg) is { } d0 ? DeviceScreen(d0) : "Это устройство уже забыто");
            case "don": if (Dev(arg) is { } d1) { d1.OffUntil = default; return (true, Saved(d1)); } break;
            case "doff1": if (Dev(arg) is { } d2) { d2.OffUntil = now.AddHours(1); return (true, Saved(d2)); } break;
            case "doffm": if (Dev(arg) is { } d3) { d3.OffUntil = now.Date.AddDays(now.Hour < 7 ? 0 : 1).AddHours(7); return (true, Saved(d3)); } break;
            case "doffx": if (Dev(arg) is { } d4) { d4.OffUntil = DateTime.MaxValue; return (true, Saved(d4)); } break;
            case "dad": if (Dev(arg) is { } d5) { d5.Adult = !d5.Adult; return (true, Saved(d5)); } break;
            case "dnt": if (Dev(arg) is { } d6) return (true, NightMenu(d6)); break;
            case "dren": _waiting[user.Chat] = "devname:" + arg; return (true, "Как назвать это устройство? Например: Телефон Маши");
            case "ddel":
                if (Dev(arg) is { } d7) lock (_netLock) { _cfg.Devices.Remove(d7); foreach (var k in _ipToDevice.Where(x => x.Value == arg).Select(x => x.Key).ToList()) _ipToDevice.Remove(k); SaveConfig(); }
                return (true, DevicesScreen());
            case "dns":
            {
                var p = arg.Split(':', 3);
                if (p.Length < 3 || Dev(p[2]) is not { } d8) break;
                if (p[0] == "off") d8.Night = false;
                else { d8.Night = true; d8.NightFrom = int.Parse(p[0]); d8.NightTo = int.Parse(p[1]); }
                return (true, Saved(d8));
            }
            case "net":
                if (arg == "speed")
                {
                    if (_speedRunning) return (true, "Скорость уже проверяется, подождите…");
                    var chat = user.Chat;
                    _ = Task.Run(async () =>
                    {
                        var r = await SpeedCheck(chat);
                        if (_bot != null) await _bot.SendAsync(chat, new BotReply { Text = r is double m ? $"🚀 Скорость домашнего интернета: {m:F1} Мбит/с" + (UsualSpeed() is double u ? $" (обычно {u:F0})" : "") : "Не получилось проверить скорость", Keyboard = FullMenu });
                    });
                    return (true, "Проверяю скорость, это займёт около 15 секунд…");
                }
                if (arg == "auto") { _cfg.SpeedChecks = !_cfg.SpeedChecks; SaveConfig(); return (true, NetScreen()); }
                if (arg == "mon") { _cfg.Monitor = !_cfg.Monitor; SaveConfig(); return (true, NetScreen()); }
                return (true, null);
            case "vpn":
                if (Vpn == null || Vpn.Problem != null) return (true, VpnScreen());
                _waiting[user.Chat] = "vpnname";
                return (true, "Как назвать устройство? Например: Мой телефон, Ноутбук, Телефон Маши");
            case "vpnrm":
                if (_cfg.Vpn.Peers.FirstOrDefault(x => x.Ip == arg) is not { } pr) return (true, "Его уже нет");
                return (true, new BotReply
                {
                    Text = $"Отключить «{pr.Name}» от VPN? Этот файл/QR перестанет работать.",
                    Inline = new() { new() { ("✅ Да, отключить", "vpnrmok:" + arg), ("Отмена", "cancel") } },
                });
            case "vpnrmok":
            {
                var peer = _cfg.Vpn.Peers.FirstOrDefault(x => x.Ip == arg);
                if (peer == null) return (true, "Его уже нет");
                _cfg.Vpn.Peers.Remove(peer);
                try { Vpn?.Apply(_cfg.Vpn); } catch (Exception ex) { Log("VPN: " + ex.Message); }
                SaveConfig();
                Log($"Telegram: VPN — отключено устройство «{peer.Name}»");
                return (true, VpnScreen());
            }
        }
        if (data.StartsWith("alw#") && int.TryParse(data[4..], out var idx) && idx < _recentList.Count)
        {
            var dom = _recentList[idx];
            _cfg.BlockSites.Remove(dom);
            if (!_cfg.AllowSites.Contains(dom)) _cfg.AllowSites.Add(dom);
            RebuildSiteLists();
            SaveConfig();
            return (true, $"✅ {dom} разрешён. Обновите страницу или перезапустите приложение через минуту.");
        }
        await Task.CompletedTask;
        return (false, null);
    }
}
