namespace NetBond.Client;

/// <summary>
/// "This computer is the server" tab: turns an always-on PC/laptop with wired internet into the
/// NetBond server, so you don't need to rent a VPS.
/// </summary>
sealed class ServerTab : TabPage
{
    static string ConfigPath => Path.Combine(AppSettings.Dir, "server.json");

    readonly ClientOptions _o;
    readonly Action<string> _log;
    readonly ServerConfig _cfg;
    BondServer? _server;
    string? _publicIp;
    long _lastBytes, _lastT = Environment.TickCount64;

    readonly NumericUpDown _numPort = new() { Minimum = 1, Maximum = 65535, Width = 75 };
    readonly Button _btnRun = new() { Text = "▶  Включить сервер", Height = 40, Width = 190, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Label _lblStatus = new() { AutoSize = true, Padding = new Padding(8, 12, 0, 0), Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
    readonly Label _lblAddr = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    readonly Button _btnCopyAddr = new() { Text = "Копировать адрес", AutoSize = true };
    readonly CheckBox _chkAuto = new() { Text = "Включать сервер сразу при запуске программы", AutoSize = true };
    readonly CheckBox _chkWin = new() { Text = "Запускать NetBond вместе с Windows (в трее)", AutoSize = true };
    readonly Button _btnFirewall = new() { Text = "Открыть порт в брандмауэре", AutoSize = true };
    readonly Button _btnUpnp = new() { Text = "Пробросить порт на роутере", AutoSize = true };
    readonly Button _btnPower = new() { Text = "Не засыпать (питание от сети)", AutoSize = true };
    readonly Button _btnCheck = new() { Text = "Проверить IP", AutoSize = true };
    readonly ListView _lvKeys = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly Button _btnAddKey = new() { Text = "Добавить ключ", AutoSize = true };
    readonly Button _btnDelKey = new() { Text = "Удалить", AutoSize = true };
    readonly Button _btnCopyKey = new() { Text = "Копировать ключ", AutoSize = true };
    readonly ListView _lvClients = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    public bool Running => _server != null;

    public ServerTab(ClientOptions o, Action<string> log)
    {
        Text = "Сервер (этот ПК)";
        Padding = new Padding(8);
        _o = o;
        _log = log;
        try { _cfg = ServerConfig.Load(ConfigPath); }
        catch { _cfg = new ServerConfig(); }
        if (_cfg.Keys.Count == 0) { _cfg.AddKey("me"); Save(); }
        BuildLayout();

        _numPort.Value = Math.Clamp(_cfg.Port, 1, 65535);
        _chkAuto.Checked = _o.ServerAutoStart;
        try { _chkWin.Checked = WinTools.StartWithWindows; } catch { }
        RefreshKeys();
        UpdateUi();

        _btnRun.Click += (_, _) => Toggle();
        _chkAuto.CheckedChanged += (_, _) => { _o.ServerAutoStart = _chkAuto.Checked; AppSettings.Save(_o); };
        _chkWin.CheckedChanged += (_, _) => { try { WinTools.StartWithWindows = _chkWin.Checked; } catch (Exception ex) { _log(ex.Message); } };
        _btnFirewall.Click += (_, _) =>
            _log(WinTools.OpenFirewall((int)_numPort.Value) ? $"Брандмауэр: порт {_numPort.Value} открыт" : "Брандмауэр: не удалось (нужны права администратора)");
        _btnPower.Click += (_, _) =>
            _log(WinTools.SetServerPower() ? "Питание: от сети компьютер не засыпает, закрытие крышки ничего не делает" : "Питание: не удалось изменить настройки");
        _btnUpnp.Click += async (_, _) => await Upnp();
        _btnCheck.Click += async (_, _) => await CheckIp();
        _btnCopyAddr.Click += (_, _) => { if (_publicIp != null) Clipboard.SetText($"{_publicIp}:{_numPort.Value}"); };
        _btnAddKey.Click += (_, _) => AddKey();
        _btnDelKey.Click += (_, _) => DelKey();
        _btnCopyKey.Click += (_, _) => { if (_lvKeys.SelectedItems.Count > 0) Clipboard.SetText(((KeyEntry)_lvKeys.SelectedItems[0].Tag!).Key); };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        Controls.Add(root);

        var hint = new Label
        {
            AutoSize = true, MaximumSize = new Size(820, 0), Padding = new Padding(0, 0, 0, 6),
            Text = "Включите это на компьютере, который стоит на хорошем проводном интернете и работает постоянно " +
                   "(например, старый ноутбук у родителей). Тогда он будет «сборщиком» для ваших телефонов вместо платного сервера.",
        };
        root.Controls.Add(hint);

        var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        top.Controls.AddRange(new Control[] { Lbl("Порт:"), _numPort, _btnRun, _lblStatus });
        root.Controls.Add(top);

        var setup = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var addr = new FlowLayoutPanel { AutoSize = true };
        addr.Controls.AddRange(new Control[] { _lblAddr, _btnCopyAddr, _btnCheck });
        var btns = new FlowLayoutPanel { AutoSize = true };
        btns.Controls.AddRange(new Control[] { _btnFirewall, _btnUpnp, _btnPower });
        setup.Controls.AddRange(new Control[] { addr, btns, _chkAuto, _chkWin });
        root.Controls.Add(setup);

        var gKeys = new GroupBox { Text = "Ключи доступа (у кого есть ключ — тот может пользоваться)", Dock = DockStyle.Fill, Padding = new Padding(6) };
        _lvKeys.Columns.Add("Кому", 160);
        _lvKeys.Columns.Add("Ключ", 330);
        var kb = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        kb.Controls.AddRange(new Control[] { _btnAddKey, _btnCopyKey, _btnDelKey });
        gKeys.Controls.Add(_lvKeys);
        gKeys.Controls.Add(kb);
        root.Controls.Add(gKeys);

        var gCl = new GroupBox { Text = "Кто сейчас подключён", Dock = DockStyle.Fill, Padding = new Padding(6) };
        _lvClients.Columns.Add("Кто", 160);
        _lvClients.Columns.Add("Каналов", 80);
        _lvClients.Columns.Add("Соединений", 95);
        _lvClients.Columns.Add("Откуда", 400);
        gCl.Controls.Add(_lvClients);
        root.Controls.Add(gCl);
    }

    static Label Lbl(string t) => new() { Text = t, AutoSize = true, Padding = new Padding(0, 12, 0, 0) };

    void Save()
    {
        try { _cfg.Save(ConfigPath); } catch (Exception ex) { _log("Не удалось сохранить настройки сервера: " + ex.Message); }
    }

    public void AutoStartIfNeeded()
    {
        if (_o.ServerAutoStart && !Running) Toggle();
    }

    void Toggle()
    {
        if (_server != null)
        {
            _server.Dispose();
            _server = null;
            WinTools.KeepAwake(false);
        }
        else
        {
            _cfg.Port = (int)_numPort.Value;
            Save();
            try
            {
                var s = new BondServer(_cfg, _log);
                s.Start();
                _server = s;
                WinTools.KeepAwake(true);
                _ = CheckIp();
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), $"Не удалось включить сервер: {ex.Message}\n\nВозможно, порт {_cfg.Port} занят — выберите другой.", "NetBond");
            }
        }
        UpdateUi();
    }

