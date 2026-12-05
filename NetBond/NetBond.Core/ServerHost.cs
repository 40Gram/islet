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
}

/// <summary>
/// A complete always-on server: the bonding server plus everything that lets it run unattended —
/// reloads keys when the config file changes, keeps the router port forwarded, watches the public IP,
/// and a Telegram bot to manage it from anywhere.
/// </summary>
public sealed class ServerHost : IDisposable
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

    /// <summary>Extra line for /status (battery etc.).</summary>
    public Func<string?>? PlatformStatus;
    /// <summary>Restart the computer (/reboot).</summary>
    public Action? Reboot;
    /// <summary>Also print the log somewhere (console).</summary>
    public Action<string>? Echo;

    public ServerHost(string cfgPath, string? statusPath)
    {
        _cfgPath = cfgPath;
        _statusPath = statusPath;
        _cfg = ServerConfig.Load(cfgPath);
        if (_cfg.Keys.Count == 0) _cfg.AddKey("me");
        if (string.IsNullOrEmpty(_cfg.PairCode)) _cfg.PairCode = RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString();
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
        _cfg.Save(_cfgPath);
        _cfgTime = File.GetLastWriteTimeUtc(_cfgPath);
    }

    public void Start()
    {
        _server.Start();
        var ct = _cts.Token;
        _ = Task.Run(() => Loop(ct, 3000, WatchConfig));
        _ = Task.Run(() => Loop(ct, 3000, WriteStatus));
        _ = Task.Run(() => Loop(ct, 5 * 60_000, WatchIp));
        _ = Task.Run(() => Loop(ct, 20 * 60_000, RefreshUpnp));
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
        _cfg.TelegramOwners = n.TelegramOwners;
        _cfg.Upnp = n.Upnp;
        _cfg.AllowPrivateTargets = n.AllowPrivateTargets;
        if (!string.IsNullOrEmpty(n.PairCode)) _cfg.PairCode = n.PairCode;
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
        };
        lock (_log) st.Log = _log.TakeLast(60).ToList();
        var tmp = _statusPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(st));
        File.Move(tmp, _statusPath, true);
        return Task.CompletedTask;
    }

    void RestartBot()
    {
        _botCts?.Cancel();
        _bot = null;
        if (string.IsNullOrWhiteSpace(_cfg.TelegramToken)) return;
        _botCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _bot = new TelegramBot(_cfg.TelegramToken, OnBotMessage, Log);
        var bot = _bot;
        _ = Task.Run(() => bot.RunAsync(_botCts.Token));
        Log("Telegram-бот включён");
        _ = Task.Run(async () =>
        {
            try { if (_publicIp == null) await WatchIp(); } catch { }
            await NotifyOwners("✅ Сервер NetBond запущен.\n" + AddressText());
        });
    }

    /// <summary>Message to the owners in Telegram.</summary>
    public Task Notify(string text) => NotifyOwners(text);

    async Task NotifyOwners(string text)
    {
        var bot = _bot;
        if (bot == null) return;
        foreach (var chat in _cfg.TelegramOwners.ToList()) await bot.SendAsync(chat, text);
    }

    string AddressText() =>
        _publicIp != null ? $"Адрес: {_publicIp}   Порт: {_cfg.Port}" : $"Порт: {_cfg.Port} (внешний IP пока не определён)";

    async Task<string?> OnBotMessage(long chat, string text)
    {
        text = text.Trim();
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var cmd = parts.Length > 0 ? parts[0].Split('@')[0].ToLowerInvariant() : "";
        var arg = parts.Length > 1 ? parts[1] : "";

        if (!_cfg.TelegramOwners.Contains(chat))
        {
            int tries = _pairTries.GetValueOrDefault(chat);
            if (tries >= 5) return null; // too many wrong codes: ignore this chat
            if (cmd == "/start" && arg.Length > 0 && arg != _cfg.PairCode) _pairTries[chat] = tries + 1;
            if (cmd == "/start" && arg.Length > 0 && arg == _cfg.PairCode)
            {
                _cfg.TelegramOwners.Add(chat);
                SaveConfig();
                Log($"Telegram: добавлен владелец {chat}");
                return "✅ Готово, теперь вы управляете этим сервером.\n\n" + Help();
            }
            return "🔒 Это частный сервер. Чтобы управлять им, отправьте: /start КОД\n(код написан в NetBond на сервере, вкладка «Сервер»)";
        }

        switch (cmd)
        {
            case "/start": case "/help": return Help();
            case "/status":
            {
                var cl = _server.Clients();
                var up = DateTime.Now - _started;
                var sb = new StringBuilder();
                sb.AppendLine("🟢 Сервер работает");
                sb.AppendLine(AddressText());
                if (_grey) sb.AppendLine("⚠️ «Серый» IP — из интернета не подключиться, нужен «белый» IP у провайдера");
                sb.AppendLine($"Скорость сейчас: {_mbps:F1} Мбит/с");
                sb.AppendLine($"Работает: {(int)up.TotalDays} д {up.Hours} ч {up.Minutes} мин");
                var plat = PlatformStatus?.Invoke();
                if (plat != null) sb.AppendLine(plat);
                sb.AppendLine(cl.Count == 0 ? "Сейчас никто не подключён" : "Подключены:");
                foreach (var c in cl) sb.AppendLine($"• {c.KeyName}: каналов {c.Links}, соединений {c.Streams}");
                return sb.ToString();
            }
            case "/ip":
                await WatchIp();
                return AddressText();
            case "/keys":
                return _cfg.Keys.Count == 0 ? "Ключей нет. /add Имя" :
                    string.Join("\n", _cfg.Keys.Select(k => $"• {k.Name}: {k.Key}"));
            case "/add":
            {
                var name = arg.Length > 0 ? arg : "друг" + (_cfg.Keys.Count + 1);
                if (_cfg.Keys.Any(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return $"Ключ «{name}» уже есть: /keys";
                var k = _cfg.AddKey(name);
                SaveConfig();
                _server.UpdateKeys();
                Log($"Telegram: создан ключ «{name}»");
                if (_publicIp == null) await WatchIp();
                return $"Ключ для «{name}» создан. Перешлите ему это сообщение:\n\n" +
                       "NetBond → режим «Через свой сервер»\n" +
                       $"Сервер: {_publicIp ?? "?"}\nПорт: {_cfg.Port}\nКлюч: {k.Key}";
            }
            case "/del":
            {
                if (arg.Length == 0) return "Напишите имя: /del Имя";
                int n = _cfg.Keys.RemoveAll(k => k.Name.Equals(arg, StringComparison.OrdinalIgnoreCase));
                if (n == 0) return $"Ключа «{arg}» нет: /keys";
                SaveConfig();
                _server.UpdateKeys();
                Log($"Telegram: удалён ключ «{arg}»");
                return $"Ключ «{arg}» удалён, этот человек отключён.";
            }
            case "/log":
                lock (_log) return _log.Count == 0 ? "Пусто" : string.Join("\n", _log.TakeLast(25));
            case "/reboot":
                if (Reboot == null) return "Перезагрузка здесь недоступна";
                if (arg != "да") return "Перезагрузить компьютер-сервер? Отправьте: /reboot да\n(через 1–2 минуты сервер включится сам)";
                Log("Telegram: перезагрузка");
                _ = Task.Run(async () => { await Task.Delay(3000); Reboot(); });
                return "🔄 Перезагружаю. Напишу, когда сервер снова запустится.";
            default:
                return Help();
        }
    }

    static string Help() =>
        "Команды:\n/status — состояние\n/add Имя — выдать ключ другу\n/keys — все ключи\n/del Имя — забрать ключ\n" +
        "/ip — адрес для подключения\n/log — последние события\n/reboot — перезагрузить компьютер";

    public void Dispose()
    {
        _cts.Cancel();
        _server.Dispose();
    }
}
