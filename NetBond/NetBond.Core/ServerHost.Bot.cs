using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NetBond;

// Telegram bot: owners (full access) and invited people (full or limited), plus the photo cloud.
public sealed partial class ServerHost
{
    const string BStatus = "📊 Статус", BPhotos = "🖼 Мои фото", BKeys = "🔑 Ключи NetBond", BUsers = "👥 Доступ к боту",
        BAuto = "📲 Автозагрузка", BIp = "🌐 Адрес", BLog = "📜 Журнал", BReboot = "🔄 Перезагрузить", BOff = "⏹ Выключить сервер";
    static readonly string[][] FullMenu =
    {
        new[] { BStatus, BPhotos }, new[] { BBlock, BDevices }, new[] { BVpn, BNet },
        new[] { BKeys, BUsers }, new[] { BAuto, BIp }, new[] { BLog, BReboot }, new[] { BOff },
    };
    static readonly string[][] LimitedMenu = { new[] { BStatus, BPhotos }, new[] { BAuto, BIp } };
    readonly Dictionary<long, string> _waiting = new(); // chat -> what we asked ("key")
    readonly object _indexLock = new();
    readonly Dictionary<long, (int n, long bytes, bool scheduled)> _saved = new();

    void RestartBot()
    {
        _botCts?.Cancel();
        _bot = null;
        if (string.IsNullOrWhiteSpace(_cfg.TelegramToken)) return;
        _botCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _bot = new TelegramBot(_cfg.TelegramToken, OnUpdate, Log);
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
        foreach (var u in _cfg.BotUsers.Where(u => u.Full).ToList())
            await bot.SendAsync(u.Chat, new BotReply { Text = text, Keyboard = FullMenu });
    }

    string AddressText() =>
        _publicIp != null ? $"Адрес: {_publicIp}   Порт: {_cfg.Port}" : $"Порт: {_cfg.Port} (внешний IP пока не определён)";

