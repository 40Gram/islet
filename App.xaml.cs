using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public partial class App : Application
{
    Mutex? mutex;
    Forms.NotifyIcon? tray;
    IslandWindow? island;
    Settings cfg = new();
    TimerService? timers;
    CommandService? commands;
    CommandBar? bar;
    SettingsWindow? settingsWin;
    readonly TaskStore tasks = new();
    readonly HashSet<string> activeProtocols = new(), runningProtocols = new();
    CrosshairWindow? crosshair;
    ReplayService? replay;
    ClickerService? clicker;
    KeyHoldService? hold;
    SnippetService? snippets;
    int replayRestarts;
    Forms.ToolStripMenuItem? crossItem;
    DownloadWatcher? dl;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const RegexOptions Ro = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, a) => { a.Handled = true; Fail(a.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Fail(a.ExceptionObject as Exception);
        Motion.UseMonitorFrameRate();          // до создания любых анимаций
        base.OnStartup(e);
        mutex = new Mutex(true, "DynamicIsland.SingleInstance", out bool first);
        if (!first)
        {
            Msg.Show(Branding.Name + " уже запущен. Найдите значок в трее (стрелка ^ у часов) или завершите процесс в диспетчере задач.", Branding.Name);
            Shutdown(); return;
        }

        cfg = Settings.Load();
        L.Init(cfg.Language);                 // язык интерфейса и формат дат
        langNow = cfg.Language;
        if (!cfg.BlockCharacterSet) { cfg.Character = "Block"; cfg.BlockCharacterSet = true; cfg.Save(); }
        var seedMsg = SeedDefaults();
        if (!cfg.V9Seeded)
        {
            cfg.V9Seeded = true;
            var rab9 = cfg.Protocols.FirstOrDefault(p => p.Name.Equals("Рабочий", StringComparison.OrdinalIgnoreCase));
            if (rab9 != null) { rab9.Actions = new() { "экран расширить тихо" }; rab9.CloseActions = new() { "экран основной тихо" }; }
            cfg.Save();
        }
        if (!cfg.V10Seeded)
        {
            cfg.V10Seeded = true;
            EnsureWorkApps();
            var rab10 = cfg.Protocols.FirstOrDefault(p => p.Name.Equals("Рабочий", StringComparison.OrdinalIgnoreCase));
            if (rab10 != null && rab10.Actions.Count <= 1)
            {
                rab10.Actions = new() { "экран расширить тихо", "пауза 5", "открой Fusion 360", "открой YouTube" };
                rab10.CloseActions = new() { "закрой Fusion 360", "закрой YouTube", "экран основной тихо" };
            }
            cfg.Save();
        }
        cfg.V11Seeded = true;                 // разовая настройка путей автора — для других не нужна
        RepairDefaults();
        if (!cfg.V12Seeded)
        {
            cfg.V12Seeded = true;
            if (!cfg.AppHotkeys.Any(a => a.Name.Equals("Steam", StringComparison.OrdinalIgnoreCase)))
                cfg.AppHotkeys.Add(new AppHotkey { Name = "Steam", Command = @"C:\Program Files (x86)\Steam\steam.exe", Hotkey = "Home" });
            cfg.Save();
        }
        if (!cfg.V13Seeded)
        {
            cfg.V13Seeded = true;
            var steam = cfg.AppHotkeys.FirstOrDefault(a => a.Name.Equals("Steam", StringComparison.OrdinalIgnoreCase));
            if (steam != null && string.IsNullOrWhiteSpace(steam.CloseCommand)) steam.CloseCommand = @"""C:\Program Files (x86)\Steam\steam.exe"" -shutdown";
            cfg.Save();
        }
        // Пчелиные профиль, персонаж и медовая тема убраны — старые настройки переводим на ближайшие.
        if (cfg.UiProfile == "Bee" || cfg.CustomBase == "Bee" || cfg.Character == "Bee" || cfg.Theme == "Honey")
        {
            if (cfg.UiProfile == "Bee") cfg.UiProfile = "Modern";
            if (cfg.CustomBase == "Bee") cfg.CustomBase = "Modern";
            if (cfg.Character == "Bee") cfg.Character = "Block";
            if (cfg.Theme == "Honey") cfg.Theme = "Night";
            cfg.Save();
        }
        if (!cfg.V18Seeded)
        {
            cfg.V18Seeded = true;
            if (cfg.HoverOpenMs == 350) cfg.HoverOpenMs = 200;   // прежнее значение по умолчанию — на новое, побыстрее
            cfg.Save();
        }
        if (!cfg.V17Seeded)
        {
            cfg.V17Seeded = true;
            cfg.UiProfile = "Minimal";      // профиль по умолчанию для новой установки
            cfg.Save();
        }
        if (!cfg.V16Seeded)
        {
            cfg.V16Seeded = true;
            if (cfg.GreetingText.StartsWith("Привет, ")) cfg.GreetingText = "Привет";   // старое значение по умолчанию
            cfg.Save();
        }
        if (!cfg.V15Seeded)
        {
            cfg.V15Seeded = true;
            if (cfg.ReplayBitrate <= 10) cfg.ReplayBitrate = 20;   // 10 Мбит/с мало для 1440p
            cfg.Save();
        }
        if (!cfg.V14Seeded)
        {
            cfg.V14Seeded = true;
            if (cfg.HoldKeys.Count == 0) cfg.HoldKeys.Add(new HoldKey { Key = "W", Hotkey = "Ctrl+Alt+H" });
            cfg.Save();
        }
        if (!cfg.V8Seeded)
        {
            cfg.V8Seeded = true;
            var rab = cfg.Protocols.FirstOrDefault(p => p.Name.Equals("Рабочий", StringComparison.OrdinalIgnoreCase));
            if (rab != null && string.IsNullOrWhiteSpace(rab.Hotkey)) rab.Hotkey = "Ctrl+Alt+W";
            cfg.Save();
        }
        tray = new Forms.NotifyIcon { Icon = TrayIcon(), Text = Branding.Name, Visible = true };
        timers = new TimerService();
        island = new IslandWindow(cfg, new ClipboardService(cfg), timers);
        commands = new CommandService(cfg, timers, new VolumeService(), () => _ = StartScreenshotAsync(),
            h => { cfg.Hidden = h; cfg.Save(); island?.ApplySettings(); }, () => island?.RefreshQuick());
        commands.Extra = HandleExtra;

        island.CommandHotkey += OpenCommandBar;
        island.ScreenshotHotkey += () => _ = StartScreenshotAsync();
        island.AppHotkey += i =>
        {
            if (i < 0 || i >= cfg.AppHotkeys.Count) return;
            var a = cfg.AppHotkeys[i];
            // Повторное нажатие закрывает программу, если она уже запущена.
            if (a.Toggle && IsAppRunning(a, out var proc))
            {
                var cerr = !string.IsNullOrWhiteSpace(a.CloseCommand) ? commands!.Execute(a.CloseCommand) : proc != null ? CloseApp(proc) : null;
                if (cerr != null) Notify(cerr);
                return;
            }
            var err = commands!.Execute(a.Command);
            if (err != null) Notify(err);
        };
        island.ProtocolHotkey += i =>
        {
            if (i < 0 || i >= cfg.Protocols.Count) return;
            var p = cfg.Protocols[i];
            bool close = activeProtocols.Contains(p.Name);
            var err = close ? RunProtocolClose(p) : RunProtocol(p);
            if (err != null) Notify(err);
        };
        island.RunCommand += c => { var err = commands!.Execute(c); if (err != null) Notify(err); };
        island.Notice += Notify;

        timers.Fired += t =>
        {
            System.Media.SystemSounds.Asterisk.Play();
            if (cfg.ReminderOverlay)
            {
                new ReminderOverlay(cfg, t.Title, text => timers!.AddAt(DateTime.Now.AddMinutes(10), text)).Show();
                return;
            }
            bool shown = island!.ShowCard("🔔", t.Title, "Напоминание",
                new (string, Action?)[] { ("+10 мин", () => timers.AddAt(DateTime.Now.AddMinutes(10), t.Title)), ("✓", null) }, 20);
            if (!shown) tray?.ShowBalloonTip(5000, Branding.Name, "⏰ " + t.Title, Forms.ToolTipIcon.Info);
        };
        dl = new DownloadWatcher();
        dl.Changed += d =>
        {
            if (d == null || island == null) return;
            island.ShowText($"⬇ {d.Name} · {Fmt(d.Size)} · {Fmt((long)d.Speed)}/с", 2.5);
            island.SetMood(Mood.Thinking, 2.5);
        };
        dl.Finished += n => { island?.SetMood(Mood.Happy, 3); Notify("Загрузка завершена: " + n); };

        var tt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tt.Tick += (_, _) => { timers.Check(); if (cfg.DownloadsEnabled) dl.Tick(); };
        tt.Start();
        // Периодическая чистка памяти, пока островок свёрнут.
        var trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        trim.Tick += (_, _) => { if (island is { IsOpen: false }) MemoryTrim.Run(); };
        trim.Start();
        var firstTrim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        firstTrim.Tick += (_, _) => { firstTrim.Stop(); MemoryTrim.Run(); };
        firstTrim.Start();

        BuildMenu();
        crosshair = new CrosshairWindow(); crosshair.Apply(cfg);
        island.CrosshairHotkey += ToggleCrosshair;
        replay = new ReplayService(cfg);
        replay.Died += () => Dispatcher.BeginInvoke(async () => await OnReplayDied());
        island.ReplayHotkey += () => _ = SaveReplayAsync();
        clicker = new ClickerService(cfg);
        clicker.Finished += () => Dispatcher.BeginInvoke(() => Notify("Автокликер сделал заданное число кликов и остановился."));
        hold = new KeyHoldService(cfg);
        snippets = new SnippetService();
        snippets.Apply(cfg);
        island.ClickerHotkey += ToggleClicker;
        island.HoldHotkey += i => ToggleHold(i);
        island.PointHotkey += i => { if (i >= 0 && i < cfg.PointClicks.Count) PointClicker.Click(cfg.PointClicks[i]); };
        island.ClickerRunning = () => clicker.Running;
        island.HoldStatus = () => hold.Status;
        island.Show();
        if (L.En) Localizer.Start();
        if (cfg.Fresh)
        {
            // первый запуск: пара слов, где что, и ярлык на рабочем столе
            cfg.Save();
            CreateDesktopShortcut();
            _ = System.Threading.Tasks.Task.Delay(1500).ContinueWith(_ => Dispatcher.Invoke(() =>
                Notify("Islet запущен. Наведите курсор на верх экрана — панель раскроется. Настройки — значок в трее.")));
        }                       // показываем только когда все обработчики на месте
        // Приветствие показываем чуть позже: при старте вместе с Windows рабочий стол ещё собирается.
        var hello = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        hello.Tick += (_, _) => { hello.Stop(); island?.ShowGreeting(); };
        hello.Start();
        if (cfg.ReplayEnabled) _ = StartReplayAsync();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(() => { island?.ApplySettings(); crosshair?.Apply(cfg); });
        if (IsAutostart()) SetAutostart(true);
        if (seedMsg != null) Notify(seedMsg);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { replay?.Stop(); } catch { }          // заодно убивает ffmpeg
        try { clicker?.Stop(); } catch { }
        try { hold?.ReleaseAll(); } catch { }
        try { snippets?.Dispose(); } catch { }
        try { crosshair?.Close(); } catch { }
        try { if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } } catch { }
        base.OnExit(e);
        // Звуковые и системные библиотеки оставляют после себя рабочие потоки, которые
        // не дают процессу закрыться: без этой строки dotnet.exe остаётся висеть в памяти.
        Environment.Exit(0);
    }

    static void Fail(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Settings.Dir);
            File.AppendAllText(Path.Combine(Settings.Dir, "error.log"), DateTime.Now + "\n" + ex + "\n\n");
        }
        catch { }
        Msg.Show(ex?.ToString() ?? "Неизвестная ошибка", Branding.Name + ": ошибка");
        Environment.Exit(1);
    }

    static string Fmt(long b) => b >= 1 << 30 ? $"{b / 1073741824.0:0.0} ГБ" : b >= 1 << 20 ? $"{b / 1048576.0:0.0} МБ" : $"{b / 1024.0:0} КБ";
    /// Уведомление Windows из трея (когда всплывающую карточку показать негде).
    internal void Toast(string msg)
    {
        try { tray?.ShowBalloonTip(4000, Branding.Name, L.T(msg), Forms.ToolTipIcon.Info); } catch { }
    }

    void Notify(string msg)
    {
        msg = L.T(msg);
        var m = msg.Length > 240 ? msg[..240] + "…" : msg;
        if (island == null || !island.ShowCard("🔔", m, "", null, 4)) tray?.ShowBalloonTip(4000, Branding.Name, m, Forms.ToolTipIcon.Info);
    }

    void OpenCommandBar()
    {
        if (bar is { IsVisible: true }) { bar.Activate(); return; }
        bar = new CommandBar(commands!, cfg.CommandHotkey);
        bar.Show();
    }

    static Icon TrayIcon()
    {
        try
        {
            var s = Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico"))?.Stream;
            if (s != null) return new Icon(s, 16, 16);
        }
        catch { }
        return SystemIcons.Application;
    }

    /// Ярлык на рабочем столе для самостоятельного Islet.exe (при запуске через dotnet не нужен).
    static void CreateDesktopShortcut()
    {
        try
        {
            var exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0 || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Branding.Name + ".lnk");
            if (File.Exists(lnk)) return;
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            dynamic sh = Activator.CreateInstance(t)!;
            dynamic sc = sh.CreateShortcut(lnk);
            sc.TargetPath = exe; sc.WorkingDirectory = Path.GetDirectoryName(exe); sc.IconLocation = exe + ",0";
            sc.Save();
        }
        catch { }
    }

    void OpenSettingsWindow(string? page = null)
    {
        if (settingsWin is { IsVisible: true }) { if (page != null) settingsWin.ShowPage(page); settingsWin.Activate(); return; }
        settingsWin = new SettingsWindow(cfg, () => { ApplyLanguage(); island?.ApplySettings(); island?.RefreshQuick(); crosshair?.Apply(cfg); if (crossItem != null) crossItem.Checked = cfg.CrosshairEnabled; _ = SyncReplayAsync(); hold?.Sync(); snippets?.Apply(cfg); });
        settingsWin.DiagnoseRequested = async () => await replay!.DiagnoseAsync();
        settingsWin.Closed += (_, _) => { settingsWin = null; MemoryTrim.Run(); };
        settingsWin.Show();
        if (page != null) settingsWin.ShowPage(page);
    }

    async Task StartScreenshotAsync()
    {
        island?.Hide();
        await Task.Delay(220);
        bool ok;
        using (var f = new ScreenshotForm()) { f.ShowDialog(); ok = f.Copied; }
        island?.ApplySettings();
        if (ok) Notify("Снимок скопирован в буфер обмена.");
    }

    // ---------- Протокол по умолчанию ----------
    static string? FindShortcut(string part)
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) })
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                    if (Path.GetFileNameWithoutExtension(f).Contains(part, StringComparison.OrdinalIgnoreCase)) return f;
            }
            catch { }
        }
        return null;
    }

    bool IsAppRunning(AppHotkey a, out string? proc)
    {
        proc = commands!.ProcessNameOf(a.Command);
        var m = Regex.Match(a.CloseCommand ?? "", @"^закрой окно\s+(.+)$", Ro);
        if (m.Success) return SystemActions.CountWindows(m.Groups[1].Value.Trim()) > 0;
        if (proc == null) return false;
        return AnyProcess(proc);
    }

    /// Проверяет, запущен ли процесс, и сразу освобождает описатели (иначе они копятся в памяти).
    static bool AnyProcess(string name)
    {
        var ps = Process.GetProcessesByName(name);
        try { return ps.Any(p => p.Id != Environment.ProcessId); }
        finally { foreach (var p in ps) p.Dispose(); }
    }

    static string? FindFusion()
    {
        var lnk = FindShortcut("Fusion");
        if (lnk != null) return lnk;
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Autodesk", "webdeploy", "production");
            if (Directory.Exists(root))
                foreach (var name in new[] { "FusionLauncher.exe", "Fusion360.exe" })
                {
                    var f = Directory.EnumerateDirectories(root).Select(d => Path.Combine(d, name)).Where(File.Exists).OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                    if (f != null) return f;
                }
        }
        catch { }
        return null;
    }

    void EnsureWorkApps()
    {
        if (!cfg.Commands.Any(c => c.Name.Equals("Fusion 360", StringComparison.OrdinalIgnoreCase)))
            cfg.Commands.Add(new UserCommand { Name = "Fusion 360", Path = FindFusion() ?? "", Process = "Fusion360", Aliases = new() { "фьюжн", "фьюжн 360", "фьюжен", "фюжен", "fusion", "fusion 360" } });
        if (!cfg.Commands.Any(c => c.Name.Equals("YouTube", StringComparison.OrdinalIgnoreCase)))
            cfg.Commands.Add(new UserCommand { Name = "YouTube", Path = "msedge", Args = "--new-window https://www.youtube.com", WindowTitle = "YouTube", Aliases = new() { "ютуб", "youtube" } });
    }

    /// Если путь к Fusion 360 пуст или устарел, пробует найти его заново.
    void RepairDefaults()
    {
        var f = cfg.Commands.FirstOrDefault(c => c.Name.Equals("Fusion 360", StringComparison.OrdinalIgnoreCase));
        if (f != null && (string.IsNullOrWhiteSpace(f.Path) || !File.Exists(f.Path)))
        {
            var found = FindFusion();
            if (found != null) { f.Path = found; cfg.Save(); }
        }
    }

    /// Один раз добавляет протокол «Рабочий»: включает второй экран, через 5 секунд открывает Fusion 360 и YouTube; закрытие — обратное.
    string? SeedDefaults()
    {
        if (cfg.DefaultsSeeded) return null;
        cfg.DefaultsSeeded = true;
        EnsureWorkApps();
        if (!cfg.Protocols.Any(p => p.Name.Equals("Рабочий", StringComparison.OrdinalIgnoreCase)))
            cfg.Protocols.Add(new Protocol
            {
                Name = "Рабочий", Hotkey = "Ctrl+Alt+W",
                Phrases = new() { "рабочий протокол", "рабочий", "рабочий старт" },
                Actions = new() { "экран расширить тихо", "пауза 5", "открой Fusion 360", "открой YouTube" },
                CloseActions = new() { "закрой Fusion 360", "закрой YouTube", "экран основной тихо" }
            });
        cfg.Save();
        return FindFusion() == null ? "Не нашёл Fusion 360 на этом компьютере. Укажите путь: Настройки → Программы." : null;
    }

    // ---------- Инструменты экрана ----------
    async Task FullShotAsync()
    {
        island?.Hide();
        await Task.Delay(220);
        var vs = Forms.SystemInformation.VirtualScreen;
        using var bmp = new Bitmap(vs.Width, vs.Height);
        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(vs.Location, System.Drawing.Point.Empty, vs.Size);
        island?.ApplySettings();
        try { Forms.Clipboard.SetImage(bmp); Notify("Снимок экрана скопирован в буфер обмена."); } catch { Notify("Не удалось записать снимок в буфер."); }
    }

    async Task OcrAsync()
    {
        island?.Hide();
        await Task.Delay(220);
        Bitmap? bmp;
        using (var f = new ScreenshotForm(false)) { f.ShowDialog(); bmp = f.Result; }
        island?.ApplySettings();
        if (bmp == null) return;
        using var shot = bmp;
        try
        {
            var text = (await Ocr.RecognizeAsync(shot)).Trim();
            if (text.Length == 0) { Notify("Текст не найден."); return; }
            Clipboard.SetText(text);
            Notify("Текст распознан и скопирован: " + text);
        }
        catch (Exception ex) { Notify("Распознавание не удалось: " + ex.Message); }
    }

    async Task PickColorAsync()
    {
        island?.Hide();
        await Task.Delay(220);
        Color? c;
        using (var f = new ScreenshotForm(false, true)) { f.ShowDialog(); c = f.Picked; }
        island?.ApplySettings();
        if (c == null) return;
        var hex = $"#{c.Value.R:X2}{c.Value.G:X2}{c.Value.B:X2}";
        try { Clipboard.SetText(hex); } catch { }
        Notify("Цвет " + hex + " скопирован.");
    }

    void CleanClipboard()
    {
        try
        {
            var t = Clipboard.GetText();
            if (string.IsNullOrEmpty(t)) { Notify("В буфере нет текста."); return; }
            Clipboard.SetText(t);
            Notify("Форматирование убрано, остался чистый текст.");
        }
        catch { Notify("Не удалось обработать буфер."); }
    }

    // ---------- Системные и дополнительные команды (строка команд, кнопки, голос) ----------
    (bool, string?) HandleExtra(string t)
    {
        var l = t.Trim().ToLowerInvariant();
        var pc = Regex.Match(l, @"^(закрыть|закрой|отключи|деактивируй|останови|заверши)\s+(?:протокол\s+(.+)|(.+?)\s+протокол)$", Ro);
        if (pc.Success)
        {
            var pn = (pc.Groups[2].Success ? pc.Groups[2].Value : pc.Groups[3].Value).Trim();
            var pr = cfg.Protocols.FirstOrDefault(p => MatchesProtocol(p, pn));
            return (true, pr != null ? RunProtocolClose(pr) : $"Протокол «{pn}» не найден.");
        }
        var proto = cfg.Protocols.FirstOrDefault(p => MatchesProtocol(p, l));
        if (proto != null) return (true, RunProtocol(proto));
        switch (l)
        {
            case "wifi": case "wi-fi": _ = ToggleRadioAsync(RadioKind.WiFi, "ms-settings:network-wifi"); return (true, null);
            case "bluetooth": _ = ToggleRadioAsync(RadioKind.Bluetooth, "ms-settings:bluetooth"); return (true, null);
            case "звук": SystemActions.OpenSettings("ms-settings:sound"); return (true, null);
            case "уведомления": SystemActions.OpenSettings("ms-settings:notifications"); return (true, null);
            case "блокировка": SystemActions.Lock(); return (true, null);
            case "сон": if (Confirm.Ask("Перевести компьютер в сон?")) SystemActions.Sleep(); return (true, null);
            case "перезагрузка": if (Confirm.Ask("Перезагрузить компьютер? Несохранённые данные могут быть потеряны.")) SystemActions.Restart(); return (true, null);
            case "экран основной": _ = SwitchDisplayAsync("internal"); return (true, null);
            case "экран второй": _ = SwitchDisplayAsync("external"); return (true, null);
            case "экран дубль": _ = SwitchDisplayAsync("clone"); return (true, null);
            case "экран расширить": _ = SwitchDisplayAsync("extend"); return (true, null);
            case "экран основной тихо": _ = SwitchDisplayAsync("internal", false); return (true, null);
            case "экран второй тихо": _ = SwitchDisplayAsync("external", false); return (true, null);
            case "экран дубль тихо": _ = SwitchDisplayAsync("clone", false); return (true, null);
            case "экран расширить тихо": _ = SwitchDisplayAsync("extend", false); return (true, null);
            case "рабочий режим": return (true, RunMode(cfg.WorkMode, "рабочий"));
            case "игровой режим": return (true, RunMode(cfg.GameMode, "игровой"));
            case "ии старт": island?.SetMood(Mood.Thinking, 3600); Notify("Ручной индикатор: «ИИ думает». Скажите «ии готово», когда закончит."); return (true, null);
            case "ии готово": island?.SetMood(Mood.Happy, 3); return (true, null);
            case "задачи": Notify(tasks.Summary()); return (true, null);
            case "настройки": OpenSettingsWindow(); return (true, null);
            case "прицел": ToggleCrosshair(); return (true, null);
            case "автокликер": ToggleClicker(); return (true, null);
            case "залипание": ToggleHoldAll(); return (true, null);
            case "откат": ToggleReplay(); return (true, null);
            case "сохранить откат": _ = SaveReplayAsync(); return (true, null);
            case "выход": if (tray != null) tray.Visible = false; Shutdown(); return (true, null);
            case "выключение": if (Confirm.Ask("Выключить компьютер? Несохранённые данные могут быть потеряны.")) SystemActions.Shutdown(); return (true, null);
            case "скриншот экрана": _ = FullShotAsync(); return (true, null);
            case "текст с экрана": _ = OcrAsync(); return (true, null);
            case "пипетка": _ = PickColorAsync(); return (true, null);
            case "чистый текст": CleanClipboard(); return (true, null);
            case "команда": OpenCommandBar(); return (true, null);
            case "g hub": return (true, LaunchGHub());
        }
        Match m;
        if ((m = Regex.Match(t, @"^задача\s+(.+)$", Ro)).Success) { tasks.Add(m.Groups[1].Value); Notify("Задача добавлена."); return (true, null); }
        if ((m = Regex.Match(t, @"^готово\s+(\d+)$", Ro)).Success) return (true, tasks.MarkDone(int.Parse(m.Groups[1].Value)) ? null : "Нет задачи с таким номером.");
        if ((m = Regex.Match(t, @"^удалить задачу\s+(\d+)$", Ro)).Success) return (true, tasks.Remove(int.Parse(m.Groups[1].Value)) ? null : "Нет задачи с таким номером.");
        if ((m = Regex.Match(t, @"^будильник\s+(\d{1,2}):(\d{2})\s*(.*)$", Ro)).Success)
        {
            int h = int.Parse(m.Groups[1].Value), mi = int.Parse(m.Groups[2].Value);
            if (h > 23 || mi > 59) return (true, "Неверное время. Пример: будильник 07:30");
            var due = DateTime.Today.AddHours(h).AddMinutes(mi);
            if (due <= DateTime.Now) due = due.AddDays(1);
            timers!.AddAt(due, "Будильник " + m.Groups[3].Value);
            Notify($"Будильник на {due:dd.MM HH:mm}.");
            return (true, null);
        }
        if ((m = Regex.Match(t, @"^закрой окно\s+(.+)$", Ro)).Success)
            return (true, SystemActions.CloseWindows(m.Groups[1].Value.Trim()) > 0 ? null : "Окно с таким заголовком не найдено.");
        if ((m = Regex.Match(t, @"^закрой\s+(.+)$", Ro)).Success) return (true, CloseApp(m.Groups[1].Value.Trim()));
        return (false, null);
    }

    static bool MatchesProtocol(Protocol p, string l)
    {
        var n = l.StartsWith("протокол ") ? l["протокол ".Length..].Trim() : l;
        return p.Name.ToLowerInvariant() == n || p.Phrases.Any(x => x.ToLowerInvariant() == n);
    }

    string? RunProtocol(Protocol p)
    {
        if (runningProtocols.Contains(p.Name)) return $"Протокол «{p.Name}» уже выполняется.";
        activeProtocols.Add(p.Name);
        _ = RunActionsAsync(p.Name, p.Actions, "запущен");
        return null;
    }

    string? RunProtocolClose(Protocol p)
    {
        if (runningProtocols.Contains(p.Name)) return $"Протокол «{p.Name}» ещё выполняется.";
        activeProtocols.Remove(p.Name);
        if (p.CloseActions.Count == 0) return $"У протокола «{p.Name}» не заданы действия закрытия.";
        _ = RunActionsAsync(p.Name, p.CloseActions, "закрыт");
        return null;
    }

    /// Выполняет действия по очереди. Строка «пауза N» ждёт N секунд (например, пока включится второй монитор).
    async Task RunActionsAsync(string name, List<string> actions, string verb)
    {
        runningProtocols.Add(name);
        var errs = new List<string>(); int ok = 0, total = 0;
        try
        {
            foreach (var a in actions)
            {
                var pm = Regex.Match(a.Trim(), @"^пауза\s+(\d+(?:[.,]\d+)?)", Ro);
                if (pm.Success)
                {
                    await Task.Delay(TimeSpan.FromSeconds(double.Parse(pm.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture)));
                    continue;
                }
                total++;
                var e = commands!.Execute(a);
                if (e != null) errs.Add(e); else ok++;
            }
        }
        finally { runningProtocols.Remove(name); }
        Notify(errs.Count == 0 ? $"Протокол «{name}» {verb}: выполнено {ok} из {total}." : $"Протокол «{name}»: {string.Join("; ", errs)}");
    }

    // ---------- Автокликер и залипание клавиш ----------
    void ToggleClicker()
    {
        if (clicker!.Running) { clicker.Stop(); Notify("Автокликер выключен."); return; }
        clicker.Start();
        Notify($"Автокликер включён: {cfg.ClickerIntervalMs} мс. Выключить: {cfg.ClickerHotkey}.");
    }

    void ToggleHold(int i)
    {
        if (i < 0 || i >= cfg.HoldKeys.Count) return;
        var k = cfg.HoldKeys[i].Key;
        hold!.Toggle(k);
        Notify(hold.IsHeld(k) ? $"Клавиша {k} зажата. Нажмите ещё раз, чтобы отпустить." : $"Клавиша {k} отпущена.");
    }

    void ToggleHoldAll()
    {
        if (hold!.Status.Length == 0 && cfg.HoldKeys.Count == 0) { Notify("Клавиши для залипания не заданы: Настройки → Авто."); return; }
        hold.ToggleAll();
        Notify(hold.Status.Length > 0 ? "Зажато: " + hold.Status : "Все клавиши отпущены.");
    }

    // ---------- Откат (запись экрана в фоне) ----------
    void ToggleReplay()
    {
        if (cfg.ReplayEnabled)
        {
            cfg.ReplayEnabled = false; cfg.Save(); replay?.Stop();
            Notify("Откат выключен: запись экрана остановлена, буфер удалён.");
        }
        else { cfg.ReplayEnabled = true; cfg.Save(); replayRestarts = 0; _ = StartReplayAsync(); }
    }

    async Task StartReplayAsync()
    {
        var err = await replay!.StartAsync();
        if (err == null) { Notify($"Откат включён: {replay.VideoStatus}, {replay.AudioStatus}. Храню {cfg.ReplayKeepMinutes} мин, клип: {cfg.ReplayHotkey}."); return; }
        if (replay.NeedsFfmpeg)
        {
            if (Confirm.Ask("Для отката нужна бесплатная программа ffmpeg. Установить её сейчас через winget? Откроется окно установки."))
            {
                try
                {
                    var p = Process.Start(new ProcessStartInfo("winget", "install --id Gyan.FFmpeg -e --accept-package-agreements --accept-source-agreements") { UseShellExecute = true });
                    if (p != null) await Task.Run(() => p.WaitForExit());
                }
                catch (Exception ex) { Notify("Не удалось запустить winget: " + ex.Message); cfg.ReplayEnabled = false; cfg.Save(); return; }
                if (ReplayService.FindFfmpeg(cfg) != null) { await StartReplayAsync(); return; }
                Notify("ffmpeg не найден после установки. Укажите путь к ffmpeg.exe в Настройки → Игры.");
            }
            else Notify("Без ffmpeg откат работать не может.");
        }
        else Notify(err);
        cfg.ReplayEnabled = false; cfg.Save();
    }

    async Task SyncReplayAsync()
    {
        if (!cfg.ReplayEnabled) { if (replay!.Running) replay.Stop(); return; }
        if (replay!.Running && replay.CurrentSignature == ReplayService.Sig(cfg)) return;
        replayRestarts = 0;
        await StartReplayAsync();
    }

    async Task OnReplayDied()
    {
        if (!cfg.ReplayEnabled) return;
        if (replayRestarts >= 3) { Notify("Запись отката остановилась. Включите её снова на вкладке «Управление»."); return; }
        replayRestarts++;
        await Task.Delay(4000);
        if (!cfg.ReplayEnabled || replay!.Running) return;
        var err = await replay.StartAsync();
        if (err != null) Notify("Откат остановился и не перезапустился: " + err);
    }

    async Task SaveReplayAsync()
    {
        if (!cfg.ReplayEnabled || replay is not { Running: true }) { Notify("Откат выключен. Включите его на вкладке «Управление»."); return; }
        Notify("Сохраняю клип…");
        var (path, err) = await replay.SaveClipAsync();
        if (path == null) { Notify(err ?? "Не удалось сохранить клип."); return; }
        var shown = island != null && island.ShowCard("🎬", "Клип сохранён", Path.GetFileName(path),
            new (string, Action?)[] { ("Показать", () => { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }) }, 12);
        if (!shown) tray?.ShowBalloonTip(5000, Branding.Name, L.T("Клип сохранён: ") + path, Forms.ToolTipIcon.Info);
    }

    void ToggleCrosshair()
    {
        cfg.CrosshairEnabled = !cfg.CrosshairEnabled; cfg.Save();
        crosshair?.Apply(cfg);
        if (crossItem != null) crossItem.Checked = cfg.CrosshairEnabled;
        Notify(cfg.CrosshairEnabled ? "Прицел включён." : "Прицел выключен.");
    }

    async Task ToggleRadioAsync(RadioKind kind, string fallbackUri)
    {
        var (ok, msg) = await SystemActions.ToggleRadio(kind);
        Notify((kind == RadioKind.WiFi ? "Wi‑Fi: " : "Bluetooth: ") + msg);
        if (!ok) SystemActions.OpenSettings(fallbackUri);
    }

    async Task SwitchDisplayAsync(string mode, bool confirm = true)
    {
        int before = Forms.Screen.AllScreens.Length;
        string back = before > 1 ? "extend" : "internal";
        var err = await Task.Run(() => SystemActions.Display(mode));
        if (err != null) { Notify("Не удалось переключить экран: " + err); return; }
        await Task.Delay(2500);
        island?.ApplySettings();
        int after = Forms.Screen.AllScreens.Length;
        if (mode is "extend" or "clone" && after < 2) { Notify("Второй монитор не найден: Windows видит только один экран."); return; }
        bool applied = mode is "internal" or "external" ? after == 1 : after >= 1;
        if (!applied) { Notify("Windows не применил режим экранов."); return; }
        Notify($"Windows применил режим. Активных экранов: {after}.");
        if (confirm && !Confirm.Ask("Оставить новую раскладку экранов?", 15))
        {
            await Task.Run(() => SystemActions.Display(back));
            await Task.Delay(2500);
            island?.ApplySettings();
            Notify("Раскладка возвращена.");
        }
    }

    string? RunMode(System.Collections.Generic.List<string> names, string title)
    {
        if (names.Count == 0) return $"Режим «{title}» не настроен: Настройки → Режимы.";
        var errors = new System.Collections.Generic.List<string>();
        foreach (var n in names)
        {
            var uc = cfg.Commands.FirstOrDefault(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (uc == null) { errors.Add($"нет быстрого запуска «{n}»"); continue; }
            var e = CommandService.Launch(uc); if (e != null) errors.Add(e);
        }
        Notify($"Режим «{title}»: запущено {names.Count - errors.Count} из {names.Count}.");
        return errors.Count == 0 ? null : string.Join("; ", errors);
    }

    string? CloseApp(string name)
    {
        var uc = cfg.Commands.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || c.Aliases.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase)));
        if (uc != null && !string.IsNullOrWhiteSpace(uc.WindowTitle))
            return SystemActions.CloseWindows(uc.WindowTitle) > 0 ? null : $"Окно «{uc.WindowTitle}» не найдено.";
        var proc = uc != null && !string.IsNullOrWhiteSpace(uc.Process) ? uc.Process : uc != null ? Path.GetFileNameWithoutExtension(uc.Path) : name;
        var ps = Process.GetProcessesByName(proc);
        try
        {
            if (ps.Length == 0) return $"Процесс «{proc}» не найден. Для ярлыков (.lnk) укажите имя процесса: закрой <имя процесса>.";
            foreach (var p in ps) { try { p.CloseMainWindow(); } catch { } }
        }
        finally { foreach (var p in ps) p.Dispose(); }
        _ = ForceCloseLaterAsync(proc);
        return null;
    }

    async Task ForceCloseLaterAsync(string proc)
    {
        await Task.Delay(4000);
        var left = Process.GetProcessesByName(proc);
        try
        {
            if (left.Length == 0) { Notify($"«{proc}» закрыт."); return; }
            if (Confirm.Ask($"«{proc}» не закрылся сам. Завершить принудительно? Несохранённые данные будут потеряны."))
                foreach (var p in left) { try { p.Kill(); } catch { } }
        }
        finally { foreach (var p in left) p.Dispose(); }
    }

    static string? LaunchGHubStatic()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LGHUB", "lghub.exe");
        if (!File.Exists(path)) return "Logitech G Hub не найден. Переключать его профили программно нельзя: у G Hub нет поддерживаемого интерфейса.";
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); return null; } catch (Exception e) { return e.Message; }
    }
    string? LaunchGHub() => LaunchGHubStatic();

    // ---------- Меню трея ----------
    void BuildMenu()
    {
        var m = new Forms.ContextMenuStrip();
        m.Items.Add("Настройки…", null, (_, _) => OpenSettingsWindow());
        m.Items.Add("Быстрые команды…", null, (_, _) => OpenCommandBar());
        m.Items.Add("Снимок области экрана", null, (_, _) => _ = StartScreenshotAsync());
        crossItem = new Forms.ToolStripMenuItem("Прицел") { Checked = cfg.CrosshairEnabled };
        crossItem.Click += (_, _) => ToggleCrosshair();
        m.Items.Add(crossItem);
        m.Items.Add(new Forms.ToolStripSeparator());

        var hide = new Forms.ToolStripMenuItem("Скрыть панель") { Checked = cfg.Hidden, CheckOnClick = true };
        hide.CheckedChanged += (_, _) => { cfg.Hidden = hide.Checked; cfg.Save(); island?.ApplySettings(); };
        m.Items.Add(hide);

        var mon = new Forms.ToolStripMenuItem("Монитор");
        var screens = Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            int idx = i;
            var it = new Forms.ToolStripMenuItem($"{i + 1}: {screens[i].Bounds.Width}×{screens[i].Bounds.Height}{(screens[i].Primary ? " (основной)" : "")}") { Checked = cfg.MonitorIndex == i };
            it.Click += (_, _) => { cfg.MonitorIndex = idx; cfg.Save(); foreach (Forms.ToolStripMenuItem x in mon.DropDownItems) x.Checked = x == it; island?.ApplySettings(); };
            mon.DropDownItems.Add(it);
        }
        m.Items.Add(mon);

        m.Items.Add(new Forms.ToolStripSeparator());
        m.Items.Add("Выход", null, (_, _) => { tray!.Visible = false; Shutdown(); });
        var bg = Color.FromArgb(36, 36, 49); var fg = Color.FromArgb(237, 238, 245);
        m.Renderer = new Forms.ToolStripProfessionalRenderer(new DarkColors()) { RoundedEdges = false };
        m.BackColor = bg; m.ForeColor = fg;
        foreach (Forms.ToolStripItem it in m.Items) it.ForeColor = fg;
        mon.DropDown.BackColor = bg;
        foreach (Forms.ToolStripItem it in mon.DropDownItems) it.ForeColor = fg;
        tray!.ContextMenuStrip = m;
        if (!menuBuilt) tray.DoubleClick += (_, _) => OpenSettingsWindow();
        menuBuilt = true;
        ApplyMenuLang();
    }

    bool menuBuilt;
    string langNow = "";

    void ApplyLanguage()
    {
        if (cfg.Language == langNow) return;
        bool first = langNow.Length == 0;
        langNow = cfg.Language;
        L.Init(cfg.Language);
        if (!first || L.En) Localizer.Apply();
        ApplyMenuLang();
    }

    /// Пункты меню трея на языке интерфейса (исходный русский текст хранится в Tag).
    void ApplyMenuLang()
    {
        if (tray?.ContextMenuStrip == null) return;
        void Fix(Forms.ToolStripItemCollection items)
        {
            foreach (Forms.ToolStripItem it in items)
            {
                if (it.Tag is not string ru) { ru = it.Text ?? ""; it.Tag = ru; }
                it.Text = L.T(ru);
                if (it is Forms.ToolStripMenuItem mi && mi.DropDownItems.Count > 0) Fix(mi.DropDownItems);
            }
        }
        Fix(tray.ContextMenuStrip.Items);
    }

    internal static bool IsAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("DynamicIsland") != null;
    }

    /// Приложение запускается через dotnet, поэтому в автозагрузку нужно писать запуск скрипта Start.vbs (а не просто dotnet.exe).
    static string AutostartCommand()
    {
        var exe = Environment.ProcessPath ?? "";
        if (!Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return $"\"{exe}\"";
        var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        for (int i = 0; i < 4 && !string.IsNullOrEmpty(dir); i++)
        {
            var vbs = Path.Combine(dir, "Start.vbs");
            if (File.Exists(vbs)) return $"wscript.exe \"{vbs}\"";
            dir = Path.GetDirectoryName(dir);
        }
        var dll = System.Reflection.Assembly.GetEntryAssembly()?.Location ?? "";
        return $"\"{exe}\" \"{dll}\"";
    }

    internal static void SetAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true)!;
            if (on) k.SetValue("DynamicIsland", AutostartCommand()); else k.DeleteValue("DynamicIsland", false);
        }
        catch { }
    }
}

sealed class DarkColors : Forms.ProfessionalColorTable
{
    static readonly Color Bg = Color.FromArgb(36, 36, 49), Hi = Color.FromArgb(58, 58, 77), Ln = Color.FromArgb(70, 70, 90);
    public override Color ToolStripDropDownBackground => Bg;
    public override Color MenuBorder => Ln;
    public override Color MenuItemBorder => Hi;
    public override Color MenuItemSelected => Hi;
    public override Color MenuItemSelectedGradientBegin => Hi;
    public override Color MenuItemSelectedGradientEnd => Hi;
    public override Color MenuItemPressedGradientBegin => Hi;
    public override Color MenuItemPressedGradientEnd => Hi;
    public override Color ImageMarginGradientBegin => Bg;
    public override Color ImageMarginGradientMiddle => Bg;
    public override Color ImageMarginGradientEnd => Bg;
    public override Color SeparatorDark => Ln;
    public override Color SeparatorLight => Ln;
}
