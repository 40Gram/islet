using System.Net;
using System.Text;

namespace NetBond;

// Pages of the router's settings web page (see WebAdmin for the HTTPS part).
public sealed partial class RouterHost
{
    const string Css = """
        :root{color-scheme:light dark;--bg:light-dark(#f4f5f7,#16181c);--card:light-dark(#fff,#20232a);--line:light-dark(#e3e5e8,#30343c);
        --ink:light-dark(#17191c,#eceef1);--mute:light-dark(#646a73,#9aa0a8);--acc:light-dark(#0b63ce,#5aa9ff);--ok:light-dark(#137a3a,#62d38b);--bad:light-dark(#b42318,#ff8a80)}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.45 "Segoe UI",system-ui,sans-serif}
        header{padding:18px 16px 6px;max-width:960px;margin:auto;display:flex;align-items:center;gap:12px}
        h1{font-size:22px;margin:0;flex:1}h2{font-size:17px;margin:0 0 10px}
        main{max-width:960px;margin:auto;padding:8px 16px 40px;display:grid;gap:14px}
        section{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:14px 16px}
        .row{display:flex;flex-wrap:wrap;gap:8px;align-items:center}.mute{color:var(--mute);font-size:13px}
        .ok{color:var(--ok);font-weight:600}.bad{color:var(--bad);font-weight:600}
        input,select,textarea{font:inherit;color:inherit;background:var(--bg);border:1px solid var(--line);border-radius:6px;padding:8px 10px;min-height:40px}
        textarea{width:100%;min-height:110px}
        button{font:inherit;border:1px solid var(--line);background:var(--card);color:var(--ink);border-radius:6px;padding:8px 14px;min-height:40px;cursor:pointer}
        button.p{background:var(--acc);border-color:var(--acc);color:#fff;font-weight:600}
        table{width:100%;border-collapse:collapse;font-size:14px}td,th{padding:7px 6px;border-bottom:1px solid var(--line);text-align:left;vertical-align:middle}
        th{color:var(--mute);font-weight:500}form.i{display:inline}.row label{display:inline-flex;align-items:center;gap:6px}input[type=checkbox]{min-height:0;width:18px;height:18px}.msg{background:var(--acc);color:#fff;padding:10px 14px;border-radius:8px}
        .big{font-size:26px;font-weight:700}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:10px}
        @media(max-width:640px){.hide{display:none}}
        """;

    static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    static string Page(string title, string body) =>
        $"<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
        $"<title>{H(title)}</title><style>{Css}</style></head><body>{body}</body></html>";

    public string WebLogin(string? error)
    {
        string inner = _cfg.WebPasswordHash.Length == 0
            ? "<p>Пароль для этой страницы ещё не задан. Задайте его в программе NetBond на компьютере-роутере: вкладка «Роутер» → «Пароль веб-страницы».</p>"
            : "<form method=\"post\" action=\"/login\"><h2>Вход</h2><div class=\"row\"><input type=\"password\" name=\"password\" placeholder=\"Пароль\" autofocus required>" +
              "<button class=\"p\">Войти</button></div>" + (error != null ? $"<p class=\"bad\">{H(error)}</p>" : "") + "</form>";
        return Page("Роутер NetBond", "<header><h1>Роутер NetBond</h1></header><main><section>" + inner + "</section></main>");
    }