    void UpdateUi()
    {
        _btnRun.Text = Running ? "■  Выключить сервер" : "▶  Включить сервер";
        _numPort.Enabled = !Running;
        _lblStatus.Text = Running ? "Сервер работает" : "Сервер выключен";
        _lblStatus.ForeColor = Running ? Color.FromArgb(0, 120, 60) : SystemColors.GrayText;
        _lblAddr.Text = "Адрес для подключения: " + (_publicIp != null ? $"{_publicIp}:{_numPort.Value}" : "нажмите «Проверить IP»");
        _btnCopyAddr.Enabled = _publicIp != null;
    }

    async Task CheckIp()
    {
        _publicIp = await PortTools.GetPublicIpAsync();
        UpdateUi();
        if (_publicIp == null) _log("Не удалось узнать внешний IP (нет интернета?)");
        else _log($"Внешний IP этого компьютера: {_publicIp}. Его и ключ вводите в NetBond на ПК с телефонами.");
    }

    async Task Upnp()
    {
        _btnUpnp.Enabled = false;
        _log("Прошу роутер пробросить порт…");
        var r = await PortTools.ForwardPortAsync((int)_numPort.Value);
        _log(r.Message);
        if (r.RouterExternalIp != null && PortTools.IsGrey(r.RouterExternalIp))
            _log($"⚠ Роутер получает от провайдера «серый» адрес {r.RouterExternalIp}: из интернета к нему не подключиться. " +
                 "Попросите у провайдера «белый IP» (часто бесплатно или ~100 ₽/мес).");
        else if (r.RouterExternalIp != null && _publicIp != null && r.RouterExternalIp != _publicIp)
            _log($"⚠ Адрес роутера ({r.RouterExternalIp}) не совпадает с внешним ({_publicIp}) — скорее всего у провайдера «серый» IP.");
        _btnUpnp.Enabled = true;
    }

