using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NetBond;

// The router's own Telegram bot. The menu is always ONE message: buttons edit it in place, everything else the bot
// sent below it is deleted on the next press, the person's own messages are deleted once handled, notices vanish after a day.
public sealed partial class RouterHost
{
    sealed class BotState
    {
        public Dictionary<long, long> Menus { get; set; } = new();
        public List<Note> Notes { get; set; } = new();
    }
    sealed record Note(long Chat, long Id, DateTime Expires);

    BotState _state = new();
    readonly Dictionary<long, SemaphoreSlim> _chatLocks = new();
    readonly Dictionary<long, string> _waiting = new();
    readonly Dictionary<long, int> _badCodes = new();
    readonly Dictionary<long, List<(string ssid, int signal, bool secured)>> _scans = new();
    List<string> _recentShown = new();
    string NotesPath => Path.Combine(_dir, "router-bot.json");

    void LoadNotes()
    {
        try { if (File.Exists(NotesPath)) _state = JsonSerializer.Deserialize<BotState>(File.ReadAllText(NotesPath)) ?? new(); } catch { }
    }

    void SaveNotes()
    {
        try { lock (_state) File.WriteAllText(NotesPath, JsonSerializer.Serialize(_state)); } catch { }
    }

    void RestartBot()
    {
        _botCts?.Cancel();
        _bot = null;
        if (string.IsNullOrWhiteSpace(_cfg.BotToken)) return;
        _botCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _bot = new TelegramBot(_cfg.BotToken, OnUpdate, Log) { Commands = new[] { ("menu", "Меню роутера") } };
        var bot = _bot;
        _ = Task.Run(() => bot.RunAsync(_botCts.Token));
        Log("Бот роутера включён");
    }

    bool IsOwner(long chat) => _cfg.OwnerChat != 0 && chat == _cfg.OwnerChat;
    RouterGuest? Guest(long chat) => _cfg.Guests.FirstOrDefault(g => g.Chat == chat);
    bool Can(long chat, GuestRights r) => IsOwner(chat) || (Guest(chat) is { } g && (g.Rights & r) == r);

    /// <summary>Message to the owner (and guests with this right) — deleted by itself after a day.</summary>
    public async Task Notify(string text, List<List<(string, string)>>? buttons = null, GuestRights right = GuestRights.None)
    {
        var bot = _bot;
        if (bot == null) return;
        var chats = new List<long>();
        if (_cfg.OwnerChat != 0) chats.Add(_cfg.OwnerChat);
        if (right != GuestRights.None) chats.AddRange(_cfg.Guests.Where(g => (g.Rights & right) == right).Select(g => g.Chat));
        foreach (var chat in chats)
        {
            var id = await bot.SendAsync(chat, new BotReply { Text = text, Inline = buttons });
            if (id is long m) lock (_state) _state.Notes.Add(new Note(chat, m, DateTime.UtcNow.AddDays(1)));
        }
        SaveNotes();
    }

    async Task ExpireNotes()
    {
        var bot = _bot;
        if (bot == null) return;
        List<Note> old;
        lock (_state) { old = _state.Notes.Where(n => n.Expires < DateTime.UtcNow).ToList(); _state.Notes.RemoveAll(n => old.Contains(n)); }
        foreach (var n in old) await bot.DeleteAsync(n.Chat, n.Id);
        if (old.Count > 0) SaveNotes();
    }

    /// <summary>Deletes everything the bot sent to this chat except the menu.</summary>
    async Task CleanUp(long chat, long keep)
    {
        var bot = _bot;
        if (bot == null) return;
        List<Note> mine;
        lock (_state) { mine = _state.Notes.Where(n => n.Chat == chat && n.Id != keep).ToList(); _state.Notes.RemoveAll(n => mine.Contains(n)); }
        foreach (var n in mine) await bot.DeleteAsync(chat, n.Id);
        if (mine.Count > 0) SaveNotes();
    }

    /// <summary>Shows a screen in the menu message: edits it, or (first time / too old) sends a new one and deletes the old.</summary>
    async Task ShowMenu(long chat, BotReply screen, bool fresh = false)
    {
        var bot = _bot;
        if (bot == null) return;
        long old;
        lock (_state) old = _state.Menus.GetValueOrDefault(chat);
        if (!fresh && old != 0 && await bot.EditAsync(chat, old, screen)) return;
        var id = await bot.SendAsync(chat, screen);
        if (id is long m)
        {
            lock (_state) _state.Menus[chat] = m;
            SaveNotes();
        }
        if (old != 0) await bot.DeleteAsync(chat, old);
    }

    /// <summary>A message outside the menu (deleted on the next button press, or after a day).</summary>
    async Task Extra(long chat, string text)
    {
        if (_bot == null) return;
        var id = await _bot.SendAsync(chat, text);
        if (id is long m) { lock (_state) _state.Notes.Add(new Note(chat, m, DateTime.UtcNow.AddDays(1))); SaveNotes(); }
    }

    async Task<BotReply?> OnUpdate(BotUpdate u)
    {
        SemaphoreSlim gate;
        lock (_chatLocks) { if (!_chatLocks.TryGetValue(u.Chat, out gate!)) _chatLocks[u.Chat] = gate = new SemaphoreSlim(1, 1); }
        await gate.WaitAsync();
        try { await Handle(u); }
        catch (Exception ex) { Log("Бот роутера: " + ex.Message); }
        finally { gate.Release(); }
        return null;
    }