    public string WebPage(string? message)
    {
        var now = DateTime.Now;
        var sb = new StringBuilder();
        sb.Append("<header><h1>Роутер NetBond</h1><a href=\"/\">Обновить</a> · <a href=\"/logout\">Выйти</a></header><main>");
        if (!string.IsNullOrEmpty(message)) sb.Append($"<div class=\"msg\">{H(message)}</div>");

        // overview
        string block = _dns == null ? $"<span class=\"bad\">не работает</span> <span class=\"mute\">{H(_dnsError)}</span>"
            : !_cfg.AdBlock ? "<span class=\"bad\">выключена</span>"
            : _cfg.PausedUntil > now ? $"<span class=\"bad\">пауза до {_cfg.PausedUntil:HH:mm}</span>" : "<span class=\"ok\">работает</span>";
        sb.Append($"""
            <section id="main"><div class="grid">
            <div><div class="mute">Запросов сегодня</div><div class="big">{_q:N0}</div></div>
            <div><div class="mute">Заблокировано</div><div class="big">{_b:N0}{(_q > 0 ? $" <span class=\"mute\">({_b * 100 / _q}%)</span>" : "")}</div></div>
            <div><div class="mute">Блокировка рекламы</div><div>{block}</div></div>
            <div><div class="mute">DNS</div><div>{H(UpstreamText())}</div></div>
            </div><div class="row" style="margin-top:12px">
            """);
        if (!_cfg.AdBlock || _cfg.PausedUntil > now) sb.Append(Btn("/act", "a", "resume", "▶ Включить блокировку", true));
        else sb.Append(Btn("/act", "a", "p10", "⏸ Пауза 10 мин") + Btn("/act", "a", "p60", "⏸ Пауза 1 час") + Btn("/act", "a", "off", "Выключить"));
        sb.Append("</div></section>");

        // Wi-Fi
        sb.Append("<section id=\"wifi\"><h2>Wi-Fi раздача</h2>");
        sb.Append(Hotspot == null ? "<p class=\"mute\">Раздача Wi-Fi есть только на Windows.</p>"
            : $"<p>{(Hotspot.IsOn ? $"<span class=\"ok\">Раздаётся</span> · устройств: {Hotspot.Clients().Count}" : "<span class=\"bad\">Не раздаётся</span>")} {(_hotspotError != null ? $"<span class=\"bad\">{H(_hotspotError)}</span>" : "")}</p>");
        sb.Append($"""
            <form method="post" action="/wifi" class="row"><label><input type="checkbox" name="on" {(_cfg.Hotspot ? "checked" : "")}> Раздавать</label>
            <input name="ssid" value="{H(_cfg.Ssid)}" maxlength="32" placeholder="Имя сети" title="Имя сети" required>
            <input name="pass" value="{H(_cfg.WifiPassword)}" minlength="8" maxlength="63" placeholder="Пароль" required>
            <button class="p">Сохранить</button></form>
            {(Wifi != null ? $"<p class=\"mute\">Ноутбук подключён к: {H(Wifi.Current() ?? "кабель / не Wi-Fi")}. Сменить его сеть можно в боте.</p>" : "")}
            </section>
            """);

        // DNS
        sb.Append("<section id=\"dns\"><h2>Шифрование DNS</h2><form method=\"post\" action=\"/dns\" class=\"row\">");
        sb.Append($"<label><input type=\"checkbox\" name=\"enc\" {(_cfg.Encrypted ? "checked" : "")}> Шифровать (DNS-over-HTTPS)</label><select name=\"prov\">");
        foreach (var p in DohClient.Providers) sb.Append($"<option value=\"{p.Id}\" {(p.Id == _cfg.Provider ? "selected" : "")}>{H(p.Name)}</option>");
        sb.Append($"</select><label><input type=\"checkbox\" name=\"fb\" {(_cfg.PlainFallback ? "checked" : "")}> При сбое — обычный DNS</label>");
        sb.Append($"<label><input type=\"checkbox\" name=\"nets\" {(_cfg.BlockAdNetworks ? "checked" : "")}> Блокировать рекламные сети сайтов 18+, казино, игр</label>");
        sb.Append("<button class=\"p\">Сохранить</button></form>");
        sb.Append("<p class=\"mute\">Проверка: Cloudflare — https://1.1.1.1/help, Quad9 — https://on.quad9.net, Mullvad — https://mullvad.net/check</p></section>");