    BotUser NewUser(long chat, string name, bool full)
    {
        var safe = new string(name.Where(ch => char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-').ToArray()).Trim();
        if (safe.Length == 0) safe = "user";
        return new BotUser { Chat = chat, Name = name.Length > 0 ? name : "user", Full = full, Folder = $"{safe}_{chat}" };
    }

    string UserDir(BotUser u) => Path.Combine(CloudRoot, u.Folder);

    string? DavAuth(string login, string password)
    {
        foreach (var u in _cfg.BotUsers.ToList())
            if (u.DavLogin.Length > 0 && u.DavLogin == login &&
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(u.DavPassword), Encoding.UTF8.GetBytes(password)))
                return UserDir(u);
        return null;
    }

    async Task<BotReply?> OnUpdate(BotUpdate upd)
    {
        var reply = await Handle(upd);
        if (reply == null) return null;
        var user = _cfg.BotUsers.FirstOrDefault(u => u.Chat == upd.Chat);
        if (user != null && reply.Inline == null && reply.Keyboard == null) reply.Keyboard = user.Full ? FullMenu : LimitedMenu;
        if (user == null && reply.Inline == null) reply.RemoveKeyboard = true;
        return reply;
    }

    async Task<BotReply?> Handle(BotUpdate upd)
    {
        long chat = upd.Chat;
        var text = upd.Text.Trim();
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var cmd = parts.Length > 0 ? parts[0].Split('@')[0].ToLowerInvariant() : "";
        var arg = parts.Length > 1 ? parts[1] : "";
        var user = _cfg.BotUsers.FirstOrDefault(u => u.Chat == chat);

        if (user == null)
        {
            int tries = _pairTries.GetValueOrDefault(chat);
            if (tries >= 5) return null; // too many wrong codes: ignore this chat
            // the code typed on its own (without /start) works too
            if (cmd != "/start" && text.Length == 8 && text.All(char.IsDigit)) { arg = text; cmd = "/start"; }
            if (cmd == "/start" && arg.Length > 0)
            {
                bool full;
                var inv = _cfg.Invites.FirstOrDefault(i => "inv_" + i.Code == arg && i.ExpiresUtc > DateTime.UtcNow);
                if (arg == _cfg.PairCode) full = true;
                else if (inv != null) { full = inv.Full; _cfg.Invites.Remove(inv); }
                else { _pairTries[chat] = tries + 1; return "Код неверный или приглашение устарело. Попросите новое."; }
                var nu = NewUser(chat, upd.FromName, full);
                _cfg.BotUsers.Add(nu);
                SaveConfig();
                Log($"Telegram: присоединился {nu.Name} ({(full ? "полный" : "ограниченный")} доступ)");
                foreach (var o in _cfg.BotUsers.Where(u => u.Full && u.Chat != chat).ToList())
                    if (_bot != null) await _bot.SendAsync(o.Chat, new BotReply { Text = $"👥 {nu.Name} присоединился к боту ({(full ? "полный" : "ограниченный")} доступ)", Keyboard = FullMenu });
                return full
                    ? "✅ Готово, у вас полный доступ к серверу. Пользуйтесь кнопками внизу 👇\n\n📷 Отправьте сюда фото или видео — они сохранятся в ваше облако."
                    : "✅ Готово! Вам открыто облако и статус сервера.\n\n📷 Отправьте сюда фото или видео — они сохранятся в ваше облако. «📲 Автозагрузка» — чтобы фото с телефона сохранялись сами.";
            }
            return _cfg.BotUsers.Any(u => u.Full)
                ? "🔒 Это частный сервер. Попросите у владельца ссылку-приглашение."
                : "🔒 Это частный сервер.\n\nЕсли он ваш: на компьютере-сервере откройте NetBond → вкладка «Сервер» → под токеном бота написан код. " +
                  "Отправьте сюда этот код (8 цифр) — или отсканируйте телефоном QR-код там же.";
        }

        if (user.Name is "владелец" or "user" && upd.FromName.Length > 0) { user.Name = upd.FromName; SaveConfig(); }

        if (upd.Media != null) return await SaveMedia(user, upd.Media);

        if (upd.IsButton) return await Button(user, text);

        if (_waiting.Remove(chat, out var waiting) && !text.StartsWith('/') && !FullMenu.SelectMany(r => r).Contains(text))
        {
            if (waiting == "key" && user.Full) return await AddKey(chat, text);
            if (user.Full && await NetText(user, waiting, text) is { } nr) return nr;
            if (user.Full && waiting == "vpnname") return null; // answered with files already
        }

        string c = text switch
        {
            BStatus => "/status", BPhotos => "/photos", BKeys => "/keys", BUsers => "/users", BAuto => "/auto",
            BIp => "/ip", BLog => "/log", BReboot => "/reboot", BOff => "/off",
            BBlock => "/adblock", BDevices => "/devices", BVpn => "/vpn", BNet => "/internet", _ => cmd,
        };
        switch (c)
        {
            case "/status": return Status(user);
            case "/photos": return PhotosSummary(user);
            case "/auto": return AutoUpload(user, false);
            case "/ip":
                await WatchIp();
                return AddressText();
        }
        if (!user.Full) return "Пользуйтесь кнопками внизу 👇\n📷 Чтобы сохранить фото или видео — просто отправьте его сюда.";

        switch (c)
        {
            case "/keys": return KeysList();
            case "/adblock": return BlockScreen();
            case "/devices": return DevicesScreen();
            case "/vpn": return VpnScreen();
            case "/internet": return NetScreen();
            case "/add":
                if (arg.Length > 0) return await AddKey(chat, arg);
                _waiting[chat] = "key";
                return "Для кого ключ NetBond? Напишите имя:";
            case "/del": return arg.Length == 0 ? "Напишите имя: /del Имя" : DeleteKey(arg);
            case "/users": return UsersList(user);
            case "/log":
                lock (_log) return _log.Count == 0 ? "Пусто" : string.Join("\n", _log.TakeLast(25));
            case "/reboot":
                if (Reboot == null) return "Перезагрузка здесь недоступна";
                return new BotReply
                {
                    Text = "Перезагрузить компьютер-сервер? Через 1–2 минуты он включится сам и напишет сюда.",
                    Inline = new() { new() { ("🔄 Да, перезагрузить", "rebootok"), ("Отмена", "cancel") } },
                };
            case "/off":
                if (TurnOff == null) return "Выключение через бота здесь недоступно";
                return new BotReply
                {
                    Text = "Выключить сервер на этом компьютере?\n\nОн перестанет работать и не включится сам после перезагрузки. Сон, крышка, зарядка и порты вернутся как были до сервера. " +
                           "Бот освободится — его можно сразу включить на другом компьютере. " +
                           "Снова включить этот: в NetBond на нём, вкладка «Сервер» → «Сделать этот ПК сервером».",
                    Inline = new() { new() { ("⏹ Да, выключить", "offok"), ("Отмена", "cancel") } },
                };
            default:
                return "Пользуйтесь кнопками внизу 👇\n📷 Чтобы сохранить фото или видео — просто отправьте его сюда.";
        }
    }

    async Task<BotReply?> Button(BotUser user, string data)
    {
        if (data == "cancel") { _waiting.Remove(user.Chat); return "Отменено"; }
        if (data.StartsWith("photos:")) return await SendPhotos(user, int.Parse(data[7..]));
        if (data == "davnew") return AutoUpload(user, true);
        if (!user.Full) return null;
        var (mine, nreply) = await NetButton(user, data);
        if (mine) return nreply;
        if (data == "keynew") { _waiting[user.Chat] = "key"; return "Для кого ключ NetBond? Напишите имя:"; }
        if (data.StartsWith("show:"))
        {
            var k = _cfg.Keys.FirstOrDefault(x => x.Name == data[5..]);
            return k == null ? "Такого ключа уже нет" : FriendMessage(k);
        }
        if (data.StartsWith("del:")) return new BotReply
        {
            Text = $"Забрать ключ NetBond у «{data[4..]}»? Он сразу отключится.",
            Inline = new() { new() { ("✅ Да, забрать", "delok:" + data[4..]), ("Отмена", "cancel") } },
        };
        if (data.StartsWith("delok:")) return DeleteKey(data[6..]);
        if (data is "inv:full" or "inv:lim") return Invite(data == "inv:full");
        if (data.StartsWith("urm:") && long.TryParse(data[4..], out var rc))
        {
            var u = _cfg.BotUsers.FirstOrDefault(x => x.Chat == rc);
            if (u == null) return "Его уже нет";
            return new BotReply
            {
                Text = $"Убрать «{u.Name}» из бота? Его фото останутся на компьютере-сервере.",
                Inline = new() { new() { ("✅ Да, убрать", "urmok:" + rc), ("Отмена", "cancel") } },
            };
        }
        if (data.StartsWith("urmok:") && long.TryParse(data[6..], out var rc2))
        {
            if (rc2 == user.Chat) return "Себя убрать нельзя";
            var u = _cfg.BotUsers.FirstOrDefault(x => x.Chat == rc2);
            if (u == null) return "Его уже нет";
            _cfg.BotUsers.Remove(u);
            SaveConfig();
            Log($"Telegram: убран {u.Name}");
            return $"«{u.Name}» больше не может пользоваться ботом и облаком.";
        }
        if (data == "rebootok")
        {
            if (Reboot == null) return "Перезагрузка здесь недоступна";
            Log("Telegram: перезагрузка");
            _ = Task.Run(async () => { await Task.Delay(3000); Reboot(); });
            return "🔄 Перезагружаю. Напишу, когда сервер снова запустится.";
        }
        if (data == "offok")
        {
            if (TurnOff == null) return "Выключение через бота здесь недоступно";
            Log("Telegram: сервер выключен");
            _cfg.Disabled = true;
            SaveConfig();
            await NotifyOwners($"⏹ Сервер выключен ({Environment.MachineName}). Бот свободен для другого компьютера.");
            _ = Task.Run(async () => { await Task.Delay(1500); TurnOff(); });
            return null;
        }
        return null;
    }

    // ------------------------------------------------------------------ status, keys, people

    BotReply Status(BotUser user)
    {
        var sb = new StringBuilder("🟢 Сервер работает\n");
        sb.AppendLine(AddressText());
        if (_grey) sb.AppendLine("⚠️ «Серый» IP — из интернета не подключиться, нужен «белый» IP у провайдера");
        var (files, bytes) = CloudStats(UserDir(user));
        sb.AppendLine($"🖼 Ваше облако: {Files(files)}, {Gb(bytes)}");
        var free = FreeSpace();
        if (free >= 0) sb.AppendLine($"💾 Свободно на диске: {Gb(free)}");
        if (user.Full)
        {
            var up = DateTime.Now - _started;
            sb.AppendLine($"Скорость сейчас: {_mbps:F1} Мбит/с");
            sb.AppendLine($"Работает: {(int)up.TotalDays} д {up.Hours} ч {up.Minutes} мин");
            var plat = PlatformStatus?.Invoke();
            if (plat != null) sb.AppendLine(plat);
            var cl = _server.Clients();
            sb.AppendLine(cl.Count == 0 ? "Через сервер сейчас никто не подключён" : "Подключены к NetBond:");
            foreach (var c in cl) sb.AppendLine($"• {c.KeyName}: каналов {c.Links}, соединений {c.Streams}");
        }
        return sb.ToString();
    }

    BotReply KeysList()
    {
        var rows = _cfg.Keys.Select(k => new List<(string, string)> { ("📨 " + k.Name, "show:" + k.Name), ("🗑 Забрать", "del:" + k.Name) }).ToList();
        rows.Add(new() { ("➕ Новый ключ", "keynew") });
        return new BotReply { Text = "Ключи NetBond (для объединения интернета). «📨 Имя» — сообщение для друга, «🗑» — забрать:", Inline = rows };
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
        if (_bot is { } bot) await bot.SendAsync(chat, new BotReply { Text = $"✅ Ключ для «{name}» создан. Перешлите ему сообщение ниже 👇", Keyboard = FullMenu });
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

    BotReply UsersList(BotUser me)
    {
        var sb = new StringBuilder("Кто пользуется ботом:\n");
        var rows = new List<List<(string, string)>>();
        foreach (var u in _cfg.BotUsers)
        {
            sb.AppendLine($"• {u.Name} — {(u.Full ? "полный доступ" : "облако и статус")}{(u.Chat == me.Chat ? " (вы)" : "")}");
            if (u.Chat != me.Chat) rows.Add(new() { ("❌ Убрать " + u.Name, "urm:" + u.Chat) });
        }
        rows.Add(new() { ("➕ Пригласить: полный доступ", "inv:full") });
        rows.Add(new() { ("➕ Пригласить: облако и статус", "inv:lim") });
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    BotReply Invite(bool full)
    {
        _cfg.Invites.RemoveAll(i => i.ExpiresUtc < DateTime.UtcNow);
        const string abc = "abcdefghjkmnpqrstuvwxyz23456789";
        var code = new string(Enumerable.Range(0, 12).Select(_ => abc[RandomNumberGenerator.GetInt32(abc.Length)]).ToArray());
        _cfg.Invites.Add(new BotInvite { Code = code, Full = full, ExpiresUtc = DateTime.UtcNow.AddHours(24) });
        SaveConfig();
        var link = _bot?.Username != null ? $"https://t.me/{_bot.Username}?start=inv_{code}" : $"(откройте бота и отправьте: /start inv_{code})";
        return $"Приглашение ({(full ? "полный доступ" : "облако и статус")}), действует 24 часа, одноразовое.\nПерешлите другу:\n\n{link}";
    }

    // ------------------------------------------------------------------ cloud

    static string Files(int n)
    {
        int a = n % 100, b = n % 10;
        return $"{n} " + (a is >= 11 and <= 14 ? "файлов" : b == 1 ? "файл" : b is >= 2 and <= 4 ? "файла" : "файлов");
    }

    static string Gb(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):F1} ГБ" : $"{b / (double)(1L << 20):F1} МБ";

    long FreeSpace()
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(CloudRoot))!).AvailableFreeSpace; } catch { return -1; }
    }

    static IEnumerable<FileInfo> CloudFiles(string dir) =>
        !Directory.Exists(dir) ? Enumerable.Empty<FileInfo>()
        : new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(f => !f.Name.EndsWith(".part") && f.Name != ".netbond-index.json");

    static (int files, long bytes) CloudStats(string dir)
    {
        int n = 0; long b = 0;
        try { foreach (var f in CloudFiles(dir)) { n++; b += f.Length; } } catch { }
        return (n, b);
    }

    Dictionary<string, string> LoadIndex(string dir)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, ".netbond-index.json"))) ?? new(); }
        catch { return new(); }
    }

    void SaveIndex(string dir, Dictionary<string, string> idx)
    {
        try { File.WriteAllText(Path.Combine(dir, ".netbond-index.json"), JsonSerializer.Serialize(idx)); } catch { }
    }

    async Task<BotReply?> SaveMedia(BotUser user, BotMedia m)
    {
        if (!_cfg.Cloud) return "Облако на этом сервере выключено.";
        if (m.Size > TelegramBot.MaxDownload)
            return $"❌ Файл {Gb(m.Size)} — Telegram не даёт ботам скачивать файлы больше 20 МБ.\n" +
                   $"Для больших видео включите «{BAuto}» — там без ограничений.";
        var now = DateTime.Now;
        var dir = Path.Combine(UserDir(user), now.ToString("yyyy-MM"));
        Directory.CreateDirectory(dir);
        string ext = m.Kind switch { "photo" => ".jpg", "voice" => ".ogg", "audio" => ".mp3", _ => ".mp4" };
        string name = m.FileName.Length > 0 ? string.Concat(m.FileName.Split(Path.GetInvalidFileNameChars()))
            : $"{(m.Kind == "photo" ? "photo" : m.Kind)}_{now:yyyyMMdd_HHmmss}{ext}";
        var path = Path.Combine(dir, name);
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        if (FreeSpace() is >= 0 and < 200L * 1024 * 1024) return "❌ На диске сервера почти не осталось места.";
        try { await _bot!.DownloadAsync(m.FileId, path, _cts.Token); }
        catch (Exception ex) { return "❌ Не удалось сохранить: " + ex.Message; }
        lock (_indexLock)
        {
            var root = UserDir(user);
            var idx = LoadIndex(root);
            idx[Path.GetRelativePath(root, path)] = m.FileId;
            SaveIndex(root, idx);
        }
        // one answer for an album of many photos
        bool schedule;
        lock (_saved)
        {
            var s = _saved.GetValueOrDefault(user.Chat);
            schedule = !s.scheduled;
            _saved[user.Chat] = (s.n + 1, s.bytes + new FileInfo(path).Length, true);
        }
        if (schedule)
            _ = Task.Run(async () =>
            {
                await Task.Delay(2500);
                (int n, long bytes, bool _) s;
                lock (_saved) { s = _saved[user.Chat]; _saved.Remove(user.Chat); }
                var (files, total) = CloudStats(UserDir(user));
                if (_bot != null)
                    await _bot.SendAsync(user.Chat, new BotReply
                    {
                        Text = $"✅ Сохранено: {Files(s.n)} ({Gb(s.bytes)}). Всего в облаке: {Files(files)} ({Gb(total)})",
                        Keyboard = user.Full ? FullMenu : LimitedMenu,
                    });
            });
        return null;
    }

    BotReply PhotosSummary(BotUser user)
    {
        var (files, bytes) = CloudStats(UserDir(user));
        if (files == 0)
            return $"В вашем облаке пока пусто.\n📷 Отправьте сюда фото или видео — они сохранятся на компьютер-сервер.\n" +
                   $"(Чтобы фото было в полном качестве — отправляйте «как файл».)\n«{BAuto}» — чтобы сохранялось само.";
        var free = FreeSpace();
        return new BotReply
        {
            Text = $"🖼 В вашем облаке {Files(files)} ({Gb(bytes)})." + (free >= 0 ? $"\n💾 Свободно на диске: {Gb(free)}" : ""),
            Inline = new() { new() { ("Показать последние", "photos:0") } },
        };
    }

    async Task<BotReply?> SendPhotos(BotUser user, int offset)
    {
        var root = UserDir(user);
        var all = CloudFiles(root).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        var page = all.Skip(offset).Take(5).ToList();
        if (page.Count == 0) return "Больше файлов нет";
        Dictionary<string, string> idx;
        lock (_indexLock) idx = LoadIndex(root);
        bool changed = false;
        foreach (var f in page)
        {
            var rel = Path.GetRelativePath(root, f.FullName);
            var caption = $"{f.LastWriteTime:dd.MM.yyyy HH:mm} · {Gb(f.Length)}";
            idx.TryGetValue(rel, out var known);
            if (known == null && f.Length > TelegramBot.MaxUpload)
            {
                await _bot!.SendAsync(user.Chat, $"📁 {f.Name} ({Gb(f.Length)}) — слишком большой для Telegram, лежит на компьютере-сервере.");
                continue;
            }
            var id = await _bot!.SendFileAsync(user.Chat, f.FullName, known, caption, _cts.Token);
            if (id == null && known != null) id = await _bot.SendFileAsync(user.Chat, f.FullName, null, caption, _cts.Token);
            if (id != null && id != known) { idx[rel] = id; changed = true; }
        }
        if (changed) lock (_indexLock) { var cur = LoadIndex(root); foreach (var kv in idx) cur[kv.Key] = kv.Value; SaveIndex(root, cur); }
        int shown = offset + page.Count;
        return shown < all.Count
            ? new BotReply { Text = $"Показано {shown} из {all.Count}", Inline = new() { new() { ("Ещё 5", $"photos:{shown}") } } }
            : $"Это все файлы ({Files(all.Count)})";
    }

    BotReply AutoUpload(BotUser user, bool newPassword)
    {
        if (!_cfg.Cloud || _cloud == null) return "Облако на этом сервере выключено.";
        if (user.DavLogin.Length == 0 || newPassword)
        {
            const string abc = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            user.DavLogin = "u" + Math.Abs(user.Chat % 1_000_000);
            if (_cfg.BotUsers.Any(u => u != user && u.DavLogin == user.DavLogin)) user.DavLogin += "x" + RandomNumberGenerator.GetInt32(100, 999);
            user.DavPassword = new string(Enumerable.Range(0, 14).Select(_ => abc[RandomNumberGenerator.GetInt32(abc.Length)]).ToArray());
            SaveConfig();
        }
        int port = _cfg.CloudPortOrDefault;
        var host = _publicIp ?? "АДРЕС-СЕРВЕРА";
        return new BotReply
        {
            Text =
                "📲 Автозагрузка фото и видео с телефона (без ограничения размера)\n\n" +
                $"Сервер: https://{host}:{port}/\nЛогин: {user.DavLogin}\nПароль: {user.DavPassword}\n\n" +
                "Android — приложение FolderSync:\n" +
                "1) Аккаунты → + → WebDAV. Адрес, логин, пароль как выше. Включите «Разрешить самоподписанный сертификат».\n" +
                "2) Синхронизация папок → + → локальная папка DCIM/Camera, удалённая «/», тип «На удалённый», «Мгновенная синхронизация».\n\n" +
                "iPhone — приложение PhotoSync:\n" +
                $"Настройки → Настроить → WebDAV → сервер {host}, порт {port}, SSL вкл., логин и пароль → «Автоперенос».\n\n" +
                "Всё, что загрузится, видно здесь в «🖼 Мои фото»." +
                (_grey ? "\n\n⚠️ У сервера «серый» IP — из интернета работать не будет, только в той же сети." : ""),
            Inline = new() { new() { ("🔁 Новый пароль", "davnew") } },
        };
    }
}