    async Task Handle(BotUpdate u)
    {
        long chat = u.Chat;
        var bot = _bot!;
        bool known = IsOwner(chat) || Guest(chat) != null;
        var text = u.Text.Trim();

        if (!known)
        {
            if (u.IsButton) return;
            if (_badCodes.GetValueOrDefault(chat) >= 5) return;
            if (u.MessageId != 0) _ = bot.DeleteAsync(chat, u.MessageId); // the code itself is not left in the chat
            var arg = text.StartsWith("/start") ? text[6..].Trim() : text;
            if (arg.Length == 0)
            {
                await CleanUp(chat, 0); // one hint per stranger, not a pile
                await Extra(chat, _cfg.OwnerChat == 0
                    ? "🔒 Это бот домашнего роутера.\n\nЕсли он ваш: на компьютере-роутере откройте NetBond → вкладка «Роутер» → там код (8 цифр) и QR. Отправьте сюда код или отсканируйте QR."
                    : "🔒 Это частный бот. Попросите у владельца приглашение.");
                return;
            }
            if (_cfg.OwnerChat == 0 && arg == _cfg.PairCode)
            {
                _cfg.OwnerChat = chat; _cfg.OwnerName = u.FromName;
                Save();
                Log($"Бот роутера: владелец — {u.FromName}");
                await CleanUp(chat, 0);
                await ShowMenu(chat, MainScreen(chat), true);
                return;
            }
            var inv = _cfg.Invites.FirstOrDefault(i => "inv_" + i.Code == arg && i.ExpiresUtc > DateTime.UtcNow);
            if (inv != null)
            {
                _cfg.Invites.Remove(inv);
                _cfg.Guests.Add(new RouterGuest { Chat = chat, Name = u.FromName.Length > 0 ? u.FromName : "гость", Rights = inv.Rights });
                Save();
                Log($"Бот роутера: гость {u.FromName}");
                await Notify($"👥 {u.FromName} теперь гость бота роутера ({RightsText(inv.Rights)})");
                await CleanUp(chat, 0);
                await ShowMenu(chat, MainScreen(chat), true);
                return;
            }
            _badCodes[chat] = _badCodes.GetValueOrDefault(chat) + 1;
            await Extra(chat, "Код неверный или приглашение устарело.");
            return;
        }

        if (u.IsButton)
        {
            long menu;
            lock (_state) menu = _state.Menus.GetValueOrDefault(chat);
            if (u.MessageId != menu && u.MessageId != 0)
            {
                // pressed under a notice: the notice goes away, the answer appears in the menu
                lock (_state) _state.Notes.RemoveAll(n => n.Chat == chat && n.Id == u.MessageId);
                await bot.DeleteAsync(chat, u.MessageId);
            }
            _waiting.Remove(chat);
            await CleanUp(chat, menu);
            var screen = await Button(chat, text);
            if (screen != null) await ShowMenu(chat, screen);
            return;
        }

        // typed text: delete it once handled
        if (u.MessageId != 0) _ = bot.DeleteAsync(chat, u.MessageId);
        if (_waiting.Remove(chat, out var w) && !text.StartsWith('/'))
        {
            var screen = await Typed(chat, w, text);
            await CleanUp(chat, _state.Menus.GetValueOrDefault(chat));
            await ShowMenu(chat, screen);
            return;
        }
        // anything else (/start, /menu, random text): a fresh menu at the bottom
        await CleanUp(chat, 0);
        await ShowMenu(chat, MainScreen(chat), true);
    }

    // ------------------------------------------------------------------ screens

    static List<(string, string)> Row(params (string, string)[] b) => b.ToList();
    static readonly List<(string, string)> BackRow = Row(("⬅️ Назад", "main"));

