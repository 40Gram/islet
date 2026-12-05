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
        _bot = new TelegramBot(_cfg.TelegramToken, Menu, OnBotMessage, Log);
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

    const string BStatus = "📊 Статус", BAdd = "➕ Добавить друга", BKeys = "🔑 Ключи", BIp = "🌐 Адрес", BLog = "📜 Журнал", BReboot = "🔄 Перезагрузить", BOff = "⏹ Выключить сервер";
    static readonly string[][] Menu = { new[] { BStatus, BAdd }, new[] { BKeys, BIp }, new[] { BLog, BReboot }, new[] { BOff } };
    readonly Dictionary<long, string> _waiting = new(); // chat -> what we asked ("add")

    async Task NotifyOwners(string text)
    {
        var bot = _bot;
        if (bot == null) return;
        foreach (var chat in _cfg.TelegramOwners.ToList()) await bot.SendAsync(chat, text);
    }

    string AddressText() =>
        _publicIp != null ? $"Адрес: {_publicIp}   Порт: {_cfg.Port}" : $"Порт: {_cfg.Port} (внешний IP пока не определён)";

    async Task<BotReply?> OnBotMessage(long chat, string text, bool button)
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
                return "✅ Готово, теперь вы управляете этим сервером. Пользуйтесь кнопками внизу 👇";
            }
            return new BotReply { Text = "🔒 Это частный сервер. Чтобы управлять им, отправьте: /start КОД\n(код написан в NetBond на сервере, вкладка «Сервер»)", Menu = false };
        }

        // button presses under messages
        if (button)
        {
            if (text.StartsWith("del:")) return new BotReply
            {
                Text = $"Забрать ключ у «{text[4..]}»? Он сразу отключится.",
                Inline = new() { new() { ("✅ Да, забрать", "delok:" + text[4..]), ("Отмена", "cancel") } },
            };
            if (text.StartsWith("delok:")) return DeleteKey(text[6..]);
            if (text.StartsWith("show:"))
            {
                var k = _cfg.Keys.FirstOrDefault(x => x.Name == text[5..]);
                return k == null ? "Такого ключа уже нет" : FriendMessage(k);
            }
            if (text == "addask") { _waiting[chat] = "add"; return new BotReply { Text = "Как зовут друга? Напишите имя:", Menu = null }; }
            if (text == "rebootok") return DoReboot();
            if (text == "offok") return await DoTurnOff();
            if (text == "cancel") { _waiting.Remove(chat); return "Отменено"; }
            return null;
        }

        // the bot asked for a name
        if (_waiting.Remove(chat, out var waiting) && waiting == "add" && !text.StartsWith('/') && !Menu.SelectMany(r => r).Contains(text))
            return await AddKey(chat, text);

        switch (text == BStatus ? "/status" : text == BAdd ? "/addask" : text == BKeys ? "/keys" : text == BIp ? "/ip"
               : text == BLog ? "/log" : text == BReboot ? "/reboot" : text == BOff ? "/off" : cmd)
        {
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
            case "/addask":
                _waiting[chat] = "add";
                return new BotReply { Text = "Как зовут друга? Напишите имя:", Menu = null };
            case "/add":
                if (arg.Length == 0) { _waiting[chat] = "add"; return new BotReply { Text = "Как зовут друга? Напишите имя:", Menu = null }; }
                return await AddKey(chat, arg);
            case "/ip":
                await WatchIp();
                return AddressText();
            case "/keys":
            {
                if (_cfg.Keys.Count == 0) return new BotReply { Text = "Ключей нет", Inline = new() { new() { ("➕ Добавить друга", "addask") } } };
                var rows = _cfg.Keys.Select(k => new List<(string, string)> { ("📨 " + k.Name, "show:" + k.Name), ("🗑 Забрать", "del:" + k.Name) }).ToList();
                rows.Add(new() { ("➕ Добавить друга", "addask") });
                return new BotReply { Text = "Ключи. «📨 Имя» — сообщение для друга, «🗑» — забрать ключ:", Inline = rows };
            }
            case "/del":
                return arg.Length == 0 ? "Напишите имя: /del Имя" : DeleteKey(arg);
            case "/log":
                lock (_log) return _log.Count == 0 ? "Пусто" : string.Join("\n", _log.TakeLast(25));
            case "/reboot":
                if (Reboot == null) return "Перезагрузка здесь недоступна";
                if (arg == "да") return DoReboot();
                return new BotReply
                {
                    Text = "Перезагрузить компьютер-сервер? Через 1–2 минуты он включится сам и напишет сюда.",
                    Inline = new() { new() { ("🔄 Да, перезагрузить", "rebootok"), ("Отмена", "cancel") } },
                };
            case "/off":
                if (TurnOff == null) return "Выключение через бота здесь недоступно";
                return new BotReply
                {
                    Text = "Выключить сервер на этом компьютере?\n\nОн перестанет работать и не включится сам после перезагрузки. " +
                           "Бот освободится — его можно сразу включить на другом компьютере. " +
                           "Снова включить этот: в NetBond на нём, вкладка «Сервер» → «Сделать этот ПК сервером».",
                    Inline = new() { new() { ("⏹ Да, выключить", "offok"), ("Отмена", "cancel") } },
                };
            default:
                return Help();
        }
    }

    async Task<BotReply?> DoTurnOff()
    {
        if (TurnOff == null) return "Выключение через бота здесь недоступно";
        Log("Telegram: сервер выключен");
        _cfg.Disabled = true;
        SaveConfig();
        await NotifyOwners($"⏹ Сервер выключен ({Environment.MachineName}). Бот свободен для другого компьютера.");
        _ = Task.Run(async () => { await Task.Delay(1500); TurnOff(); });
        return null;
    }

    async Task<BotReply> AddKey(long chat, string name)
    {
        name = name.Trim();
        if (name.Length > 40) name = name[..40];
        if (_cfg.Keys.Any(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return $"Ключ «{name}» уже есть — смотрите «{BKeys}»";
        var k = _cfg.AddKey(name);
        SaveConfig();
        _server.UpdateKeys();
        Log($"Telegram: создан ключ «{name}»");
        if (_publicIp == null) await WatchIp();
        if (_bot is { } bot) await bot.SendAsync(chat, $"✅ Ключ для «{name}» создан. Перешлите ему сообщение ниже 👇");
        return FriendMessage(k);
    }

    BotReply FriendMessage(KeyEntry k) =>
        "NetBond → режим «Через свой сервер»\n" + $"Сервер: {_publicIp ?? "?"}\nПорт: {_cfg.Port}\nКлюч: {k.Key}";

    BotReply DeleteKey(string name)
    {
        int n = _cfg.Keys.RemoveAll(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (n == 0) return $"Ключа «{name}» нет";
        SaveConfig();
        _server.UpdateKeys();
        Log($"Telegram: удалён ключ «{name}»");
        return $"🗑 Ключ «{name}» забран, этот человек отключён.";
    }

    BotReply DoReboot()
    {
        if (Reboot == null) return "Перезагрузка здесь недоступна";
        Log("Telegram: перезагрузка");
        _ = Task.Run(async () => { await Task.Delay(3000); Reboot(); });
        return "🔄 Перезагружаю. Напишу, когда сервер снова запустится.";
    }

    static string Help() => "Пользуйтесь кнопками внизу 👇";

    public void Dispose()
    {
        _cts.Cancel();
        _server.Dispose();
    }
}
