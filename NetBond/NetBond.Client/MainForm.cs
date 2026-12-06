using System.Diagnostics;
using System.Net;

namespace NetBond.Client;

sealed class MainForm : Form
{
    readonly ClientOptions _o = AppSettings.Load();
    readonly ClientEngine _engine;

    readonly RadioButton _rbBalance = new() { Text = "Без сервера — соединения распределяются по телефонам (просто подключите и нажмите «Запустить»)", AutoSize = true };
    readonly RadioButton _rbServer = new() { Text = "Через свой сервер (VPS) — настоящее сложение скорости, даже для одного файла или видео", AutoSize = true };
    readonly TextBox _txtServer = new() { Width = 220, PlaceholderText = "IP или адрес сервера" };
    readonly NumericUpDown _numServerPort = new() { Minimum = 1, Maximum = 65535, Width = 85 };
    readonly TextBox _txtKey = new() { Width = 300, UseSystemPasswordChar = true, PlaceholderText = "XXXXX-XXXXX-XXXXX-XXXXX-XXXXX" };
    readonly CheckBox _chkShowKey = new() { Text = "показать", AutoSize = true };
    readonly FlowLayoutPanel _serverRow = new() { AutoSize = true, WrapContents = true, Dock = DockStyle.Top };

    readonly ListView _lv = new()
    {
        View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Fill,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, MultiSelect = false,
    };
    readonly CheckBox _chkAuto = new() { Text = "Сразу использовать любой подключённый телефон", AutoSize = true };
    readonly Button _btnRefresh = new() { Text = "Обновить список", AutoSize = true };

    readonly NumericUpDown _numProxy = new() { Minimum = 1024, Maximum = 65535, Width = 85 };
    readonly NumericUpDown _numLinks = new() { Minimum = 1, Maximum = 8, Width = 55 };
    readonly CheckBox _chkSys = new() { Text = "Включить как системный прокси Windows (браузеры и большинство программ)", AutoSize = true };
    readonly CheckBox _chkLan = new() { Text = "Раздавать другим устройствам в сети", AutoSize = true };

