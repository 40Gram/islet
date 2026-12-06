using System.Diagnostics;
using System.Text.Json;

namespace NetBond.Client;

/// <summary>
/// "This PC is the server" tab. One button installs the autonomous server (runs at boot without
/// login, never sleeps, port opened, router forwarded); keys and the Telegram bot are managed here
/// or from Telegram. The tab itself only edits the config file and shows the server's status file.
/// </summary>
sealed class ServerTab : TabPage
{
    readonly Action<string> _log;
    ServerConfig _cfg = new();
    ServerStatus? _status;
    string? _lastLogLine;

    readonly NumericUpDown _numPort = new() { Minimum = 1, Maximum = 65535, Width = 90 };
    readonly Button _btnSetup = new() { Text = "⚡ Сделать этот ПК сервером", AutoSize = true, Padding = new Padding(10, 6, 10, 6), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Button _btnRemove = new() { Text = "Выключить сервер", AutoSize = true, Padding = new Padding(8, 6, 8, 6) };
    readonly Label _lblStatus = new() { AutoSize = true, Padding = new Padding(8, 12, 0, 0), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Label _lblInfo = new() { AutoSize = true, MaximumSize = new Size(840, 0), Padding = new Padding(0, 4, 0, 4) };
    readonly Button _btnCopyAddr = new() { Text = "Копировать адрес", AutoSize = true };
    readonly Button _btnExport = new() { Text = "💾 Сохранить настройки в файл", AutoSize = true };
    readonly Button _btnImport = new() { Text = "📂 Загрузить настройки из файла", AutoSize = true };

    readonly TextBox _txtToken = new() { Width = 360, UseSystemPasswordChar = true, PlaceholderText = "токен от @BotFather" };
    readonly Button _btnSaveToken = new() { Text = "Сохранить", AutoSize = true };
    readonly Label _lblPair = new() { AutoSize = true, MaximumSize = new Size(820, 0), Padding = new Padding(0, 6, 0, 4), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Button _btnQr = new() { Text = "📱 QR-код для телефона", AutoSize = true };
    readonly Button _btnResetBot = new() { Text = "Сбросить доступ к боту", AutoSize = true };
    string? _botUsername;
    string _botUsernameFor = "";
    readonly TextBox _txtCloud = new() { Width = 360, ReadOnly = true };
    readonly Button _btnCloud = new() { Text = "Выбрать папку…", AutoSize = true };
    readonly LinkLabel _lnkHowto = new() { Text = "Как создать бота", AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

    readonly ListView _lvKeys = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly Button _btnAddKey = new() { Text = "Добавить ключ", AutoSize = true };
    readonly Button _btnCopyKey = new() { Text = "Копировать для друга", AutoSize = true };
    readonly Button _btnDelKey = new() { Text = "Удалить", AutoSize = true };
    readonly ListView _lvClients = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };

    bool Running => _status != null && DateTime.UtcNow - _status.Time < TimeSpan.FromSeconds(15);
    public bool IsRunning => Running;

    public ServerTab(Action<string> log)
    {
        Text = "Сервер (этот ПК)";
        Padding = new Padding(8);
        _log = log;
        BuildLayout();
        LoadConfig();
        _numPort.Value = Math.Clamp(_cfg.Port, 1, 65535);
        _txtToken.Text = _cfg.TelegramToken;
        _txtCloud.Text = _cfg.CloudDir.Length > 0 ? _cfg.CloudDir : Path.Combine(ServerService.Dir, "cloud");

        _btnSetup.Click += async (_, _) => await RunElevated($"--setup-server {(int)_numPort.Value} \"{Environment.UserDomainName}\\{Environment.UserName}\"");
        _btnRemove.Click += async (_, _) =>
        {
            if (MessageBox.Show(FindForm(), "Выключить сервер?\n\nОн уберётся из автозапуска, а сон, крышка, зарядка батареи, брандмауэр и проброс портов вернутся как были до сервера. Ключи и бот сохранятся.", "NetBond", MessageBoxButtons.YesNo) == DialogResult.Yes)
                await RunElevated("--remove-server");
        };
        _btnCopyAddr.Click += (_, _) => { if (_status?.PublicIp != null) Clipboard.SetText($"{_status.PublicIp}:{_status.Port}"); };
        _btnSaveToken.Click += (_, _) => { LoadConfig(); _cfg.TelegramToken = _txtToken.Text.Trim(); SaveConfig(); _log("Токен бота сохранён"); };
        _lnkHowto.Click += (_, _) => MessageBox.Show(FindForm(),
            "1. В Telegram откройте @BotFather и отправьте /newbot\n2. Придумайте имя и адрес бота (…bot)\n" +
            "3. BotFather пришлёт токен вида 123456:ABC… — вставьте его сюда и нажмите «Сохранить»\n" +
            "4. Откройте своего бота и отправьте ему команду, которая написана ниже (/start КОД)\n\n" +
            "Готово: управлять сервером сможете только вы. Друзей приглашайте в боте кнопкой «👥 Доступ к боту».\n\n" +
            "Облако: отправьте боту фото или видео — они сохранятся в папку облака на этом компьютере (у каждого своя папка).", "Telegram-бот");
        _btnCloud.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Куда сохранять фото и видео (лучше на большой диск, например D:)", UseDescriptionForTitle = true };
            if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
            LoadConfig();
            _cfg.CloudDir = Path.Combine(d.SelectedPath, "NetBond облако");
            SaveConfig();
            _txtCloud.Text = _cfg.CloudDir;
            _log("Папка облака: " + _cfg.CloudDir + " (уже сохранённые фото остались в старой папке)");
        };
        _btnQr.Click += (_, _) => ShowQr();
        _btnResetBot.Click += (_, _) =>
        {
            if (MessageBox.Show(FindForm(), "Сбросить доступ к боту?\n\nВсе (и вы, и друзья) перестанут управлять ботом, старые приглашения сгорят. " +
                "Появится новый код — отправьте его боту со своего телефона. Фото в облаке останутся.", "NetBond", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            LoadConfig();
            _cfg.BotUsers.Clear();
            _cfg.TelegramOwners.Clear();
            _cfg.Invites.Clear();
            _cfg.PairCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString();
            SaveConfig();
            _log("Доступ к боту сброшен. Новый код — ниже на этой вкладке.");
            Tick();
        };
        _btnExport.Click += (_, _) => Export();
        _btnImport.Click += (_, _) => Import();
        _btnAddKey.Click += (_, _) => AddKey();
        _btnCopyKey.Click += (_, _) => CopyForFriend();
        _btnDelKey.Click += (_, _) => DelKey();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
    }

    void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var hint = new Label
        {
            AutoSize = true, MaximumSize = new Size(840, 0), Padding = new Padding(0, 0, 0, 4),
            Text = "Для компьютера, который стоит на домашнем интернете (кабель или Wi-Fi) и работает постоянно. " +
                   "Одна кнопка — и он сам запускается при включении (даже без входа в Windows), не засыпает, " +
                   "открывает порт и пробрасывает его на роутере. Управлять можно отсюда или из Telegram.",
        };
        root.Controls.Add(hint, 0, 0);
        root.SetColumnSpan(hint, 2);

        var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        top.Controls.AddRange(new Control[] { Lbl("Порт:"), _numPort, _btnSetup, _btnRemove, _lblStatus });
        var info = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var row = new FlowLayoutPanel { AutoSize = true };
        row.Controls.AddRange(new Control[] { _btnCopyAddr, _btnExport, _btnImport });
        info.Controls.AddRange(new Control[] { top, _lblInfo, row });
        root.Controls.Add(info, 0, 1);
        root.SetColumnSpan(info, 2);

        // Telegram + cloud: rows that each size themselves (a GroupBox around wrapping rows cut them off on scaled screens)
        var gTg = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 6, 0, 6) };
        var tgTitle = new Label { Text = "Telegram-бот (управление издалека)", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(0, 4, 0, 2) };
        FlowLayoutPanel Row(params Control[] cs)
        {
            var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            r.Controls.AddRange(cs);
            return r;
        }
        gTg.Controls.AddRange(new Control[]
        {
            tgTitle,
            Row(_txtToken, _btnSaveToken, _lnkHowto),
            Row(_lblPair),
            Row(_btnQr, _btnResetBot),
            Row(new Label { Text = "Облако для фото — папка:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, _txtCloud, _btnCloud),
        });
        root.Controls.Add(gTg, 0, 2);
        root.SetColumnSpan(gTg, 2);

        var gKeys = new GroupBox { Text = "Ключи (кому разрешено пользоваться)", Dock = DockStyle.Fill, Padding = new Padding(6) };
        _lvKeys.Columns.Add("Кому", 120);
        _lvKeys.Columns.Add("Ключ", 260);
        var kb = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        kb.Controls.AddRange(new Control[] { _btnAddKey, _btnCopyKey, _btnDelKey });
        gKeys.Controls.Add(_lvKeys);
        gKeys.Controls.Add(kb);
        root.Controls.Add(gKeys, 0, 3);

        var gCl = new GroupBox { Text = "Кто подключён", Dock = DockStyle.Fill, Padding = new Padding(6) };
        _lvClients.Columns.Add("Кто", 120);
        _lvClients.Columns.Add("Каналов", 80);
        _lvClients.Columns.Add("Соединений", 110);
        gCl.Controls.Add(_lvClients);
        Dpi.FillLastColumn(_lvKeys);
        Dpi.FillLastColumn(_lvClients);
        root.Controls.Add(gCl, 1, 3);
    }

    static Label Lbl(string t) => new() { Text = t, AutoSize = true, Padding = new Padding(0, 13, 0, 0) };

    void LoadConfig()
    {
        try { _cfg = ServerConfig.Load(ServerService.ConfigPath); }
        catch { return; }
        bool changed = false;
        if (_cfg.Keys.Count == 0) { _cfg.AddKey("me"); changed = true; }
        if (string.IsNullOrEmpty(_cfg.PairCode))
        {
            _cfg.PairCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString();
            changed = true;
        }
        if (!File.Exists(ServerService.ConfigPath)) _cfg.Upnp = true;
        if (changed && File.Exists(ServerService.ConfigPath)) SaveConfig(); // don't create files on PCs that never use the server
        RefreshKeys();
    }

    void SaveConfig()
    {
        try { _cfg.Save(ServerService.ConfigPath); }
        catch (Exception ex) { _log("Не удалось сохранить настройки сервера: " + ex.Message); }
    }

    async Task RunElevated(string args)
    {
        _cfg.Port = (int)_numPort.Value;
        SaveConfig();
        _btnSetup.Enabled = _btnRemove.Enabled = false;
        _log("Нужно разрешение администратора — подтвердите в окне Windows…");
        try { File.Delete(ServerService.SetupLog); } catch { }
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas" });
            if (p != null) await p.WaitForExitAsync();
            if (File.Exists(ServerService.SetupLog))
                foreach (var line in File.ReadAllLines(ServerService.SetupLog)) _log(line);
        }
        catch { _log("Отменено (нет прав администратора)"); }
        _btnSetup.Enabled = _btnRemove.Enabled = true;
        await Task.Delay(3000);
        Tick();
    }

    void Tick()
    {
        try
        {
            _status = File.Exists(ServerService.StatusPath)
                ? JsonSerializer.Deserialize<ServerStatus>(File.ReadAllText(ServerService.StatusPath))
                : null;
        }
        catch { /* being rewritten right now */ }

        bool run = Running;
        _lblStatus.Text = run ? $"🟢 Работает · {_status!.Mbps:F1} Мбит/с" : "⚪ Сервер выключен";
        _lblStatus.ForeColor = run ? Color.FromArgb(0, 120, 60) : SystemColors.GrayText;
        _btnSetup.Text = run ? "⚡ Применить настройки заново" : "⚡ Сделать этот ПК сервером";
        _btnRemove.Visible = run || File.Exists(ServerService.ExePath);
        _numPort.Enabled = true;
        _btnCopyAddr.Enabled = run && _status!.PublicIp != null;

        if (run)
        {
            var s = _status!;
            var lines = new List<string> { "Адрес для друзей: " + (s.PublicIp != null ? $"{s.PublicIp}   порт {s.Port}" : "определяется…") };
            if (s.GreyIp) lines.Add("⚠ У провайдера «серый» IP — из интернета к серверу не подключиться. Попросите у провайдера «белый IP».");
            if (s.UpnpResult != null) lines.Add("Роутер: " + s.UpnpResult);
            if (s.Platform != null) lines.Add(s.Platform);
            lines.Add(s.TelegramOn ? "Telegram-бот: включён" : "Telegram-бот: не настроен");
            lines.Add(s.DnsOn ? $"Блокировщик рекламы: работает. Чтобы включить для всего дома — в роутере укажите DNS: {s.LanIp}" : "Блокировщик рекламы: не работает (смотрите журнал)");
            if (s.Vpn != null) lines.Add("VPN: " + s.Vpn);
            if (s.InternetDown) lines.Add("⚠ Домашний интернет сейчас не работает");
            _lblInfo.Text = string.Join(Environment.NewLine, lines);

            _lvClients.BeginUpdate();
            _lvClients.Items.Clear();
            foreach (var c in s.Clients) _lvClients.Items.Add(new ListViewItem(new[] { c.KeyName, c.Links.ToString(), c.Streams.ToString() }));
            _lvClients.EndUpdate();

            // show new server log lines in the window's log
            int start = _lastLogLine == null ? Math.Max(0, s.Log.Count - 5) : s.Log.LastIndexOf(_lastLogLine) + 1;
            for (int i = start; i < s.Log.Count; i++) _log("[сервер] " + s.Log[i]);
            if (s.Log.Count > 0) _lastLogLine = s.Log[^1];
        }
        else
        {
            _lblInfo.Text = "Нажмите кнопку выше — Windows один раз спросит разрешение администратора.";
            _lvClients.Items.Clear();
        }

        // the server may have changed keys (Telegram /add, /del) or owners
        try
        {
            var fresh = ServerConfig.Load(ServerService.ConfigPath);
            if (string.Join("|", fresh.Keys.Select(k => k.Name + k.Key)) != string.Join("|", _cfg.Keys.Select(k => k.Name + k.Key))
                || fresh.BotUsers.Count != _cfg.BotUsers.Count)
            {
                _cfg = fresh;
                RefreshKeys();
            }
        }
        catch { }
        bool hasToken = _cfg.TelegramToken.Length > 0, paired = _cfg.BotUsers.Any(u => u.Full);
        _lblPair.Text = !hasToken ? ""
            : paired ? $"✔ Бот привязан, пользователей: {_cfg.BotUsers.Count}. Друзей приглашайте в боте: «👥 Доступ к боту»"
            : $"Код для бота: {_cfg.PairCode}  — отправьте его боту или отсканируйте QR телефоном";
        _lblPair.ForeColor = paired ? Color.FromArgb(0, 120, 60) : Color.FromArgb(160, 60, 0);
        _btnQr.Visible = hasToken && !paired;
        _btnResetBot.Visible = hasToken && _cfg.BotUsers.Count > 0;
        if (hasToken && _botUsernameFor != _cfg.TelegramToken) _ = FetchBotName(_cfg.TelegramToken);
    }

    /// <summary>The bot's @name (for the t.me link), asked from Telegram with the token.</summary>
    async Task FetchBotName(string token)
    {
        _botUsernameFor = token;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var doc = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"https://api.telegram.org/bot{token}/getMe"));
            _botUsername = doc.RootElement.GetProperty("result").GetProperty("username").GetString();
        }
        catch
        {
            _botUsername = null;
            _log("Telegram: токен не подошёл или нет интернета — проверьте токен бота");
        }
    }

    void ShowQr()
    {
        if (_botUsername == null)
        {
            MessageBox.Show(FindForm(), $"Не удалось узнать имя бота (проверьте токен и интернет).\n\nОткройте бота в Telegram и отправьте ему код: {_cfg.PairCode}", "NetBond");
            return;
        }
        var link = $"https://t.me/{_botUsername}?start={_cfg.PairCode}";
        byte[] png;
        using (var gen = new QRCoder.QRCodeGenerator())
        using (var data = gen.CreateQrCode(link, QRCoder.QRCodeGenerator.ECCLevel.M))
            png = new QRCoder.PngByteQRCode(data).GetGraphic(10);
        using var ms = new MemoryStream(png);
        using var img = Image.FromStream(ms);
        using var f = new Form
        {
            Text = "Привязать бота к телефону", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Font,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
        };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(12), WrapContents = false };
        flow.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(420, 0), Text = "Наведите камеру телефона на QR-код → откроется ваш бот в Telegram → нажмите «Старт». Готово, бот ваш." });
        int side = (int)(320 * DeviceDpi / 96f);
        flow.Controls.Add(new PictureBox { Image = img, SizeMode = PictureBoxSizeMode.Zoom, Width = side, Height = side });
        var ll = new LinkLabel { AutoSize = true, Text = link };
        ll.LinkClicked += (_, _) => { try { Clipboard.SetText(link); ll.Text = "Ссылка скопирована"; } catch { } };
        flow.Controls.Add(ll);
        flow.Controls.Add(new Label { AutoSize = true, Text = $"Или отправьте боту код: {_cfg.PairCode}" });
        f.Controls.Add(flow);
        f.ShowDialog(FindForm());
        Tick();
    }

    /// <summary>Save keys, bot token and owners to a file — to move the server to another computer.</summary>
    void Export()
    {
        LoadConfig();
        using var d = new SaveFileDialog { FileName = "NetBond-сервер.json", Filter = "Настройки NetBond (*.json)|*.json" };
        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            _cfg.Port = (int)_numPort.Value;
            _cfg.Save(d.FileName);
            _log("Настройки сервера сохранены: " + d.FileName);
            MessageBox.Show(FindForm(),
                "Сохранено. Перенесите файл на другой компьютер (флешка, Telegram «Избранное») и нажмите там «Загрузить настройки из файла».\n\n" +
                "⚠ В файле ключи друзей и токен бота — не отправляйте его посторонним.\n" +
                "Не забудьте выключить сервер здесь, прежде чем включать там.", "NetBond");
        }
        catch (Exception ex) { MessageBox.Show(FindForm(), "Не удалось сохранить: " + ex.Message, "NetBond"); }
    }

    void Import()
    {
        using var d = new OpenFileDialog { Filter = "Настройки NetBond (*.json)|*.json|Все файлы|*.*" };
        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
        ServerConfig n;
        try
        {
            n = ServerConfig.Load(d.FileName);
            if (n.Keys.Count == 0 && n.TelegramToken.Length == 0) throw new InvalidDataException("в файле нет ключей");
        }
        catch (Exception ex) { MessageBox.Show(FindForm(), "Это не файл настроек NetBond: " + ex.Message, "NetBond"); return; }
        if (MessageBox.Show(FindForm(),
                $"Загрузить настройки? Ключей: {n.Keys.Count}, бот: {(n.TelegramToken.Length > 0 ? "есть" : "нет")}, порт: {n.Port}.\n" +
                "Текущие ключи на этом компьютере будут заменены.", "NetBond", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        int oldPort = _cfg.Port;
        _cfg = n;
        SaveConfig();
        RefreshKeys();
        _numPort.Value = Math.Clamp(n.Port, 1, 65535);
        _txtToken.Text = n.TelegramToken;
        _log($"Настройки загружены: ключей {n.Keys.Count}, порт {n.Port}");
        if (Running && n.Port != oldPort) _log("Порт изменился — нажмите «Применить настройки заново».");
        else if (!Running) _log("Теперь нажмите «Сделать этот ПК сервером».");
    }

    void RefreshKeys()
    {
        _lvKeys.Items.Clear();
        foreach (var k in _cfg.Keys) _lvKeys.Items.Add(new ListViewItem(new[] { k.Name, k.Key }) { Tag = k });
    }

    void AddKey()
    {
        var name = Prompt("Для кого ключ? (например: Вася)");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        LoadConfig();
        if (_cfg.Keys.Any(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { MessageBox.Show(FindForm(), "Ключ с таким именем уже есть", "NetBond"); return; }
        var k = _cfg.AddKey(name);
        SaveConfig();
        RefreshKeys();
        _log($"Ключ для «{name}» создан");
        CopyText(k);
    }

    void CopyForFriend()
    {
        if (_lvKeys.SelectedItems.Count == 0) { MessageBox.Show(FindForm(), "Выберите ключ в списке", "NetBond"); return; }
        CopyText((KeyEntry)_lvKeys.SelectedItems[0].Tag!);
    }

    void CopyText(KeyEntry k)
    {
        var text = $"NetBond → режим «Через свой сервер»\nСервер: {_status?.PublicIp ?? "?"}\nПорт: {(int)_numPort.Value}\nКлюч: {k.Key}";
        Clipboard.SetText(text);
        _log($"Скопировано для «{k.Name}» — вставьте другу в мессенджер");
    }

    void DelKey()
    {
        if (_lvKeys.SelectedItems.Count == 0) return;
        var k = (KeyEntry)_lvKeys.SelectedItems[0].Tag!;
        if (MessageBox.Show(FindForm(), $"Удалить ключ «{k.Name}»? Этот человек сразу отключится.", "NetBond", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        LoadConfig();
        _cfg.Keys.RemoveAll(x => x.Name == k.Name);
        SaveConfig();
        RefreshKeys();
        _log($"Ключ «{k.Name}» удалён");
    }

    string? Prompt(string text)
    {
        using var f = new Form { Text = "NetBond", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Font };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(10), WrapContents = false };
        var l = new Label { Text = text, AutoSize = true };
        var t = new TextBox { Width = 340 };
        var ok = new Button { Text = "OK", AutoSize = true, Padding = new Padding(16, 2, 16, 2), DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right };
        flow.Controls.AddRange(new Control[] { l, t, ok });
        f.Controls.Add(flow);
        Dpi.Apply(f, f.DeviceDpi / 96f);
        f.AcceptButton = ok;
        return f.ShowDialog(FindForm()) == DialogResult.OK ? t.Text : null;
    }
}