        // devices
        sb.Append("<section id=\"dev\"><h2>Устройства</h2><table><tr><th>Имя</th><th class=\"hide\">IP</th><th class=\"hide\">MAC</th><th>В сети</th><th>Запросы</th><th>Интернет</th><th></th></tr>");
        List<NetDevice> devs;
        lock (_lock) devs = _cfg.Devices.Where(d => now - d.LastSeen < TimeSpan.FromDays(7) || d.Night || d.Adult || d.OffUntil > now).OrderByDescending(d => d.LastSeen).Take(50).ToList();
        foreach (var d in devs)
        {
            (long q, long b) st;
            lock (_lock) st = _perDevice.GetValueOrDefault(d.Id);
            var state = d.OffUntil > now ? (d.OffUntil == DateTime.MaxValue ? "пауза" : $"пауза до {d.OffUntil:HH:mm}") : d.Night ? $"нет {d.NightFrom:00}–{d.NightTo:00}" : "есть";
            sb.Append($"<tr><td>{H(DevName(d))}{(d.Adult ? " 🔞" : "")}</td><td class=\"hide\">{H(d.Ip)}</td><td class=\"hide\">{H(Mac(d.Id))}</td>" +
                      $"<td>{(now - d.LastSeen < TimeSpan.FromMinutes(10) ? "<span class=\"ok\">сейчас</span>" : d.LastSeen.ToString("dd.MM HH:mm"))}</td><td>{st.q:N0} / {st.b:N0}</td><td>{state}</td><td>");
            sb.Append($"<form class=\"i\" method=\"post\" action=\"/dev\"><input type=\"hidden\" name=\"id\" value=\"{H(d.Id)}\"><select name=\"a\">" +
                      "<option value=\"\">Действие…</option><option value=\"p1\">Пауза 1 час</option><option value=\"pm\">Пауза до утра</option><option value=\"px\">Пауза совсем</option>" +
                      "<option value=\"on\">Вернуть интернет</option><option value=\"n22\">Расписание 22–07</option><option value=\"n23\">Расписание 23–07</option>" +
                      "<option value=\"noff\">Без расписания</option><option value=\"adult\">18+ закрыть/открыть</option><option value=\"forget\">Забыть</option></select> " +
                      $"<input name=\"name\" value=\"{H(d.Name)}\" placeholder=\"Имя\" style=\"width:130px\"> <button>OK</button></form></td></tr>");
        }
        if (devs.Count == 0) sb.Append("<tr><td colspan=\"7\" class=\"mute\">Устройств пока нет</td></tr>");
        sb.Append($"</table><form method=\"post\" action=\"/notif\" class=\"row\" style=\"margin-top:8px\"><label><input type=\"checkbox\" name=\"on\" {(_cfg.NotifyNewDevices ? "checked" : "")}> Сообщать в бот о новых устройствах</label><button>Сохранить</button></form></section>");

        // lists
        sb.Append("<section id=\"lists\"><h2>Списки</h2><p>");
        foreach (var s in RouterLists.Sources) sb.Append($"{H(s.Name)}: {_lists.Counts.GetValueOrDefault(s.Id):N0}<br>");
        sb.Append($"Всего блокируется: <b>{_lists.Block.Count:N0}</b> · обновлены {(_cfg.ListsUpdated == default ? "ещё нет" : _cfg.ListsUpdated.ToString("dd.MM HH:mm"))} · следующее {NextUpdate():dd.MM} в 04:00</p>");
        if (_lists.LastError != null) sb.Append($"<p class=\"bad\">{H(_lists.LastError)}</p>");
        sb.Append(Btn("/lupd", "a", "1", "🔄 Обновить сейчас"));
        sb.Append($"""
            <form method="post" action="/lists"><div class="grid" style="margin-top:10px">
            <label>⛔ Чёрный список (по одному сайту в строке)<textarea name="black">{H(string.Join("\n", _cfg.BlackList))}</textarea></label>
            <label>✅ Белый список<textarea name="white">{H(string.Join("\n", _cfg.WhiteList))}</textarea></label></div>
            <button class="p">Сохранить списки</button></form></section>
            """);

        // top domains
        List<KeyValuePair<string, int>> tb;
        lock (_lock) tb = _topBlocked.OrderByDescending(x => x.Value).Take(15).ToList();
        if (tb.Count > 0)
        {
            sb.Append("<section><h2>Чаще всего заблокировано сегодня</h2><table>");
            foreach (var t in tb) sb.Append($"<tr><td>{H(t.Key)}</td><td>{t.Value}</td><td><form class=\"i\" method=\"post\" action=\"/allow\"><input type=\"hidden\" name=\"d\" value=\"{H(t.Key)}\"><button>Разрешить</button></form></td></tr>");
            sb.Append("</table></section>");
        }

        // wake-on-LAN
        sb.Append("<section id=\"wake\"><h2>Включить компьютер по сети</h2><div class=\"row\">");
        for (int i = 0; i < _cfg.Computers.Count; i++)
            sb.Append($"<form class=\"i\" method=\"post\" action=\"/wake\"><input type=\"hidden\" name=\"i\" value=\"{i}\"><button class=\"p\">💻 {H(_cfg.Computers[i].Name)}</button></form>" +
                      $"<form class=\"i\" method=\"post\" action=\"/wakerm\"><input type=\"hidden\" name=\"i\" value=\"{i}\"><button title=\"Удалить\">✕</button></form>");
        sb.Append("""
            </div><form method="post" action="/wakeadd" class="row" style="margin-top:10px">
            <input name="name" placeholder="Имя, например «Мой ПК»" required><input name="mac" placeholder="MAC: AA:BB:CC:DD:EE:FF" required><button>Добавить</button></form>
            <p class="mute">В BIOS и в настройках сетевой карты нужно включить «Wake on LAN». MAC: на том компьютере команда getmac.</p></section></main>
            """);
        return Page("Роутер NetBond", sb.ToString());
    }

    static string Btn(string action, string name, string value, string label, bool primary = false) =>
        $"<form class=\"i\" method=\"post\" action=\"{action}\"><input type=\"hidden\" name=\"{name}\" value=\"{H(value)}\"><button{(primary ? " class=\"p\"" : "")}>{H(label)}</button></form> ";

    public async Task<string?> WebAction(string path, Dictionary<string, string> f)
    {
        var now = DateTime.Now;
        string F(string k) => f.GetValueOrDefault(k, "").Trim();
        switch (path)
        {
            case "/act":
                switch (F("a"))
                {
                    case "resume": _cfg.AdBlock = true; _cfg.PausedUntil = default; break;
                    case "p10": _cfg.PausedUntil = now.AddMinutes(10); break;
                    case "p60": _cfg.PausedUntil = now.AddHours(1); break;
                    case "off": _cfg.AdBlock = false; break;
                }
                Save();
                return "Готово";
            case "/wifi":
            {
                var n = Clone();
                n.Hotspot = f.ContainsKey("on");
                if (F("ssid").Length is >= 1 and <= 32) n.Ssid = F("ssid");
                if (F("pass").Length is >= 8 and <= 63) n.WifiPassword = F("pass");
                else return "Пароль Wi-Fi — от 8 до 63 символов";
                await Apply(n);
                return n.Hotspot ? "Wi-Fi сохранён, раздача перезапускается" : "Раздача выключена";
            }
            case "/dns":
                _cfg.Encrypted = f.ContainsKey("enc");
                if (DohClient.Providers.Any(p => p.Id == F("prov"))) { _cfg.Provider = F("prov"); _doh.Provider = _cfg.Provider; }
                _cfg.PlainFallback = f.ContainsKey("fb");
                _cfg.BlockAdNetworks = f.ContainsKey("nets");
                _dns?.ClearCache();
                Save();
                return "DNS сохранён";
            case "/dev":
            {
                NetDevice? d;
                lock (_lock) d = _cfg.Devices.FirstOrDefault(x => x.Id == F("id"));
                if (d == null) return "Устройство не найдено";
                if (F("name") != d.Name) d.Name = F("name").Length > 30 ? F("name")[..30] : F("name");
                switch (F("a"))
                {
                    case "p1": d.OffUntil = now.AddHours(1); break;
                    case "pm": d.OffUntil = now.Date.AddDays(now.Hour < 7 ? 0 : 1).AddHours(7); break;
                    case "px": d.OffUntil = DateTime.MaxValue; break;
                    case "on": d.OffUntil = default; break;
                    case "n22": d.Night = true; d.NightFrom = 22; d.NightTo = 7; break;
                    case "n23": d.Night = true; d.NightFrom = 23; d.NightTo = 7; break;
                    case "noff": d.Night = false; break;
                    case "adult": d.Adult = !d.Adult; break;
                    case "forget": lock (_lock) _cfg.Devices.Remove(d); break;
                }
                Save();
                return "Сохранено: " + DevName(d);
            }
            case "/notif": _cfg.NotifyNewDevices = f.ContainsKey("on"); Save(); return "Сохранено";
            case "/lupd": _ = Task.Run(UpdateLists); return "Списки обновляются (1–2 минуты), обновите страницу позже";
            case "/lists":
            {
                List<string> Parse(string s) => s.Split('\n').Select(x => DomainSet.Normalize(x)).Where(x => x != null).Select(x => x!).Distinct().ToList();
                _cfg.BlackList = Parse(F("black"));
                _cfg.WhiteList = Parse(F("white")).Where(x => !_cfg.BlackList.Contains(x)).ToList();
                RebuildLists(); Save();
                return $"Списки сохранены: чёрный {_cfg.BlackList.Count}, белый {_cfg.WhiteList.Count}";
            }
            case "/allow":
            {
                var d = DomainSet.Normalize(F("d"));
                if (d == null) return null;
                _cfg.BlackList.Remove(d);
                if (!_cfg.WhiteList.Contains(d)) _cfg.WhiteList.Add(d);
                RebuildLists(); Save();
                return d + " — в белом списке";
            }
            case "/wake":
                if (int.TryParse(F("i"), out var wi) && wi < _cfg.Computers.Count)
                    return Wake(_cfg.Computers[wi].Mac) ?? $"Сигнал отправлен: «{_cfg.Computers[wi].Name}» включится за 10–60 секунд";
                return null;
            case "/wakeadd":
            {
                var hex = new string(F("mac").Where(Uri.IsHexDigit).ToArray());
                if (hex.Length != 12) return "MAC-адрес должен быть из 12 знаков, например 3C-7C-3F-12-AB-90";
                _cfg.Computers.Add(new WakeTarget { Name = F("name").Length > 0 ? F("name") : "Компьютер", Mac = Mac(hex.ToLowerInvariant()) });
                Save();
                return "Компьютер добавлен";
            }
            case "/wakerm":
                if (int.TryParse(F("i"), out var wr) && wr < _cfg.Computers.Count) { _cfg.Computers.RemoveAt(wr); Save(); }
                return "Удалено";
        }
        return null;
    }

    RouterConfig Clone() => System.Text.Json.JsonSerializer.Deserialize<RouterConfig>(System.Text.Json.JsonSerializer.Serialize(_cfg))!;
}
