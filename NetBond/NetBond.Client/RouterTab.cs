using System.Diagnostics;
using System.Text.Json;

namespace NetBond.Client;

/// <summary>
/// "Home router" tab: its own on/off (independent from the server), Wi-Fi hotspot name and password, encrypted DNS,
/// its own Telegram bot and the settings page password. The tab only edits router.json and shows router-status.json.
/// </summary>
sealed class RouterTab : TabPage
{
    readonly Action<string> _log;
    RouterConfig _cfg = new();
    RouterStatus? _status;
    string? _lastLogLine;

    readonly Button _btnSetup = new() { Text = "📶 Включить роутер", AutoSize = true, Padding = new Padding(10, 6, 10, 6), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Button _btnRemove = new() { Text = "Выключить роутер", AutoSize = true, Padding = new Padding(8, 6, 8, 6) };
    readonly Label _lblStatus = new() { AutoSize = true, Padding = new Padding(8, 12, 0, 0), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Label _lblInfo = new() { AutoSize = true, MaximumSize = new Size(860, 0), Padding = new Padding(0, 4, 0, 4) };

    readonly CheckBox _chkHotspot = new() { Text = "Раздавать Wi-Fi", AutoSize = true, Padding = new Padding(0, 6, 8, 0) };
    readonly TextBox _txtSsid = new() { Width = 170, MaxLength = 32, PlaceholderText = "имя сети" };
    readonly TextBox _txtPass = new() { Width = 170, MaxLength = 63, PlaceholderText = "пароль (от 8 знаков)" };
    readonly Button _btnWifi = new() { Text = "Сохранить", AutoSize = true };

    readonly ComboBox _cmbDns = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly CheckBox _chkNets = new() { Text = "Блокировать рекламные сети сайтов 18+, казино, игр", AutoSize = true, Padding = new Padding(8, 6, 0, 0) };
    readonly Button _btnDns = new() { Text = "Сохранить", AutoSize = true };
    readonly Button _btnLists = new() { Text = "🔄 Обновить списки сейчас", AutoSize = true };

    readonly TextBox _txtToken = new() { Width = 360, UseSystemPasswordChar = true, PlaceholderText = "токен ОТДЕЛЬНОГО бота от @BotFather" };
    readonly Button _btnSaveToken = new() { Text = "Сохранить", AutoSize = true };
    readonly LinkLabel _lnkHowto = new() { Text = "Как создать бота", AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    readonly Label _lblPair = new() { AutoSize = true, MaximumSize = new Size(840, 0), Padding = new Padding(0, 6, 0, 4), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Button _btnQr = new() { Text = "📱 QR-код для телефона", AutoSize = true };
    readonly Button _btnResetBot = new() { Text = "Сбросить доступ к боту", AutoSize = true };

    readonly TextBox _txtWebPass = new() { Width = 200, UseSystemPasswordChar = true, PlaceholderText = "новый пароль" };
    readonly Button _btnWebPass = new() { Text = "Задать пароль", AutoSize = true };
    readonly LinkLabel _lnkWeb = new() { AutoSize = true, Padding = new Padding(6, 6, 0, 0) };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };

    bool Running => _status != null && DateTime.UtcNow - _status.Time.ToUniversalTime() < TimeSpan.FromSeconds(15);

    public RouterTab(Action<string> log)
    {
        Text = "Роутер (Wi-Fi)";
        Padding = new Padding(8);
        AutoScroll = true;
        _log = log;
        foreach (var p in DohClient.Providers) _cmbDns.Items.Add("🔒 Шифровать: " + p.Name);
        _cmbDns.Items.Add("Не шифровать (обычный DNS)");
        BuildLayout();
        LoadConfig();
        _chkHotspot.Checked = _cfg.Hotspot;
        _txtSsid.Text = _cfg.Ssid;
        _txtPass.Text = _cfg.WifiPassword;
        _txtToken.Text = _cfg.BotToken;
        _chkNets.Checked = _cfg.BlockAdNetworks;
        int pi = Array.FindIndex(DohClient.Providers, p => p.Id == _cfg.Provider);
        _cmbDns.SelectedIndex = !_cfg.Encrypted ? DohClient.Providers.Length : Math.Max(0, pi);

        _btnSetup.Click += async (_, _) => await RunElevated($"--setup-router \"{Environment.UserDomainName}\\{Environment.UserName}\"");
        _btnRemove.Click += async (_, _) =>
        {
            if (MessageBox.Show(FindForm(), "Выключить роутер?\n\nРаздача Wi-Fi и блокировка рекламы выключатся, роутер уберётся из автозапуска. " +
                    "Настройки, бот и списки сохранятся. Сервер (если включён) продолжит работать.", "NetBond", MessageBoxButtons.YesNo) == DialogResult.Yes)
                await RunElevated("--remove-router");
        };
        _btnWifi.Click += (_, _) =>
        {
            var ssid = _txtSsid.Text.Trim();
            if (ssid.Length is 0 or > 32) { MessageBox.Show(FindForm(), "Имя сети — от 1 до 32 символов.", "NetBond"); return; }
            if (_txtPass.Text.Length is < 8 or > 63) { MessageBox.Show(FindForm(), "Пароль Wi-Fi — от 8 до 63 символов.", "NetBond"); return; }
            Edit(c => { c.Hotspot = _chkHotspot.Checked; c.Ssid = ssid; c.WifiPassword = _txtPass.Text; });
            _log(_chkHotspot.Checked ? $"Wi-Fi «{ssid}» сохранён — роутер перезапустит раздачу" : "Раздача Wi-Fi выключена");
        };
        _btnDns.Click += (_, _) =>
        {
            int i = _cmbDns.SelectedIndex;
            Edit(c =>
            {
                c.Encrypted = i < DohClient.Providers.Length;
                if (c.Encrypted) c.Provider = DohClient.Providers[i].Id;
                c.BlockAdNetworks = _chkNets.Checked;
            });
            _log("DNS: " + _cmbDns.Text);
        };
        _btnLists.Click += (_, _) => { Edit(c => c.UpdateListsNow = true); _log("Списки обновляются (1–2 минуты)…"); };
        _btnSaveToken.Click += (_, _) =>
        {
            var t = _txtToken.Text.Trim();
            LoadConfig();
            if (t.Length > 0 && ServerConfig.Load(ServerService.ConfigPath).TelegramToken == t)
            {
                MessageBox.Show(FindForm(), "Это токен бота СЕРВЕРА. У роутера должен быть свой, отдельный бот — создайте ещё одного в @BotFather.", "NetBond");
                return;
            }
            Edit(c => c.BotToken = t);
            _log("Токен бота роутера сохранён");
        };
        _lnkHowto.Click += (_, _) => MessageBox.Show(FindForm(),
            "У роутера свой бот (не тот, что у сервера):\n\n1. В Telegram откройте @BotFather → /newbot\n2. Придумайте имя, например «Мой роутер», и адрес …bot\n" +
            "3. Вставьте сюда токен (123456:ABC…) и нажмите «Сохранить»\n4. Нажмите «QR-код» и наведите камеру телефона — бот станет вашим.\n\n" +
            "Гостей (жену, детей) приглашайте в боте: «👥 Гости» — и выбирайте, что им можно.", "Бот роутера");
        _btnQr.Click += (_, _) => ShowQr();
        _btnResetBot.Click += (_, _) =>
        {
            if (MessageBox.Show(FindForm(), "Сбросить доступ к боту роутера?\n\nВладелец и гости потеряют доступ, приглашения сгорят. Появится новый код.", "NetBond", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Edit(c =>
            {
                c.OwnerChat = 0; c.OwnerName = ""; c.Guests.Clear(); c.Invites.Clear();
                c.PairCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString();
            });
            _log("Доступ к боту роутера сброшен. Новый код — на этой вкладке.");
        };
        _btnWebPass.Click += (_, _) =>
        {
            if (_txtWebPass.Text.Length < 6) { MessageBox.Show(FindForm(), "Пароль — от 6 символов.", "NetBond"); return; }
            var h = RouterConfig.HashPassword(_txtWebPass.Text);
            Edit(c => c.WebPasswordHash = h);
            _txtWebPass.Clear();
            _log("Пароль страницы настроек роутера задан");
        };
        _lnkWeb.LinkClicked += (_, _) => { if (_status?.WebUrl != null) try { Process.Start(new ProcessStartInfo(_status.WebUrl) { UseShellExecute = true }); } catch { } };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
    }

    void BuildLayout()
    {
        var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        Controls.Add(root);
        FlowLayoutPanel Row(params Control[] cs)
        {
            var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            r.Controls.AddRange(cs);
            return r;
        }
        Label Title(string t) => new() { Text = t, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(0, 12, 0, 2) };
        Label Lbl(string t) => new() { Text = t, AutoSize = true, Padding = new Padding(0, 7, 0, 0) };

        root.Controls.AddRange(new Control[]
        {
            new Label
            {
                AutoSize = true, MaximumSize = new Size(860, 0),
                Text = "Ноутбук как домашний роутер: раздаёт Wi-Fi, режет рекламу и трекеры для всех устройств, шифрует DNS, " +
                       "ставит детей на паузу по расписанию, включает ПК по сети. Работает сам при включении компьютера. " +
                       "Это отдельная функция: можно включить только роутер, только сервер или оба вместе.",
            },
            Row(_btnSetup, _btnRemove, _lblStatus),
            _lblInfo,
            Title("Wi-Fi раздача"),
            Row(_chkHotspot, Lbl("Имя:"), _txtSsid, Lbl("Пароль:"), _txtPass, _btnWifi),
            Title("Блокировка и шифрование DNS"),
            Row(_cmbDns, _chkNets, _btnDns),
            Row(_btnLists),
            Title("Telegram-бот роутера (отдельный от бота сервера)"),
            Row(_txtToken, _btnSaveToken, _lnkHowto),
            Row(_lblPair),
            Row(_btnQr, _btnResetBot),
            Title("Страница настроек в браузере (для любого устройства дома)"),
            Row(Lbl("Пароль:"), _txtWebPass, _btnWebPass, _lnkWeb),
        });
    }

    void LoadConfig()
    {
        try { _cfg = RouterConfig.Load(RouterService.ConfigPath); } catch { }
        if (_cfg.PairCode.Length == 0) _cfg.PairCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString();
        if (_cfg.WifiPassword.Length < 8) _cfg.WifiPassword = RouterHost.NewWifiPassword();
    }

    /// <summary>Re-reads the file (the router and its bot change it too), applies one change, saves: the router picks it up in ~3 s.</summary>
    void Edit(Action<RouterConfig> change)
    {
        LoadConfig();
        change(_cfg);
        try
        {
            Directory.CreateDirectory(ServerService.Dir);
            _cfg.Save(RouterService.ConfigPath);
        }
        catch (Exception ex) { _log("Не удалось сохранить настройки роутера: " + ex.Message + " (нажмите «Включить роутер» — он даст права на папку)"); }
        Tick();
    }

    async Task RunElevated(string args)
    {
        if (!File.Exists(RouterService.ConfigPath)) Edit(_ => { }); // first time: the defaults go to the file before setup
        _btnSetup.Enabled = _btnRemove.Enabled = false;
        _log("Нужно разрешение администратора — подтвердите в окне Windows…");
        try { File.Delete(RouterService.SetupLog); } catch { }
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas" });
            if (p != null) await p.WaitForExitAsync();
            if (File.Exists(RouterService.SetupLog))
                foreach (var line in File.ReadAllLines(RouterService.SetupLog)) _log(line);
        }
        catch { _log("Отменено (нет прав администратора)"); }
        _btnSetup.Enabled = _btnRemove.Enabled = true;
        await Task.Delay(3000);
        Tick();
    }

    void Tick()
    {
        try { _status = File.Exists(RouterService.StatusPath) ? JsonSerializer.Deserialize<RouterStatus>(File.ReadAllText(RouterService.StatusPath)) : null; }
        catch { }
        try { if (File.Exists(RouterService.ConfigPath)) _cfg = RouterConfig.Load(RouterService.ConfigPath); } catch { }

        bool run = Running;
        _lblStatus.Text = run ? "🟢 Роутер работает" : "⚪ Роутер выключен";
        _lblStatus.ForeColor = run ? Color.FromArgb(0, 120, 60) : SystemColors.GrayText;
        _btnSetup.Text = run ? "📶 Применить заново" : "📶 Включить роутер";
        _btnRemove.Visible = run || ServerService.TaskExistsCached(RouterService.TaskName);

        if (run)
        {
            var s = _status!;
            var lines = new List<string>
            {
                s.HotspotOn ? $"📶 Wi-Fi «{_cfg.Ssid}» раздаётся · устройств: {s.Clients}" : "📶 Wi-Fi не раздаётся" + (s.HotspotError != null ? " — " + s.HotspotError : ""),
                s.DnsOn ? $"🚫 Блокировка: работает · сегодня {s.BlockedToday:N0} из {s.QueriesToday:N0} запросов · в списках {s.ListDomains:N0} адресов"
                        : "🚫 Блокировка не работает: " + (s.DnsError ?? "?"),
                "🔒 DNS: " + s.DnsUpstream,
            };
            if (!s.HotspotOn && s.DnsOn && LanIpHint() is { } ip)
                lines.Add($"Чтобы блокировка работала для домашнего роутера (не раздачи): в его настройках укажите DNS {ip}");
            _lblInfo.Text = string.Join(Environment.NewLine, lines);
            int start = _lastLogLine == null ? Math.Max(0, s.Log.Count - 5) : s.Log.LastIndexOf(_lastLogLine) + 1;
            for (int i = start; i < s.Log.Count; i++) _log("[роутер] " + s.Log[i]);
            if (s.Log.Count > 0) _lastLogLine = s.Log[^1];
        }
        else _lblInfo.Text = "Нажмите «Включить роутер» — Windows один раз спросит разрешение администратора.";

        bool hasToken = _cfg.BotToken.Length > 0, paired = _cfg.OwnerChat != 0;
        _lblPair.Text = !hasToken ? ""
            : paired ? $"✔ Бот привязан: {_cfg.OwnerName}" + (_cfg.Guests.Count > 0 ? $", гостей: {_cfg.Guests.Count}" : "") + ". Гостей приглашайте в боте: «👥 Гости»"
            : !run ? "Включите роутер — после этого здесь появится код для бота"
            : $"Код для бота: {_cfg.PairCode}  — отправьте его боту или отсканируйте QR телефоном";
        _lblPair.ForeColor = paired ? Color.FromArgb(0, 120, 60) : Color.FromArgb(160, 60, 0);
        _btnQr.Visible = hasToken && !paired && run;
        _btnResetBot.Visible = hasToken && (paired || _cfg.Guests.Count > 0);
        _lnkWeb.Text = run && _status!.WebUrl != null ? (_cfg.WebPasswordHash.Length > 0 ? "Открыть: " + _status.WebUrl : "Сначала задайте пароль: " + _status.WebUrl) : "";
    }

    static string? LanIpHint()
    {
        try
        {
            using var s = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
            s.Connect("1.1.1.1", 53);
            return ((System.Net.IPEndPoint)s.LocalEndPoint!).Address.ToString();
        }
        catch { return null; }
    }

    void ShowQr()
    {
        var bot = _status?.BotName;
        if (bot == null)
        {
            MessageBox.Show(FindForm(), $"Роутер ещё не связался с Telegram (проверьте токен и интернет).\n\nМожно открыть бота вручную и отправить ему код: {_cfg.PairCode}", "NetBond");
            return;
        }
        var link = $"https://t.me/{bot}?start={_cfg.PairCode}";
        byte[] png;
        using (var gen = new QRCoder.QRCodeGenerator())
        using (var data = gen.CreateQrCode(link, QRCoder.QRCodeGenerator.ECCLevel.M))
            png = new QRCoder.PngByteQRCode(data).GetGraphic(10);
        using var ms = new MemoryStream(png);
        using var img = Image.FromStream(ms);
        using var f = new Form
        {
            Text = "Привязать бота роутера", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Font,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
        };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(12), WrapContents = false };
        flow.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(420, 0), Text = $"Наведите камеру телефона на QR-код → откроется бот @{bot} → нажмите «Старт». Бот станет вашим." });
        int side = (int)(320 * DeviceDpi / 96f);
        flow.Controls.Add(new PictureBox { Image = img, SizeMode = PictureBoxSizeMode.Zoom, Width = side, Height = side });
        flow.Controls.Add(new Label { AutoSize = true, Text = $"Или отправьте боту код: {_cfg.PairCode}" });
        f.Controls.Add(flow);
        f.ShowDialog(FindForm());
    }
}