    void AddKey()
    {
        var name = Prompt("Для кого ключ? (например: Вася)");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (_cfg.Keys.Any(k => k.Name == name)) { MessageBox.Show(FindForm(), "Ключ с таким именем уже есть", "NetBond"); return; }
        var k = _cfg.AddKey(name);
        Save();
        _server?.UpdateKeys();
        RefreshKeys();
        Clipboard.SetText(k.Key);
        _log($"Ключ для «{name}» создан и скопирован: {k.Key}");
    }

    void DelKey()
    {
        if (_lvKeys.SelectedItems.Count == 0) return;
        var k = (KeyEntry)_lvKeys.SelectedItems[0].Tag!;
        if (MessageBox.Show(FindForm(), $"Удалить ключ «{k.Name}»? Тот, у кого он есть, сразу отключится.", "NetBond",
                MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        _cfg.Keys.Remove(k);
        Save();
        _server?.UpdateKeys();
        RefreshKeys();
        _log($"Ключ «{k.Name}» удалён");
    }

    void RefreshKeys()
    {
        _lvKeys.Items.Clear();
        foreach (var k in _cfg.Keys) _lvKeys.Items.Add(new ListViewItem(new[] { k.Name, k.Key }) { Tag = k });
    }

    void Tick()
    {
        _lvClients.BeginUpdate();
        _lvClients.Items.Clear();
        if (_server != null)
            foreach (var c in _server.Clients())
                _lvClients.Items.Add(new ListViewItem(new[] { c.KeyName, c.Links.ToString(), c.Streams.ToString(),
                    string.Join(", ", c.LinkNames.Select(n => n.Split(':')[0]).Distinct()) }));
        _lvClients.EndUpdate();
        if (_server != null)
        {
            long now = Environment.TickCount64, bytes = _server.Traffic.Rx + _server.Traffic.Tx;
            double mbps = (bytes - _lastBytes) * 8 / 1e6 / Math.Max(0.001, (now - _lastT) / 1000.0);
            _lastBytes = bytes; _lastT = now;
            _lblStatus.Text = $"Сервер работает · {mbps:F1} Мбит/с";
        }
    }

    string? Prompt(string text)
    {
        using var f = new Form { Text = "NetBond", Width = 380, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Font };
        var l = new Label { Text = text, Left = 10, Top = 10, AutoSize = true };
        var t = new TextBox { Left = 10, Top = 35, Width = 340 };
        var ok = new Button { Text = "OK", Left = 270, Top = 68, Width = 80, DialogResult = DialogResult.OK };
        f.Controls.AddRange(new Control[] { l, t, ok });
        f.AcceptButton = ok;
        return f.ShowDialog(FindForm()) == DialogResult.OK ? t.Text : null;
    }

    public void StopServer()
    {
        _server?.Dispose();
        _server = null;
        WinTools.KeepAwake(false);
    }
}