    BotReply MainScreen(long chat)
    {
        var now = DateTime.Now;
        var sb = new StringBuilder("🛡 Домашний роутер NetBond\n\n");
        if (Hotspot != null) sb.AppendLine(Hotspot.IsOn ? $"📶 Wi-Fi «{_cfg.Ssid}»: раздаётся · устройств {Hotspot.Clients().Count}" : $"📶 Wi-Fi: не раздаётся{(_hotspotError != null ? " — " + _hotspotError : "")}");
        sb.AppendLine(_dns == null ? "🚫 Блокировка: не работает (" + _dnsError + ")"
            : !_cfg.AdBlock ? "🚫 Блокировка рекламы: выключена"
            : _cfg.PausedUntil > now ? $"⏸ Блокировка на паузе до {_cfg.PausedUntil:HH:mm}"
            : $"🚫 Реклама блокируется · сегодня {_b:N0} из {_q:N0}" + (_q > 0 ? $" ({_b * 100 / _q}%)" : ""));
        sb.AppendLine("🔒 DNS: " + UpstreamText());
        if (IsOwner(chat) && _cfg.WebPasswordHash.Length > 0 && LanIp() is { } ip) sb.AppendLine($"🌐 Настройки в браузере: https://{ip}:{_cfg.WebPort}");
        var b = new List<(string, string)>();
        if (Can(chat, GuestRights.Stats)) b.Add(("📊 Статистика", "stats"));
        if (Can(chat, GuestRights.Devices)) b.Add(("📱 Устройства", "devs"));
        if (Can(chat, GuestRights.Pause)) b.Add((_cfg.PausedUntil > now || !_cfg.AdBlock ? "▶️ Включить блокировку" : "⏸ Пауза блокировки", "pause"));
        if (IsOwner(chat)) b.Add(("🔒 Шифрование DNS", "dnsm"));
        if (Can(chat, GuestRights.Wifi)) b.Add(("📶 Wi-Fi", "wifi"));
        if (Can(chat, GuestRights.Lists)) b.Add(("📋 Списки", "lists"));
        if (Can(chat, GuestRights.Wake)) b.Add(("💻 Включить ПК", "wake"));
        if (IsOwner(chat)) b.Add(("👥 Гости", "guests"));
        var rows = new List<List<(string, string)>>();
        for (int i = 0; i < b.Count; i += 2) rows.Add(b.Skip(i).Take(2).ToList());
        rows.Add(Row(("🔄 Обновить", "main")));
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    BotReply Stats()
    {
        var sb = new StringBuilder("📊 Статистика за сегодня\n\n");
        List<KeyValuePair<string, int>> tb, ta;
        List<KeyValuePair<string, (long q, long b)>> pd;
        lock (_lock)
        {
            tb = _topBlocked.OrderByDescending(x => x.Value).Take(8).ToList();
            ta = _topAllowed.OrderByDescending(x => x.Value).Take(5).ToList();
            pd = _perDevice.OrderByDescending(x => x.Value.q).Take(6).ToList();
        }
        sb.AppendLine($"Запросов: {_q:N0}, заблокировано: {_b:N0}" + (_q > 0 ? $" ({_b * 100 / _q}%)" : ""));
        sb.AppendLine($"В списках: {_lists.Block.Count:N0} адресов");
        if (tb.Count > 0) { sb.AppendLine("\n🚫 Чаще всего заблокировано:"); foreach (var t in tb) sb.AppendLine($"  {t.Key} — {t.Value}"); }
        if (ta.Count > 0) { sb.AppendLine("\n✅ Чаще всего открывали:"); foreach (var t in ta) sb.AppendLine($"  {t.Key} — {t.Value}"); }
        if (pd.Count > 0)
        {
            sb.AppendLine("\n📱 По устройствам (запросов / заблокировано):");
            foreach (var p in pd)
            {
                var d = _cfg.Devices.FirstOrDefault(x => x.Id == p.Key);
                sb.AppendLine($"  {(d != null ? DevName(d) : p.Key)} — {p.Value.q:N0} / {p.Value.b:N0}");
            }
        }
        return new BotReply { Text = sb.ToString(), Inline = new() { Row(("🕵 Что блокируется сейчас", "recent")), Row(("🔄 Обновить", "stats")), BackRow } };
    }

    BotReply Recent(long chat)
    {
        List<(DateTime t, string domain, string dev)> list;
        lock (_lock) list = _recent.ToList();
        var uniq = list.GroupBy(x => x.domain).Select(g => g.First()).Take(10).ToList();
        _recentShown = uniq.Select(x => x.domain).ToList();
        var sb = new StringBuilder("🕵 Последнее заблокированное.\n");
        if (Can(chat, GuestRights.Lists)) sb.AppendLine("Если сломался нужный сайт — нажмите на него, он попадёт в белый список.\n");
        var rows = new List<List<(string, string)>>();
        for (int i = 0; i < uniq.Count; i++)
        {
            var d = _cfg.Devices.FirstOrDefault(x => x.Id == uniq[i].dev);
            sb.AppendLine($"{i + 1}. {uniq[i].domain} — {(d != null ? DevName(d) : uniq[i].dev)}, {uniq[i].t:HH:mm}");
            if (Can(chat, GuestRights.Lists)) rows.Add(Row(($"✅ {i + 1}. {Cut(uniq[i].domain, 40)}", $"alw:{i}")));
        }
        if (uniq.Count == 0) sb.AppendLine("Пока ничего.");
        rows.Add(Row(("⬅️ Назад", "stats")));
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    static string Cut(string s, int n) => s.Length > n ? s[..n] + "…" : s;

    BotReply Devices()
    {
        List<NetDevice> list;
        var now = DateTime.Now;
        lock (_lock) list = _cfg.Devices.Where(d => now - d.LastSeen < TimeSpan.FromDays(7) || d.Night || d.Adult || d.OffUntil > now)
            .OrderByDescending(d => d.LastSeen).Take(20).ToList();
        var rows = list.Select(d => Row(((now - d.LastSeen < TimeSpan.FromMinutes(10) ? "🟢 " : "⚪ ") + DevName(d)
            + (d.OffUntil > now ? " ⏸" : "") + (d.Night ? " 🌙" : "") + (d.Adult ? " 🔞" : ""), "dev:" + d.Id))).ToList();
        rows.Add(Row((_cfg.NotifyNewDevices ? "🔔 Сообщать о новых: вкл" : "🔕 Сообщать о новых: выкл", "notif")));
        rows.Add(BackRow);
        return new BotReply
        {
            Text = list.Count == 0 ? "📱 Устройств пока нет. Они появятся, когда подключатся к раздаче Wi-Fi или начнут ходить через DNS роутера."
                                   : "📱 Устройства (🟢 — в сети сейчас). Нажмите, чтобы поставить на паузу или задать расписание:",
            Inline = rows,
        };
    }

    BotReply Device(NetDevice d)
    {
        var now = DateTime.Now;
        (long q, long b) st;
        lock (_lock) st = _perDevice.GetValueOrDefault(d.Id);
        var sb = new StringBuilder($"📱 {DevName(d)}\n");
        sb.AppendLine($"IP: {d.Ip}" + (IsMac(d.Id) ? $"\nMAC: {Mac(d.Id)}" : ""));
        sb.AppendLine(now - d.LastSeen < TimeSpan.FromMinutes(10) ? "🟢 В сети" : $"Был в сети: {d.LastSeen:dd.MM HH:mm}");
        sb.AppendLine($"Сегодня запросов: {st.q:N0}, заблокировано: {st.b:N0}");
        sb.AppendLine();
        sb.AppendLine(d.OffUntil > now ? (d.OffUntil == DateTime.MaxValue ? "⏸ Интернет на паузе" : $"⏸ Интернет на паузе до {d.OffUntil:dd.MM HH:mm}") : "Интернет: есть");
        sb.AppendLine(d.Night ? $"🌙 Расписание: без интернета {d.NightFrom:00}:00–{d.NightTo:00}:00" : "🌙 Расписание: нет");
        sb.AppendLine(d.Adult ? "🔞 Сайты 18+: закрыты" : "🔞 Сайты 18+: открыты");
        var id = d.Id;
        var rows = new List<List<(string, string)>>();
        if (d.OffUntil > now) rows.Add(Row(("▶️ Вернуть интернет", "don:" + id)));
        else rows.Add(Row(("⏸ 1 час", "dp1:" + id), ("⏸ До утра", "dpm:" + id), ("⏸ Совсем", "dpx:" + id)));
        rows.Add(Row(("🌙 Расписание…", "dnt:" + id), (d.Adult ? "🔞 Открыть 18+" : "🔞 Закрыть 18+", "dad:" + id)));
        rows.Add(Row(("✏️ Имя", "dren:" + id), ("🗑 Забыть", "ddel:" + id)));
        rows.Add(Row(("⬅️ К устройствам", "devs")));
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    BotReply Schedule(NetDevice d) => new()
    {
        Text = $"🌙 Когда у «{DevName(d)}» нет интернета?",
        Inline = new()
        {
            Row(("21:00–07:00", $"dns:21:7:{d.Id}"), ("22:00–07:00", $"dns:22:7:{d.Id}")),
            Row(("23:00–07:00", $"dns:23:7:{d.Id}"), ("00:00–08:00", $"dns:0:8:{d.Id}")),
            Row(("Без расписания", $"dns:off:0:{d.Id}")),
            Row(("⬅️ Назад", "dev:" + d.Id)),
        },
    };

    BotReply Pause()
    {
        var now = DateTime.Now;
        if (!_cfg.AdBlock || _cfg.PausedUntil > now)
            return new BotReply
            {
                Text = !_cfg.AdBlock ? "Блокировка рекламы выключена." : $"⏸ Блокировка на паузе до {_cfg.PausedUntil:HH:mm}.",
                Inline = new() { Row(("▶️ Включить блокировку", "pz:on")), BackRow },
            };
        return new BotReply
        {
            Text = "⏸ Выключить блокировку рекламы на время (если какой-то сайт не работает):",
            Inline = new() { Row(("10 минут", "pz:10"), ("30 минут", "pz:30")), Row(("1 час", "pz:60"), ("До утра", "pz:tm")), BackRow },
        };
    }

    BotReply DnsMenu()
    {
        var sb = new StringBuilder("🔒 Шифрование DNS\n\n");
        sb.AppendLine(_cfg.Encrypted ? "Включено: провайдер не видит, какие сайты открываются (DNS-over-HTTPS)." : "Выключено: провайдер видит, какие сайты открываются.");
        sb.AppendLine("Сейчас: " + UpstreamText());
        sb.AppendLine(_cfg.PlainFallback ? "Если шифрованный DNS недоступен: обычный DNS (интернет работает, но провайдер видит)"
                                         : "Если шифрованный DNS недоступен: не раскрывать (сайты не откроются, пока он не вернётся)");
        sb.AppendLine("\nПроверить: " + (_cfg.Provider == "cloudflare" ? "https://1.1.1.1/help — «Using DNS over HTTPS: Yes»"
            : _cfg.Provider == "quad9" ? "https://on.quad9.net — «YES, you ARE using quad9»" : "https://mullvad.net/check — «DNS: Mullvad»"));
        var rows = DohClient.Providers.Select(p => Row(((p.Id == _cfg.Provider ? "✅ " : "") + p.Name, "prov:" + p.Id))).ToList();
        rows.Add(Row((_cfg.Encrypted ? "🔓 Выключить шифрование" : "🔒 Включить шифрование", "enc")));
        rows.Add(Row((_cfg.PlainFallback ? "При сбое: обычный DNS → сменить" : "При сбое: не раскрывать → сменить", "fb")));
        rows.Add(BackRow);
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    BotReply WifiMenu(long chat)
    {
        var sb = new StringBuilder("📶 Wi-Fi\n\n");
        if (Hotspot == null) sb.AppendLine("Раздача Wi-Fi есть только на Windows.");
        else
        {
            sb.AppendLine(Hotspot.IsOn ? $"Раздача: включена · устройств {Hotspot.Clients().Count}" : "Раздача: выключена" + (_hotspotError != null ? $"\n⚠ {_hotspotError}" : ""));
            sb.AppendLine($"Имя сети: {_cfg.Ssid}");
            sb.AppendLine($"Пароль: {_cfg.WifiPassword}");
        }
        if (Wifi != null) sb.AppendLine($"\nНоутбук сам подключён к: {Wifi.Current() ?? "кабель / не Wi-Fi"}");
        var rows = new List<List<(string, string)>>();
        if (Hotspot != null)
        {
            rows.Add(Row((Hotspot.IsOn ? "⏹ Выключить раздачу" : "▶️ Включить раздачу", Hotspot.IsOn ? "hs:off" : "hs:on")));
            rows.Add(Row(("✏️ Имя сети", "ssid"), ("🔑 Пароль", "wpass")));
        }
        if (Wifi != null && IsOwner(chat)) rows.Add(Row(("📡 Сменить сеть ноутбука", "wscan")));
        rows.Add(BackRow);
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    BotReply ListsMenu()
    {
        var sb = new StringBuilder("📋 Списки блокировки\n\n");
        foreach (var s in RouterLists.Sources) sb.AppendLine($"• {s.Name}: {_lists.Counts.GetValueOrDefault(s.Id):N0}");
        sb.AppendLine($"• Рекламные сети сайтов 18+, казино, игр: {RouterLists.AdNetworks.Length} — {(_cfg.BlockAdNetworks ? "блокируются" : "не блокируются")}");
        sb.AppendLine($"  (сами сайты 18+ не блокируются)");
        sb.AppendLine($"\nВсего: {_lists.Block.Count:N0} адресов");
        sb.AppendLine($"Обновлены: {(_cfg.ListsUpdated == default ? "ещё нет" : _cfg.ListsUpdated.ToString("dd.MM HH:mm"))} · следующее: {NextUpdate():dd.MM} в 04:00");
        if (_lists.LastError != null) sb.AppendLine("⚠ " + _lists.LastError);
        sb.AppendLine($"\nВаш чёрный список: {_cfg.BlackList.Count}, белый: {_cfg.WhiteList.Count}");
        return new BotReply
        {
            Text = sb.ToString(),
            Inline = new()
            {
                Row(("🔄 Обновить сейчас", "lupd")),
                Row(("⛔ Чёрный список", "lbl"), ("✅ Белый список", "lwl")),
                Row((_cfg.BlockAdNetworks ? "Рекламные сети 18+/казино: блок ✅" : "Рекламные сети 18+/казино: не блок", "nets")),
                BackRow,
            },
        };
    }

    BotReply OwnList(bool black)
    {
        var list = black ? _cfg.BlackList : _cfg.WhiteList;
        var rows = list.Take(30).Select((s, i) => Row(("🗑 " + Cut(s, 40), (black ? "rmb:" : "rmw:") + i))).ToList();
        rows.Insert(0, Row(("➕ Добавить сайт", black ? "addb" : "addw")));
        rows.Add(Row(("⬅️ Назад", "lists")));
        return new BotReply
        {
            Text = black ? $"⛔ Чёрный список — эти сайты не открываются ни на одном устройстве ({list.Count}). Нажмите, чтобы удалить:"
                         : $"✅ Белый список — эти сайты никогда не блокируются ({list.Count}). Нажмите, чтобы удалить:",
            Inline = rows,
        };
    }

    BotReply WakeMenu(long chat)
    {
        var rows = _cfg.Computers.Select((c, i) => Row(($"💻 Включить «{c.Name}»", $"wk:{i}"))).ToList();
        if (IsOwner(chat))
        {
            rows.Add(Row(("➕ Добавить компьютер", "wkadd")));
            foreach (var (c, i) in _cfg.Computers.Select((c, i) => (c, i))) rows.Add(Row(($"🗑 {c.Name}", $"wkrm:{i}")));
        }
        rows.Add(BackRow);
        return new BotReply
        {
            Text = "💻 Включение компьютера по сети (Wake-on-LAN).\n\nКомпьютер должен быть подключён к той же сети кабелем, а в BIOS и в настройках сетевой карты включено «Wake on LAN» / «Пробуждение по сети»." +
                   (_cfg.Computers.Count == 0 ? "\n\nКомпьютеров пока нет — добавьте (нужен его MAC-адрес: на нём в командной строке «getmac»)." : ""),
            Inline = rows,
        };
    }

    static string RightsText(GuestRights r)
    {
        var l = new List<string>();
        if (r.HasFlag(GuestRights.Stats)) l.Add("статистика");
        if (r.HasFlag(GuestRights.Devices)) l.Add("устройства");
        if (r.HasFlag(GuestRights.Pause)) l.Add("пауза");
        if (r.HasFlag(GuestRights.Wifi)) l.Add("Wi-Fi");
        if (r.HasFlag(GuestRights.Lists)) l.Add("списки");
        if (r.HasFlag(GuestRights.Wake)) l.Add("включить ПК");
        return l.Count == 0 ? "только главный экран" : string.Join(", ", l);
    }

    BotReply Guests()
    {
        var sb = new StringBuilder($"👥 Владелец: {_cfg.OwnerName} (вы)\n");
        sb.AppendLine(_cfg.Guests.Count == 0 ? "Гостей нет." : "Гости:");
        foreach (var g in _cfg.Guests) sb.AppendLine($"• {g.Name}: {RightsText(g.Rights)}");
        var rows = _cfg.Guests.Select(g => Row(($"❌ Убрать {g.Name}", $"grm:{g.Chat}"))).ToList();
        rows.Insert(0, Row(("➕ Пригласить гостя", "gnew:" + (int)(GuestRights.Stats | GuestRights.Pause))));
        rows.Add(BackRow);
        return new BotReply { Text = sb.ToString(), Inline = rows };
    }

    /// <summary>Choosing what the new guest may do: each button toggles one right (the state travels in the button data).</summary>
    BotReply InvitePicker(GuestRights r)
    {
        string T(GuestRights f, string name) => (r.HasFlag(f) ? "✅ " : "⬜ ") + name;
        string D(GuestRights f) => "gnew:" + (int)(r ^ f);
        return new BotReply
        {
            Text = "Что сможет гость? Отметьте и нажмите «Создать ссылку».",
            Inline = new()
            {
                Row((T(GuestRights.Stats, "Статистика"), D(GuestRights.Stats)), (T(GuestRights.Devices, "Устройства"), D(GuestRights.Devices))),
                Row((T(GuestRights.Pause, "Пауза блокировки"), D(GuestRights.Pause)), (T(GuestRights.Wifi, "Wi-Fi"), D(GuestRights.Wifi))),
                Row((T(GuestRights.Lists, "Списки"), D(GuestRights.Lists)), (T(GuestRights.Wake, "Включить ПК"), D(GuestRights.Wake))),
                Row(("🔗 Создать ссылку", "gmk:" + (int)r)),
                Row(("⬅️ Назад", "guests")),
            },
        };
    }

    // ------------------------------------------------------------------ buttons and typed answers

    async Task<BotReply?> Button(long chat, string data)
    {
        var now = DateTime.Now;
        int c = data.IndexOf(':');
        string head = c < 0 ? data : data[..c], arg = c < 0 ? "" : data[(c + 1)..];
        NetDevice? Dev(string id) { lock (_lock) return _cfg.Devices.FirstOrDefault(x => x.Id == id); }
        BotReply DevSaved(NetDevice d) { Save(); return Device(d); }
        bool owner = IsOwner(chat);

        switch (head)
        {
            case "main": return MainScreen(chat);
            case "cancel": return MainScreen(chat);
            case "stats" when Can(chat, GuestRights.Stats): return Stats();
            case "recent" when Can(chat, GuestRights.Stats): return Recent(chat);
            case "alw" when Can(chat, GuestRights.Lists) && int.TryParse(arg, out var ai) && ai < _recentShown.Count:
            {
                var d = _recentShown[ai];
                _cfg.BlackList.Remove(d);
                if (!_cfg.WhiteList.Contains(d)) _cfg.WhiteList.Add(d);
                RebuildLists(); Save();
                Log($"Бот: {d} в белом списке");
                var r = Recent(chat);
                r.Text = $"✅ {d} добавлен в белый список.\n\n" + r.Text;
                return r;
            }
            case "devs" when Can(chat, GuestRights.Devices): return Devices();
            case "notif" when Can(chat, GuestRights.Devices): _cfg.NotifyNewDevices = !_cfg.NotifyNewDevices; Save(); return Devices();
            case "dev" when Can(chat, GuestRights.Devices): return Dev(arg) is { } d0 ? Device(d0) : Devices();
            case "don" when Can(chat, GuestRights.Devices): if (Dev(arg) is { } d1) { d1.OffUntil = default; return DevSaved(d1); } break;
            case "dp1" when Can(chat, GuestRights.Devices): if (Dev(arg) is { } d2) { d2.OffUntil = now.AddHours(1); return DevSaved(d2); } break;
            case "dpm" when Can(chat, GuestRights.Devices): if (Dev(arg) is { } d3) { d3.OffUntil = now.Date.AddDays(now.Hour < 7 ? 0 : 1).AddHours(7); return DevSaved(d3); } break;
            case "dpx" when Can(chat, GuestRights.Devices): if (Dev(arg) is { } d4) { d4.OffUntil = DateTime.MaxValue; return DevSaved(d4); } break;
            case "dad" when Can(chat, GuestRights.Devices): if (Dev(arg) is { } d5) { d5.Adult = !d5.Adult; return DevSaved(d5); } break;
            case "dnt" when Can(chat, GuestRights.Devices): if (Dev(arg) is { } d6) return Schedule(d6); break;
            case "dns" when Can(chat, GuestRights.Devices):
            {
                var p = arg.Split(':', 3);
                if (p.Length < 3 || Dev(p[2]) is not { } d7) break;
                if (p[0] == "off") d7.Night = false; else { d7.Night = true; d7.NightFrom = int.Parse(p[0]); d7.NightTo = int.Parse(p[1]); }
                return DevSaved(d7);
            }
            case "dren" when Can(chat, GuestRights.Devices):
                _waiting[chat] = "dren:" + arg;
                return Ask("✏️ Как назвать устройство? Напишите имя, например «Планшет Маши».", "dev:" + arg);
            case "ddel" when Can(chat, GuestRights.Devices):
                lock (_lock) { _cfg.Devices.RemoveAll(x => x.Id == arg); foreach (var k in _ipToDevice.Where(x => x.Value == arg).Select(x => x.Key).ToList()) _ipToDevice.Remove(k); }
                Save();
                return Devices();

            case "pause" when Can(chat, GuestRights.Pause): return Pause();
            case "pz" when Can(chat, GuestRights.Pause):
                if (arg == "on") { _cfg.AdBlock = true; _cfg.PausedUntil = default; }
                else _cfg.PausedUntil = arg == "tm" ? now.Date.AddDays(now.Hour < 7 ? 0 : 1).AddHours(7) : now.AddMinutes(int.Parse(arg));
                Save();
                Log(arg == "on" ? "Бот: блокировка включена" : $"Бот: блокировка на паузе до {_cfg.PausedUntil:HH:mm}");
                return MainScreen(chat);

            case "dnsm" when owner: return DnsMenu();
            case "prov" when owner && DohClient.Providers.Any(x => x.Id == arg): _cfg.Provider = arg; _doh.Provider = arg; _dns?.ClearCache(); Save(); return DnsMenu();
            case "enc" when owner: _cfg.Encrypted = !_cfg.Encrypted; _dns?.ClearCache(); Save(); return DnsMenu();
            case "fb" when owner: _cfg.PlainFallback = !_cfg.PlainFallback; Save(); return DnsMenu();

            case "wifi" when Can(chat, GuestRights.Wifi): return WifiMenu(chat);
            case "hs" when Can(chat, GuestRights.Wifi):
            {
                _cfg.Hotspot = arg == "on";
                Save();
                _ = Task.Run(async () =>
                {
                    if (_cfg.Hotspot) await StartHotspot(); else await StopHotspot();
                    await ShowMenu(chat, WifiMenu(chat));
                });
                return Wait(_cfg.Hotspot ? "Включаю раздачу Wi-Fi…" : "Выключаю раздачу…");
            }
            case "ssid" when Can(chat, GuestRights.Wifi):
                _waiting[chat] = "ssid";
                return Ask("✏️ Напишите новое имя сети Wi-Fi (латиницей, до 32 символов):", "wifi");
            case "wpass" when Can(chat, GuestRights.Wifi):
                _waiting[chat] = "wpass";
                return Ask("🔑 Напишите новый пароль Wi-Fi (от 8 символов). Подключённые устройства переподключатся с новым паролем.", "wifi");
            case "wscan" when owner && Wifi != null:
            {
                var list = await Wifi.ScanAsync();
                _scans[chat] = list;
                var rows = list.Take(12).Select((n, i) => Row(($"{(n.secured ? "🔒" : "🔓")} {n.ssid} · {n.signal}%", $"wnet:{i}"))).ToList();
                rows.Add(Row(("🔄 Искать снова", "wscan")));
                rows.Add(Row(("⬅️ Назад", "wifi")));
                return new BotReply
                {
                    Text = list.Count == 0 ? "Сетей не найдено." : "📡 Сети рядом. К какой подключить ноутбук?\n⚠ Если новая сеть не заработает, роутер и бот пропадут, пока ноутбук не вернётся в старую сеть (он попробует сам через минуту).",
                    Inline = rows,
                };
            }
            case "wnet" when owner && Wifi != null && _scans.TryGetValue(chat, out var sc) && int.TryParse(arg, out var ni) && ni < sc.Count:
            {
                var net = sc[ni];
                if (!net.secured) return await ConnectWifi(chat, net.ssid, "");
                _waiting[chat] = "wnet:" + net.ssid;
                return Ask($"🔑 Пароль от сети «{net.ssid}»:", "wscan");
            }

            case "lists" when Can(chat, GuestRights.Lists): return ListsMenu();
            case "lupd" when Can(chat, GuestRights.Lists):
                _ = Task.Run(async () => { await UpdateLists(); await ShowMenu(chat, ListsMenu()); });
                return Wait("🔄 Скачиваю свежие списки (1–2 минуты)…");
            case "nets" when owner: _cfg.BlockAdNetworks = !_cfg.BlockAdNetworks; _dns?.ClearCache(); Save(); return ListsMenu();
            case "lbl" when Can(chat, GuestRights.Lists): return OwnList(true);
            case "lwl" when Can(chat, GuestRights.Lists): return OwnList(false);
            case "rmb" or "rmw" when Can(chat, GuestRights.Lists) && int.TryParse(arg, out var ri):
            {
                var list = head == "rmb" ? _cfg.BlackList : _cfg.WhiteList;
                if (ri < list.Count) list.RemoveAt(ri);
                RebuildLists(); Save();
                return OwnList(head == "rmb");
            }
            case "addb" or "addw" when Can(chat, GuestRights.Lists):
                _waiting[chat] = head;
                return Ask(head == "addb" ? "⛔ Какой сайт запретить? Например: tiktok.com" : "✅ Какой сайт никогда не блокировать? Например: example.com", head == "addb" ? "lbl" : "lwl");

            case "wake" when Can(chat, GuestRights.Wake): return WakeMenu(chat);
            case "wk" when Can(chat, GuestRights.Wake) && int.TryParse(arg, out var wi) && wi < _cfg.Computers.Count:
            {
                var pc = _cfg.Computers[wi];
                var err = Wake(pc.Mac);
                Log($"Бот: включение «{pc.Name}» по сети");
                var m = WakeMenu(chat);
                m.Text = (err == null ? $"✅ Сигнал «включись» отправлен на «{pc.Name}». Компьютер включится за 10–60 секунд (если в нём включено пробуждение по сети)." : "❌ " + err) + "\n\n" + m.Text;
                return m;
            }
            case "wkadd" when owner:
                _waiting[chat] = "wkname";
                return Ask("💻 Как назвать компьютер? Например: «Мой ПК».", "wake");
            case "wkrm" when owner && int.TryParse(arg, out var wr) && wr < _cfg.Computers.Count:
                _cfg.Computers.RemoveAt(wr); Save();
                return WakeMenu(chat);

            case "guests" when owner: return Guests();
            case "gnew" when owner && int.TryParse(arg, out var gr): return InvitePicker((GuestRights)gr);
            case "gmk" when owner && int.TryParse(arg, out var gm):
            {
                var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
                _cfg.Invites.RemoveAll(i => i.ExpiresUtc < DateTime.UtcNow);
                _cfg.Invites.Add(new RouterInvite { Code = code, Rights = (GuestRights)gm, ExpiresUtc = DateTime.UtcNow.AddDays(1) });
                Save();
                var link = _bot?.Username != null ? $"https://t.me/{_bot.Username}?start=inv_{code}" : $"/start inv_{code}";
                await Extra(chat, $"Приглашение в бота роутера ({RightsText((GuestRights)gm)}). Действует сутки, одноразовое — перешлите гостю:\n\n{link}");
                return Guests();
            }
            case "grm" when owner && long.TryParse(arg, out var gc):
                _cfg.Guests.RemoveAll(g => g.Chat == gc); Save();
                return Guests();
        }
        return MainScreen(chat);
    }

    static BotReply Ask(string text, string back) => new() { Text = text, Inline = new() { Row(("✖️ Отмена", back)) } };
    static BotReply Wait(string text) => new() { Text = "⏳ " + text };

    async Task<BotReply> Typed(long chat, string waiting, string text)
    {
        switch (waiting)
        {
            case "ssid":
                if (text.Length is < 1 or > 32) { _waiting[chat] = "ssid"; return Ask("Имя должно быть от 1 до 32 символов. Ещё раз:", "wifi"); }
                _cfg.Ssid = text; Save();
                if (Hotspot?.IsOn == true) { await StopHotspot(); await StartHotspot(); }
                return WifiMenu(chat);
            case "wpass":
                if (text.Length is < 8 or > 63) { _waiting[chat] = "wpass"; return Ask("Пароль должен быть от 8 до 63 символов. Ещё раз:", "wifi"); }
                _cfg.WifiPassword = text; Save();
                if (Hotspot?.IsOn == true) { await StopHotspot(); await StartHotspot(); }
                return WifiMenu(chat);
            case "addb":
            case "addw":
            {
                var d = DomainSet.Normalize(text);
                if (d == null) { _waiting[chat] = waiting; return Ask("Не похоже на адрес сайта. Пример: tiktok.com", waiting == "addb" ? "lbl" : "lwl"); }
                var (add, other) = waiting == "addb" ? (_cfg.BlackList, _cfg.WhiteList) : (_cfg.WhiteList, _cfg.BlackList);
                other.Remove(d);
                if (!add.Contains(d)) add.Add(d);
                RebuildLists(); Save();
                return OwnList(waiting == "addb");
            }
            case "wkname":
                _waiting[chat] = "wkmac:" + (text.Length > 30 ? text[..30] : text);
                return Ask($"MAC-адрес компьютера «{text}» (вида AA:BB:CC:DD:EE:FF; на нём в командной строке: getmac):", "wake");
        }
        if (waiting.StartsWith("wkmac:"))
        {
            var hex = new string(text.Where(Uri.IsHexDigit).ToArray());
            if (hex.Length != 12) { _waiting[chat] = waiting; return Ask("Это не MAC-адрес. Нужно 12 знаков, например 3C-7C-3F-12-AB-90:", "wake"); }
            _cfg.Computers.Add(new WakeTarget { Name = waiting[6..], Mac = Mac(hex.ToLowerInvariant()) });
            Save();
            return WakeMenu(chat);
        }
        if (waiting.StartsWith("dren:"))
        {
            var d = _cfg.Devices.FirstOrDefault(x => x.Id == waiting[5..]);
            if (d == null) return Devices();
            d.Name = text.Length > 30 ? text[..30] : text;
            Save();
            return Device(d);
        }
        if (waiting.StartsWith("wnet:")) return await ConnectWifi(chat, waiting[5..], text);
        return MainScreen(chat);
    }

    async Task<BotReply> ConnectWifi(long chat, string ssid, string password)
    {
        await ShowMenu(chat, Wait($"Подключаю ноутбук к «{ssid}»…"));
        var err = await Wifi!.ConnectAsync(ssid, password);
        Log(err == null ? $"Ноутбук подключён к Wi-Fi «{ssid}»" : $"Не удалось подключиться к «{ssid}»: {err}");
        if (err == null && _cfg.Hotspot && Hotspot != null)
        {
            // the hotspot shares the connection it was started with: start it again on the new one
            await Hotspot.StopAsync();
            await StartHotspot();
        }
        var m = WifiMenu(chat);
        m.Text = (err == null ? $"✅ Ноутбук подключён к «{ssid}»." : $"❌ Не подключился к «{ssid}»: {err}") + "\n\n" + m.Text;
        return m;
    }
}