    readonly Button _btnStart = new() { Text = "▶  Запустить", AutoSize = true, MinimumSize = new Size(170, 0), Padding = new Padding(10, 6, 10, 6), Font = new Font("Segoe UI", 11f, FontStyle.Bold) };
    readonly Button _btnTest = new() { Text = "Тест скорости", AutoSize = true, Padding = new Padding(10, 9, 10, 9), Enabled = false };
    readonly Label _lblTotal = new() { AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold), Padding = new Padding(10, 10, 0, 0) };
    readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };

    readonly NotifyIcon _tray = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    bool _updatingList;
    CancellationTokenSource? _testCts;
    readonly ServerTab _serverTab;
    readonly RouterTab _routerTab;
    bool _startHidden;

    public MainForm(bool startHidden = false)
    {
        _startHidden = startHidden;
        Text = "NetBond — объединение интернета с телефонов";
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(900, 760);
        MinimumSize = new Size(720, 560);
        StartPosition = FormStartPosition.CenterScreen;
        try { using var s = typeof(MainForm).Assembly.GetManifestResourceStream("icon.ico"); if (s != null) Icon = new Icon(s); } catch { }

        _engine = new ClientEngine(_o);
        _engine.Log += s => BeginInvokeSafe(() => AddLog(s));
        _serverTab = new ServerTab(s => BeginInvokeSafe(() => AddLog(s)));
        _routerTab = new RouterTab(s => BeginInvokeSafe(() => AddLog(s)));
        BuildLayout();
        Dpi.FillLastColumn(_lv);
        Dpi.Apply(this, DeviceDpi / 96f);
        // the window in real pixels, but never bigger than the screen
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        float k = DeviceDpi / 96f;
        ClientSize = new Size(Math.Min((int)(900 * k), wa.Width * 95 / 100), Math.Min((int)(760 * k), wa.Height * 92 / 100));
        MinimumSize = new Size(Math.Min(MinimumSize.Width, wa.Width), Math.Min(MinimumSize.Height, wa.Height));
        DpiChanged += (_, e) => Dpi.Apply(this, (float)e.DeviceDpiNew / e.DeviceDpiOld);
        LoadOptions();

        _rbBalance.CheckedChanged += (_, _) => UpdateModeUi();
        _chkShowKey.CheckedChanged += (_, _) => _txtKey.UseSystemPasswordChar = !_chkShowKey.Checked;
        _chkAuto.CheckedChanged += (_, _) => { _o.AutoPhones = _chkAuto.Checked; RefreshList(true); };
        _btnRefresh.Click += (_, _) => RefreshList(true);
        _lv.ItemChecked += OnItemChecked;
        _btnStart.Click += (_, _) => ToggleRun();
        _btnTest.Click += async (_, _) => await SpeedTest();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        _tray.Icon = Icon ?? SystemIcons.Application;
        _tray.Text = "NetBond";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowFromTray();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть", null, (_, _) => ShowFromTray());
        menu.Items.Add("Запустить / Остановить", null, (_, _) => ToggleRun());
        menu.Items.Add("Выход", null, (_, _) => Close());
        _tray.ContextMenuStrip = menu;
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) { Hide(); _tray.ShowBalloonTip(1500, "NetBond", _engine.Running ? "Работает в фоне" : "Свёрнут в трей", ToolTipIcon.Info); } };

        RefreshList(true);
        AddLog("Подключите телефоны кабелем USB и включите на них «USB-модем» (Android: Настройки → Точка доступа → USB-модем; iPhone: Режим модема + iTunes).");
    }

    void BuildLayout()
    {
        var outer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(8) };
        outer.RowStyles.Add(new RowStyle(SizeType.Percent, 72));
        outer.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
        Controls.Add(outer);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var pageClient = new TabPage("Объединение (телефоны)") { Padding = new Padding(6) };
        tabs.TabPages.Add(pageClient);
        tabs.TabPages.Add(_serverTab);
        tabs.TabPages.Add(_routerTab);
        outer.Controls.Add(tabs);
        outer.Controls.Add(_log);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        pageClient.Controls.Add(root);

        // mode
        var gMode = new GroupBox { Text = "Режим", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        var modeFlow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Top, WrapContents = false };
        modeFlow.Controls.Add(_rbBalance);
        modeFlow.Controls.Add(_rbServer);
        _serverRow.Controls.AddRange(new Control[]
        {
            Lbl("Сервер:"), _txtServer, Lbl("Порт:"), _numServerPort, Lbl("Ключ:"), _txtKey, _chkShowKey,
        });
        modeFlow.Controls.Add(_serverRow);
        gMode.Controls.Add(modeFlow);
        root.Controls.Add(gMode);

        // adapters
        var gIf = new GroupBox { Text = "Подключения (отметьте, какие объединять)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        _lv.Columns.Add("Подключение", 230);
        _lv.Columns.Add("Тип", 110);
        _lv.Columns.Add("IP", 115);
        _lv.Columns.Add("↓ Мбит/с", 90, HorizontalAlignment.Right);
        _lv.Columns.Add("↑ Мбит/с", 90, HorizontalAlignment.Right);
        _lv.Columns.Add("Состояние", 200);
        var ifBottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        ifBottom.Controls.Add(_chkAuto);
        ifBottom.Controls.Add(_btnRefresh);
        gIf.Controls.Add(_lv);
        gIf.Controls.Add(ifBottom);
        root.Controls.Add(gIf);

        // options
        var gOpt = new GroupBox { Text = "Настройки", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        var opt = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        opt.Controls.AddRange(new Control[] { _chkSys, Lbl("Порт прокси:"), _numProxy, _chkLan, Lbl("Каналов на телефон:"), _numLinks });
        gOpt.Controls.Add(opt);
        root.Controls.Add(gOpt);

        // actions
        var act = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 6, 0, 6) };
        act.Controls.AddRange(new Control[] { _btnStart, _btnTest, _lblTotal });
        root.Controls.Add(act);
    }

    static Label Lbl(string t) => new() { Text = t, AutoSize = true, Padding = new Padding(6, 6, 0, 0) };

    void LoadOptions()
    {
        _rbBalance.Checked = _o.Mode == BondMode.Balance;
        _rbServer.Checked = _o.Mode == BondMode.Server;
        _txtServer.Text = _o.Server;
        _numServerPort.Value = Math.Clamp(_o.ServerPort, 1, 65535);
        _txtKey.Text = _o.Key;
        _chkAuto.Checked = _o.AutoPhones;
        _numProxy.Value = Math.Clamp(_o.ProxyPort, 1024, 65535);
        _numLinks.Value = Math.Clamp(_o.LinksPerInterface, 1, 8);
        _chkSys.Checked = _o.SystemProxy;
        _chkLan.Checked = _o.AllowLan;
        UpdateModeUi();
    }

    void SaveOptions()
    {
        _o.Mode = _rbServer.Checked ? BondMode.Server : BondMode.Balance;
        _o.Server = _txtServer.Text.Trim();
        _o.ServerPort = (int)_numServerPort.Value;
        _o.Key = _txtKey.Text.Trim();
        _o.ProxyPort = (int)_numProxy.Value;
        _o.LinksPerInterface = (int)_numLinks.Value;
        _o.SystemProxy = _chkSys.Checked;
        _o.AllowLan = _chkLan.Checked;
        _o.AutoPhones = _chkAuto.Checked;
        AppSettings.Save(_o);
    }

    void UpdateModeUi()
    {
        bool running = _engine.Running;
        _serverRow.Enabled = _rbServer.Checked && !running;
        _numLinks.Enabled = _rbServer.Checked && !running;
        foreach (Control c in new Control[] { _rbBalance, _rbServer, _numProxy, _chkSys, _chkLan }) c.Enabled = !running;
        _btnStart.Text = running ? "■  Остановить" : "▶  Запустить";
        _btnTest.Enabled = running;
        _tray.Text = running ? "NetBond — работает" : "NetBond — остановлен";
    }

    void ToggleRun()
    {
        if (_engine.Running)
        {
            _testCts?.Cancel();
            _engine.Stop();
            if (_o.SystemProxy) SystemProxy.Restore();
        }
        else
        {
            SaveOptions();
            if (_engine.SelectedInterfaces().Count == 0)
            {
                MessageBox.Show(this, "Не отмечено ни одного подключения.\n\nПодключите телефон кабелем, включите на нём USB-модем и нажмите «Обновить список».", "NetBond");
                return;
            }
            try
            {
                _engine.Start();
                if (_o.SystemProxy) { SystemProxy.Enable(_o.ProxyPort); AddLog("Системный прокси Windows включён — браузеры уже идут через NetBond."); }
                else AddLog($"Укажите в программе прокси SOCKS5 или HTTP: 127.0.0.1:{_o.ProxyPort}");
                if (_o.AllowLan) AddLog($"Другие устройства: прокси {LanIp()}:{_o.ProxyPort} (HTTP или SOCKS5)");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось запустить: " + ex.Message, "NetBond");
            }
        }
        UpdateModeUi();
    }

    static string LanIp()
    {
        var n = NetInterfaces.Scan().FirstOrDefault(i => !i.IsPhone);
        return n?.Address.ToString() ?? "IP-этого-ПК";
    }

    void OnItemChecked(object? sender, ItemCheckedEventArgs e)
    {
        if (_updatingList || e.Item.Tag is not NetIf n) return;
        if (e.Item.Checked) { _o.Included.Add(n.Id); _o.Excluded.Remove(n.Id); }
        else { _o.Included.Remove(n.Id); if (n.IsPhone) _o.Excluded.Add(n.Id); }
        AppSettings.Save(_o);
    }

    void RefreshList(bool force)
    {
        var ifs = NetInterfaces.Scan(force);
        _updatingList = true;
        _lv.BeginUpdate();
        try
        {
            var existing = _lv.Items.Cast<ListViewItem>().ToDictionary(i => ((NetIf)i.Tag!).Id);
            foreach (var n in ifs)
            {
                if (!existing.Remove(n.Id, out var it))
                {
                    it = new ListViewItem(new[] { "", "", "", "", "", "" });
                    _lv.Items.Add(it);
                }
                it.Tag = n;
                it.SubItems[0].Text = n.Name + (n.Description != n.Name ? "  — " + n.Description : "");
                it.SubItems[1].Text = n.Kind;
                it.SubItems[2].Text = n.Address.ToString();
                it.Checked = _engine.IsSelected(n);
                it.ForeColor = n.IsPhone ? Color.FromArgb(0, 110, 60) : SystemColors.WindowText;
            }
            foreach (var gone in existing.Values) _lv.Items.Remove(gone);
        }
        finally
        {
            _lv.EndUpdate();
            _updatingList = false;
        }
    }

    void Tick()
    {
        RefreshList(false);
        double down = 0, up = 0;
        foreach (ListViewItem it in _lv.Items)
        {
            var n = (NetIf)it.Tag!;
            if (!_engine.Running || !it.Checked) { it.SubItems[3].Text = it.SubItems[4].Text = ""; it.SubItems[5].Text = it.Checked ? "готово" : ""; continue; }
            var st = _engine.State(n.Id);
            down += st.DownBps; up += st.UpBps;
            it.SubItems[3].Text = (st.DownBps * 8 / 1e6).ToString("F1");
            it.SubItems[4].Text = (st.UpBps * 8 / 1e6).ToString("F1");
            string status = st.Status;
            if (_engine.Bond is { } b)
            {
                var links = b.Session.Links.Where(l => l.IfId == n.Id).ToArray();
                if (links.Length > 0) status = $"работает · каналов {links.Length} · пинг {links.Min(l => l.RttMs):F0} мс";
            }
            else if (st.Counter.Active > 0) status = $"используется · соединений {st.Counter.Active}";
            it.SubItems[5].Text = status;
        }
        _lblTotal.Text = _engine.Running ? $"Всего: ↓ {down * 8 / 1e6:F1}  ↑ {up * 8 / 1e6:F1} Мбит/с" : "";
    }

    async Task SpeedTest()
    {
        if (!_engine.Running) return;
        _testCts?.Cancel();
        _testCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = _testCts.Token;
        _btnTest.Enabled = false;
        AddLog("Тест скорости: 8 загрузок одновременно, 12 секунд…");
        long total = 0;
        var sw = Stopwatch.StartNew();
        try
        {
            using var handler = new SocketsHttpHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{_o.ProxyPort}"), UseProxy = true };
            using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            var stopAt = TimeSpan.FromSeconds(12);
            var tasks = Enumerable.Range(0, 8).Select(async i =>
            {
                var buf = new byte[64 * 1024];
                while (sw.Elapsed < stopAt && !ct.IsCancellationRequested)
                {
                    using var resp = await http.GetAsync($"https://speed.cloudflare.com/__down?bytes=25000000&r={i}{Random.Shared.Next()}",
                        HttpCompletionOption.ResponseHeadersRead, ct);
                    using var s = await resp.Content.ReadAsStreamAsync(ct);
                    int n;
                    while (sw.Elapsed < stopAt && (n = await s.ReadAsync(buf, ct)) > 0) Interlocked.Add(ref total, n);
                }
            }).ToArray();
            await Task.WhenAll(tasks);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException) { }
        catch (Exception ex) { AddLog("Тест: " + ex.Message); }
        double secs = Math.Max(0.1, sw.Elapsed.TotalSeconds);
        AddLog($"Результат: {Interlocked.Read(ref total) * 8 / secs / 1e6:F1} Мбит/с");
        _btnTest.Enabled = _engine.Running;
    }

    void AddLog(string s)
    {
        if (_log.TextLength > 60_000) _log.Text = _log.Text[^30_000..];
        _log.AppendText($"{DateTime.Now:HH:mm:ss}  {s}{Environment.NewLine}");
    }

    void BeginInvokeSafe(Action a)
    {
        try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
    }

    void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_startHidden && value)
        {
            // started with Windows: live in the tray, but still create the window so timers run
            _startHidden = false;
            if (!IsHandleCreated) CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveOptions();
        _testCts?.Cancel();
        _engine.Stop();
        SystemProxy.Restore();
        _tray.Visible = false;
        base.OnFormClosing(e);
    }
}
