using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Windows.Devices.Radios;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public class NoteTab { public string Name { get; set; } = ""; public string Text { get; set; } = ""; }

public partial class IslandWindow : Window
{
    enum St { Idle, Peek, Open }

    const int WM_CLIPBOARDUPDATE = 0x031D, WM_HOTKEY = 0x0312;
    const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MOVESIZEEND = 0x000B, WINEVENT_OUTOFCONTEXT = 0;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO p);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    bool mouseWasDown;
    // Низкоуровневый перехватчик мыши: ловит даже очень короткие клики (тап по тачпаду длится
    // меньше одного кадра, и опрос GetAsyncKeyState раз в 33 мс его пропускал).
    delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public int X, Y; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct POINTI { public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINTI p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    IntPtr mouseHook; LowLevelMouseProc? mouseProc;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindow")] static extern IntPtr GetWindowRel(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    public event Action? CommandHotkey, ScreenshotHotkey, CrosshairHotkey, ReplayHotkey, ClickerHotkey;
    public event Action<int>? ProtocolHotkey, AppHotkey, HoldHotkey, PointHotkey;
    int appHotkeys;
    string appSig = "";
    int holdHotkeys, pointHotkeys;
    string holdSig = "", pointSig = "";
    public Func<bool>? ClickerRunning;
    public Func<string>? HoldStatus;
    int protoHotkeys;
    string protoSig = "";
    public event Action<string>? Notice, RunCommand;

    readonly Settings cfg;
    readonly ClipboardService clips;
    readonly TimerService timers;
    readonly MediaService media = new();
    readonly VolumeService vol = new();
    readonly AudioLevel meter = new();
    double waveAmp, wavePhase;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly DispatcherTimer wxTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    readonly Dictionary<RadioButton, UIElement> pages;
    readonly Dictionary<string, ImageSource?> iconCache = new();
    ICollectionView? view;
    ICharacter? miniC;
    St st = St.Idle;
    DateTime since = DateTime.Now, lastInside = DateTime.Now, nextFsCheck, nextMediaUi, nextMediaPoll, cardUntil;
    DateTime? hoverSince;
    // Защита от случайного раскрытия: курсор должен спокойно постоять на панели,
    // а если над ней зажата кнопка мыши (тащат окно, раскладку Snap, вкладку браузера) —
    // панель не раскроется, пока курсор не уйдёт и не вернётся.
    Point hoverAnchor;
    bool hoverBlocked;

    bool WantsOpen(DateTime now, bool inWin, Point p, bool down, double sc, double delayMs)
    {
        if (!inWin) { hoverSince = null; hoverBlocked = false; return false; }
        if (CaptureToolActive(out _)) { hoverSince = null; return false; }
        if (dragArmed) { hoverSince = null; return false; }      // панель держат мышью — это перенос, не раскрытие
        if (down) { hoverBlocked = true; hoverSince = null; return false; }
        if (hoverBlocked || cfg.OpenMode == "click") { hoverSince = null; return false; }
        if (hoverSince == null || (p - hoverAnchor).Length > 28 * sc)
        {
            hoverSince = now; hoverAnchor = p;              // курсор проносится мимо — отсчёт заново
            return false;
        }
        return (now - hoverSince.Value).TotalMilliseconds >= delayMs;
    }
    DateTime greetUntil;
    bool greetOn;
    double greetWidth;
    bool mediaPlaying, updatingVol, pinned, fullscreen, cardOn;
    /// Сколько диалогов/вопросов сейчас держат панель открытой. Отдельно от кнопки «Не сворачивать»:
    /// раньше диалоги временно включали её и при наложении двух диалогов могли оставить включённой навсегда.
    int holds;
    bool Held => pinned || holds > 0;
    string query = "";
    IntPtr hwnd;
    Mood? moodOverride;
    DateTime moodUntil;
    Brush accent = new SolidColorBrush(Color.FromRgb(0x8F, 0xA8, 0xFF));

    bool Always => cfg.AlwaysVisible && !fullscreen;
    public bool IsOpen => st == St.Open;
    int lastMinute = -1, lastDay = -1;
    System.Drawing.Rectangle monBounds;
    DateTime monAt = DateTime.MinValue;
    string lastWeatherCity = "";

    public IslandWindow(Settings c, ClipboardService cs, TimerService ts)
    {
        InitializeComponent();
        cfg = c; clips = cs; timers = ts; lastWeatherCity = c.City;
        pages = new()
        {
            [TabHome] = PageHome, [TabClip] = PageClip, [TabText] = PageText,
            [TabNotes] = PageNotes, [TabWeather] = PageWeather, [TabControl] = PageControl
        };
        view = CollectionViewSource.GetDefaultView(clips.Items);
        view.SortDescriptions.Add(new SortDescription("Pinned", ListSortDirection.Descending));
        view.SortDescriptions.Add(new SortDescription("Time", ListSortDirection.Descending));
        view.Filter = o =>
        {
            if (query.Length == 0) return true;
            var e = (ClipEntry)o;
            return e.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || e.Preview.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        };
        List.ItemsSource = view;
        media.Changed += m => Dispatcher.BeginInvoke(() => OnMedia(m));
        mediaDebounce.Tick += (_, _) => { mediaDebounce.Stop(); ApplyMedia(pendingMedia); };
        clips.Added += e => Dispatcher.BeginInvoke(() => { if (cfg.ClipToast) ShowCard("📋", "Скопировано", e.Preview, null, 3); });
        Island.SizeChanged += (_, _) => Reshape();
        MusicCard.SizeChanged += (_, _) => { ClipCard(); SizeCover(); };
        CoverBox.SizeChanged += (_, _) => ClipCover();
        Island.MouseLeftButtonDown += Island_MouseDown;
        Island.MouseMove += Island_MouseMove;
        Island.MouseLeftButtonUp += Island_MouseUp;
        Island.LostMouseCapture += (_, _) => { if (dragArmed) EndDrag(); };
        BuildTools(); BuildControl(); BuildTextTools(); BuildPresets(); LoadNotes();
        Search.Tag = null; Search.ToolTip = "Поиск по истории";
    }

    // ---------- Жизненный цикл ----------
    protected override async void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(hwnd).AddHook(WndProc);
        AddClipboardFormatListener(hwnd);
        // Любое окно стало активным или его закончили двигать — сразу поднимаем панель обратно наверх.
        winEventProc = (_, _, _, _, _, _, _) => KeepOnTop();
        fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, winEventProc, 0, 0, WINEVENT_OUTOFCONTEXT);
        mouseProc = MouseHook;
        try { mouseHook = SetWindowsHookEx(14 /* WH_MOUSE_LL */, mouseProc, GetModuleHandle(null), 0); } catch { }
        moveHook = SetWinEventHook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, winEventProc, 0, 0, WINEVENT_OUTOFCONTEXT);
        ApplySettings();
        timer.Tick += (_, _) => Tick();
        timer.Start();
        wxTimer.Tick += async (_, _) => await RefreshWeatherAsync();
        wxTimer.Start();
        SetupBattery();
        shake.Blocked = ShakeBlocked;
        await media.InitAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        RemoveClipboardFormatListener(hwnd);
        for (int i = 1; i <= 5; i++) UnregisterHotKey(hwnd, i);
        try { meter.Dispose(); } catch { }
        try { mixer.Dispose(); } catch { }
        try { batt?.Dispose(); } catch { }
        try { shake.Dispose(); } catch { }
        try { if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; } catch { }
        try { if (fgHook != IntPtr.Zero) UnhookWinEvent(fgHook); if (moveHook != IntPtr.Zero) UnhookWinEvent(moveHook); } catch { }
        try { sys.Dispose(); } catch { }
        base.OnClosed(e);
    }
    protected override void OnDpiChanged(DpiScale o, DpiScale n) { base.OnDpiChanged(o, n); Reposition(); }

    IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) clips.OnClipboardChanged();
        else if (msg == 0x0219 /* WM_DEVICECHANGE */) batt?.DeviceChanged();
        else if (msg == WM_HOTKEY)
        {
            switch (w.ToInt32())
            {
                case 1: CommandHotkey?.Invoke(); break;
                case 2: ScreenshotHotkey?.Invoke(); break;
                case 3: CrosshairHotkey?.Invoke(); break;
                case 4: ReplayHotkey?.Invoke(); break;
                case 5: ClickerHotkey?.Invoke(); break;
                default:
                    int id = w.ToInt32();
                    if (id >= 300) PointHotkey?.Invoke(id - 300);
                    else if (id >= 200) HoldHotkey?.Invoke(id - 200);
                    else if (id >= 100) AppHotkey?.Invoke(id - 100);
                    else if (id >= 10) ProtocolHotkey?.Invoke(id - 10);
                    break;
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    void Reg(int id, string spec, string what)
    {
        if (string.IsNullOrWhiteSpace(spec)) return;
        uint mod = 0x4000; Key? key = null;
        foreach (var part in spec.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            switch (part.ToLowerInvariant())
            {
                case "ctrl": mod |= 2; break;
                case "alt": mod |= 1; break;
                case "shift": mod |= 4; break;
                case "win": mod |= 8; break;
                default: if (Enum.TryParse<Key>(part, true, out var k)) key = k; break;
            }
        if (key == null || !RegisterHotKey(hwnd, id, mod, (uint)KeyInterop.VirtualKeyFromKey(key.Value)))
            Notice?.Invoke($"Не удалось назначить «{spec}» для {what}: сочетание занято или записано неверно (см. настройки).");
    }

    public void ApplySettings()
    {
        if (hwnd != IntPtr.Zero) SetupBattery();
        if (cfg.Hidden) Hide(); else { Show(); Reposition(); }
        monAt = DateTime.MinValue;
        if (!(Custom ? MiniOn("cover") : cfg.MiniCoverShown)) { MiniCoverBox.Visibility = Visibility.Collapsed; MiniCover.Source = null; }
        if (!MiniOn("music")) Eq.Visibility = Visibility.Collapsed;
        RegisterMainHotkeys(); RegisterProtocolHotkeys(); RegisterAppHotkeys(); RegisterHoldHotkeys(); RegisterPointHotkeys();
        MiniDate.Visibility = (Custom ? MiniOn("date") : cfg.ShowDate) ? Visibility.Visible : Visibility.Collapsed;
        MiniClock.Visibility = MiniOn("clock") ? Visibility.Visible : Visibility.Collapsed;
        MiniWx.Visibility = MiniSep.Visibility = cfg.WeatherEnabled && MiniOn("weather") ? Visibility.Visible : Visibility.Collapsed;
        StatsBar.Visibility = StatsOn ? Visibility.Visible : Visibility.Collapsed;
        Body.Height = 352 + StatsExtra;     // растёт вместе с островком, иначе снизу пустая полоса
        if (cfg.WeatherEnabled && (cfg.City != lastWeatherCity || fc == null)) { lastWeatherCity = cfg.City; _ = RefreshWeatherAsync(); }
        ApplyMiniOrder(); ApplyProfile(); BuildCharacter(); ApplyTheme(); RefreshQuick();
        Set(St.Idle);
    }

    /// Левый край окна: центр панели в точке IslandPos (доля ширины экрана), но окно целиком на экране.
    double IslandLeft(System.Drawing.Rectangle b, double winW)
    {
        double x = b.Left + b.Width * Math.Clamp(cfg.IslandPos, 0, 1) - winW / 2;
        return Math.Clamp(x, b.Left, Math.Max(b.Left, b.Right - winW));
    }

    /// Центр панели на экране в пикселях — по нему считается «подлёт» курсора к краю.
    double IslandCenterX(System.Drawing.Rectangle b, double sc) => IslandLeft(b, Width * sc) + Width * sc / 2;

    /// В «Минимализме» рамка обложки повторяет её пропорции: кадр из видео (16:9) виден целиком,
    /// а не обрезается до квадрата. Обложка альбома остаётся квадратной.
    void SizeCover()
    {
        if (!Minimal || MusicCard.ActualHeight <= 0) return;
        // справа от обложки нужно место под название, исполнителя и время — не меньше ~180 px,
        // иначе от названия остаётся «С…», а время налезает само на себя
        double maxH = Math.Min(Math.Max(60, MusicCard.ActualHeight - 28), 236);
        double maxW = Math.Clamp(MusicCard.ActualWidth - 28 - 26 - 180, 90, 300);
        double a = 1;
        if (Cover.Source is ImageSource src && src.Height > 0) a = Math.Clamp(src.Width / src.Height, 0.75, 2.0);
        double h = maxH, w = h * a;
        if (w > maxW) { w = maxW; h = w / a; }
        CoverBox.Width = Math.Round(w); CoverBox.Height = Math.Round(h);
    }

    /// Картинка внутри рамки тоже со скруглёнными углами, а не квадратными.
    void ClipCover()
    {
        double r = CoverBox.CornerRadius.TopLeft;
        CoverBox.Clip = new RectangleGeometry(new Rect(0, 0, CoverBox.ActualWidth, CoverBox.ActualHeight), r, r);
    }

    // Размытый фон считается один раз на обложку в маленькую картинку (160 px) и дальше просто
    // растягивается. Живой эффект размытия пересчитывался в каждом кадре анимации — отсюда лаги.
    ImageSource? blurFor, blurred;

    static ImageSource? Blurred(ImageSource? src)
    {
        if (src == null || src.Height <= 0) return null;
        try
        {
            const int W = 160;
            int H = Math.Max(1, (int)Math.Round(W * src.Height / src.Width));
            var img = new Image
            {
                Source = src, Stretch = Stretch.Fill, Width = W + 48, Height = H + 48, Margin = new Thickness(-24),
                Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 16, KernelType = System.Windows.Media.Effects.KernelType.Gaussian }
            };
            var host = new Grid { Width = W, Height = H, ClipToBounds = true };
            host.Children.Add(img);
            host.Measure(new Size(W, H)); host.Arrange(new Rect(0, 0, W, H));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host); rtb.Freeze();
            return rtb;
        }
        catch { return null; }
    }

    /// Размытая обложка не должна вылезать за скругления карточки.
    void ClipCard()
    {
        double r = TryFindResource("BlockR") is CornerRadius cr ? cr.TopLeft : 18;   // ресурс свежее, чем свойство
        MusicCard.Clip = new RectangleGeometry(new Rect(0, 0, MusicCard.ActualWidth, MusicCard.ActualHeight), r, r);
    }

    // ---------- Поверх всех окон ----------
    // «Поверх всех» в Windows — это общий слой: окно, которое позже само встало поверх
    // (раскладка Snap, перетаскиваемое окно, всплывашки некоторых программ), может перекрыть панель.
    // Поэтому место наверху подтверждается при смене активного окна и раз в полторы секунды.
    WinEventProc? winEventProc;
    IntPtr fgHook, moveHook;
    DateTime nextTop;

    void KeepOnTop()
    {
        if (hwnd == IntPtr.Zero || cfg.Hidden || (fullscreen && cfg.HideInFullscreen)) return;
        if (CaptureToolActive(out var fg))
        {
            // Идёт снимок экрана: панель уже попала в «замороженную» картинку, а сама уходит
            // под окно выделения — не закрывает его и не мешает тянуть рамку и жать кнопки сверху.
            SetWindowPos(hwnd, fg, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            return;
        }
        if (GetWindowRel(hwnd, 3 /* GW_HWNDPREV */) == IntPtr.Zero) return;   // и так на самом верху
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    // ---------- Снимки экрана ----------
    // Программы, которые рисуют поверх экрана окно выделения области.
    static readonly HashSet<string> CaptureTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "ScreenClippingHost", "SnippingTool", "ScreenSketch",          // Win+Shift+S, «Ножницы»
        "ShareX", "Lightshot", "Greenshot", "Snagit32", "SnagitCapture", "flameshot",
        "PicPick", "Gyazo", "Monosnap", "Screenpresso", "Joxi"
    };
    uint fgPidSeen; bool fgPidIsCapture;

    /// Активно окно «поверх всех», которому панель должна уступить: выделение области у программ
    /// для скриншотов или наше собственное (своё выделение области, командная строка, вопрос).
    bool CaptureToolActive(out IntPtr fg)
    {
        fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == hwnd) return false;
        if ((GetWindowLong(fg, GWL_EXSTYLE) & 0x8) == 0) return false;     // не «поверх всех» — уступать незачем
        GetWindowThreadProcessId(fg, out uint pid);
        if (pid == (uint)Environment.ProcessId) return true;
        if (pid != fgPidSeen)
        {
            fgPidSeen = pid;
            try { using var pr = System.Diagnostics.Process.GetProcessById((int)pid); fgPidIsCapture = CaptureTools.Contains(pr.ProcessName); }
            catch { fgPidIsCapture = false; }
        }
        return fgPidIsCapture;
    }

    // ---------- Ширина свёрнутой полоски ----------
    // Полоска ровно по содержимому: что не показано (обложка без музыки, погода выключена,
    // нет персонажа), то и места не занимает. Поля по бокам — только под скругления.
    const double MiniPad = 18;
    double miniTarget;
    DateTime nextFit;

    double MiniWidth()
    {
        double sum = 0;
        foreach (UIElement c in Mini.Children)
        {
            if (ReferenceEquals(c, MiniHello) || c.Visibility == Visibility.Collapsed) continue;
            c.Measure(new Size(double.PositiveInfinity, 34));
            sum += c.DesiredSize.Width;                     // вместе с отступами
        }
        return Math.Ceiling(sum) + 2 * (ShapeHelper.F + MiniPad) + (greetOn ? greetWidth : 0);
    }

    void FitMini()
    {
        if (st != St.Idle || !Always || cardOn || cfg.Hidden) return;
        double w = MiniWidth();
        if (Math.Abs(w - miniTarget) < 1) return;
        miniTarget = w;
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(cfg.ReduceMotion ? 0 : 260))
        { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
    }

    // ---------- Перетаскивание вдоль верхнего края (и на другой монитор) ----------
    // Зажать левой кнопкой пустое место панели и вести: кнопки, ползунки и список работают как раньше,
    // потому что сами забирают нажатие. Двойной клик по пустому месту — обратно в центр.
    // Пока тянем, окно свободно едет за курсором по всем мониторам (может стоять на стыке двух экранов),
    // а после отпускания плавно доезжает целиком на тот экран, где оказалась его середина.
    bool dragArmed, dragging;
    double dragStartX, grabDx;      // grabDx — где внутри окна схватили (доля ширины), чтобы окно не «прыгало» под курсором
    double dragX;                   // текущее положение левого края окна во время переноса, физические пиксели
    EventHandler? settleAnim;

    void Island_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.Handled) return;
        if (e.ClickCount == 2)
        {
            cfg.IslandPos = 0.5; cfg.Save(); SettleTo(TargetLeft(), true);
            e.Handled = true; return;
        }
        StopSettle();
        dragArmed = true; dragging = false;
        dragStartX = Forms.Cursor.Position.X;
        GetWindowRect(hwnd, out var r);
        dragX = r.L;
        grabDx = r.R > r.L ? (dragStartX - r.L) / (r.R - r.L) : 0.5;
        Island.CaptureMouse();
    }

    void Island_MouseMove(object sender, MouseEventArgs e)
    {
        if (!dragArmed) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        if (!dragging && Math.Abs(Forms.Cursor.Position.X - dragStartX) < 5) return;   // мелкое дрожание — это ещё клик
        dragging = true;
        lastInside = DateTime.Now;
        DragPlace();
    }

    /// Ставит окно под курсор. Ограничение только одно — не уехать за край всего рабочего стола.
    void DragPlace()
    {
        var cur = Forms.Cursor.Position;
        GetWindowRect(hwnd, out var r);
        double winW = Math.Max(1, r.R - r.L);
        double x = cur.X - grabDx * winW;
        var all = Forms.Screen.AllScreens;
        // экран, на котором сейчас середина панели: на нём панель и прижимается к верху
        int ci = (int)Math.Round(x + winW / 2);
        int idx = Array.FindIndex(all, m => ci >= m.Bounds.Left && ci < m.Bounds.Right);
        if (idx < 0) idx = Array.IndexOf(all, Forms.Screen.FromPoint(cur));
        if (idx < 0) idx = 0;
        var b = all[idx].Bounds;
        // крайние положения: левый край самого левого экрана и правый край самого правого,
        // но окно не должно повиснуть в «дыре», где у соседнего экрана нет такой высоты — поэтому
        // ограничиваем по объединению экранов по горизонтали
        int vl = all.Min(m => m.Bounds.Left), vr = all.Max(m => m.Bounds.Right);
        x = Math.Clamp(x, vl, Math.Max(vl, vr - winW));
        // рядом с серединой экрана панель «прилипает» к центру — так её легко вернуть ровно
        double centre = b.Left + b.Width / 2.0;
        if (Math.Abs(x + winW / 2 - centre) < 40 * VisualTreeHelper.GetDpi(this).DpiScaleX) x = centre - winW / 2;
        dragX = x;
        if (cfg.MonitorIndex != idx) { cfg.MonitorIndex = idx; monBounds = b; }
        cfg.IslandPos = Math.Clamp((x + winW / 2 - b.Left) / b.Width, 0, 1);
        SetWindowPos(hwnd, HWND_TOPMOST, (int)Math.Round(x), b.Top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    void Island_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || !dragArmed) return;
        bool moved = dragging;
        if (moved) e.Handled = true;
        EndDrag();
        if (!moved && st != St.Open)
        {
            hoverBlocked = false; cardUntil = DateTime.MinValue;
            Set(St.Open);                                   // простой клик по свёрнутой панели — раскрыть
            e.Handled = true;
        }
    }

    void EndDrag()
    {
        bool moved = dragging;
        // Панель только что перенесли и курсор стоит на ней — не раскрываем сразу после переноса;
        // раскроется кликом или когда курсор уйдёт и вернётся.
        if (moved) { hoverBlocked = true; hoverSince = null; }
        dragArmed = dragging = false;
        if (Island.IsMouseCaptured) Island.ReleaseMouseCapture();
        if (moved)
        {
            // если панель стоит на стыке экранов — мягко доводим её целиком на свой экран
            var b = CurrentScreen();
            GetWindowRect(hwnd, out var r);
            double winW = Math.Max(1, r.R - r.L);
            double min = (winW / 2) / b.Width, max = 1 - min;
            cfg.IslandPos = min >= max ? 0.5 : Math.Clamp(cfg.IslandPos, min, max);
            cfg.Save();
            SettleTo(TargetLeft(), false);
        }
    }

    System.Drawing.Rectangle CurrentScreen()
    {
        var all = Forms.Screen.AllScreens;
        return all[Math.Clamp(cfg.MonitorIndex, 0, all.Length - 1)].Bounds;
    }

    int TargetLeft()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return (int)Math.Round(IslandLeft(CurrentScreen(), Width * dpi));
    }

    void StopSettle()
    {
        if (settleAnim != null) { CompositionTarget.Rendering -= settleAnim; settleAnim = null; }
    }

    /// Плавно доводит окно по горизонтали до нужного места (около 0,18 с, с замедлением в конце).
    void SettleTo(int target, bool fromCurrent)
    {
        StopSettle();
        GetWindowRect(hwnd, out var r);
        double from = r.L, top = CurrentScreen().Top;
        if (Math.Abs(from - target) < 1 || cfg.ReduceMotion) { Reposition(); return; }
        var t0 = DateTime.Now;
        settleAnim = (_, _) =>
        {
            double k = Math.Min(1, (DateTime.Now - t0).TotalMilliseconds / 180);
            double e = 1 - Math.Pow(1 - k, 3);
            int x = (int)Math.Round(from + (target - from) * e);
            SetWindowPos(hwnd, HWND_TOPMOST, x, (int)top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
            if (k >= 1) { StopSettle(); Reposition(); }
        };
        CompositionTarget.Rendering += settleAnim;
    }

    void Reposition()
    {
        if (dragging) { DragPlace(); return; }       // во время переноса окно ведёт курсор
        if (settleAnim != null) return;              // и не мешаем плавной доводке
        var all = Forms.Screen.AllScreens;
        var s = all[Math.Clamp(cfg.MonitorIndex, 0, all.Length - 1)];
        for (int pass = 0; pass < 2; pass++)
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int x = (int)Math.Round(IslandLeft(s.Bounds, Width * dpi));
            SetWindowPos(hwnd, HWND_TOPMOST, x, s.Bounds.Top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    // «пт, 31 окт»
    static string DateText(DateTime d)
    {
        var ci = CultureInfo.CurrentCulture;
        return ci.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek).TrimEnd('.') + ", " + d.Day + " " + ci.DateTimeFormat.AbbreviatedMonthGenitiveNames[d.Month - 1].TrimEnd('.');
    }

    // ---------- Заряд мыши и геймпада ----------
    BatteryService? batt;
    readonly HashSet<string> lowWarned = new();
    readonly Dictionary<string, BatteryService.Item> battPrev = new();

    /// Карточка про заряд: на свёрнутой панели — всплывающей карточкой, иначе — уведомлением Windows.
    void BattCard(string icon, string title, string sub)
    {
        if (ShowCard(icon, title, sub, null, 5)) return;
        if (st == St.Open) return;                       // панель и так открыта — чип с зарядом виден
        try { ((App)Application.Current).Toast(title + " — " + sub); } catch { }
    }

    void SetupBattery()
    {
        if (!cfg.BatteryEnabled) { batt?.Dispose(); batt = null; BattPanel.Visibility = Visibility.Collapsed; RenderMiniBattery(Array.Empty<BatteryService.Item>()); return; }
        if (batt != null) { RenderBattery(batt.Items); return; }
        batt = new BatteryService();
        batt.Updated += items => Dispatcher.BeginInvoke(() => { try { RenderBattery(items); } catch { } });
    }

    void RenderBattery(IReadOnlyList<BatteryService.Item> items)
    {
        BattPanel.Children.Clear();
        RenderMiniBattery(items);
        if (!cfg.BatteryEnabled || items.Count == 0) { BattPanel.Visibility = Visibility.Collapsed; return; }
        foreach (var it in items.OrderBy(i => i.Kind).Take(4))
        {
            bool low = it.Percent <= 15 && !it.Charging;
            var fg = low ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) : null;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var icon = new TextBlock
            {
                Text = it.Kind switch { BatteryService.Kind.Mouse => "\uE962", BatteryService.Kind.Keyboard => "\uE765", BatteryService.Kind.Headset => "\uE7F6", _ => "\uE7FC" },
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75, Margin = new Thickness(0, 0, 6, 0)
            };
            var txt = new TextBlock { Text = it.Percent + "%", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            if (fg != null) { icon.Foreground = fg; txt.Foreground = fg; }
            row.Children.Add(icon); row.Children.Add(txt);
            if (it.Charging)
                row.Children.Add(new TextBlock
                {
                    Text = "\uE945", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x7C, 0xE0, 0x8A)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0)
                });
            var chip = new Border
            {
                Child = row, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(3, 0, 3, 0),
                ToolTip = it.Name + ": " + it.Percent + "%" + (it.Charging ? (L.En ? " (charging)" : " (заряжается)") : "")
            };
            chip.SetResourceReference(Border.BackgroundProperty, "SoftBg");
            BattPanel.Children.Add(chip);
            // разок предупреждаем, когда заряд совсем кончается
            if (it.Percent <= 10 && !it.Charging && lowWarned.Add(it.Name)) BattCard("🪫", (L.En ? "Battery low: " : "Садится батарея: ") + it.Name, it.Percent + "%");
            if (it.Percent > 20) lowWarned.Remove(it.Name);
            // поставили на зарядку / зарядились до 100% — всплывающая карточка
            if (battPrev.TryGetValue(it.Name, out var was))
            {
                if (it.Charging && !was.Charging)
                    BattCard("⚡", (L.En ? "Charging: " : "Заряжается: ") + it.Name, it.Percent + "%");
                else if (it.Percent >= 100 && was.Percent < 100)
                    BattCard("🔋", (L.En ? "Fully charged: " : "Заряжено: ") + it.Name, "100%");
            }
        }
        // помним и пропавшие на время устройства: при перетыкании кабеля наушники на пару секунд исчезают,
        // и без этого «поставили на зарядку» не с чем было бы сравнить
        foreach (var it in items) battPrev[it.Name] = it;
        BattPanel.Visibility = Visibility.Visible;
    }

    /// Свёрнутый остров: маленькие значки с процентами справа, после погоды.
    void RenderMiniBattery(IReadOnlyList<BatteryService.Item> items)
    {
        MiniBatt.Children.Clear();
        bool on = cfg.BatteryEnabled && cfg.MiniBattery && items.Count > 0;
        if (on)
        {
            bool first = true;
            foreach (var it in items.OrderBy(i => i.Kind).Take(4))
            {
                bool low = it.Percent <= 15 && !it.Charging;
                Brush? red = low ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) : null;
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(first ? 0 : 10, 0, 0, 0) };
                var icon = new TextBlock
                {
                    Text = it.Kind switch { BatteryService.Kind.Mouse => "\uE962", BatteryService.Kind.Keyboard => "\uE765", BatteryService.Kind.Headset => "\uE7F6", _ => "\uE7FC" },
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Opacity = 0.7,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 5, 0)
                };
                var txt = new TextBlock { Text = it.Percent + "%", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                if (red != null) { icon.Foreground = red; txt.Foreground = red; } else txt.Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xCB, 0xD8));
                row.Children.Add(icon); row.Children.Add(txt);
                if (it.Charging)
                    row.Children.Add(new TextBlock
                    {
                        Text = "\uE945", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x7C, 0xE0, 0x8A)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 1, 0, 0)
                    });
                row.ToolTip = it.Name + ": " + it.Percent + "%";
                MiniBatt.Children.Add(row);
                first = false;
            }
        }
        MiniBatt.Visibility = MiniBattSep.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        FitMini();
    }

    /// Время и полная дата сверху главной: «14:31  четверг, 12 ноября», справа погода.
    void UpdateHomeClock(DateTime now)
    {
        var f = CultureInfo.CurrentCulture.DateTimeFormat;
        HomeTime.Text = now.ToString("HH:mm");
        HomeDate.Text = f.GetDayName(now.DayOfWeek) + ", " + now.Day + " " + f.MonthGenitiveNames[now.Month - 1];
        HomeWx.Text = cfg.WeatherEnabled ? MiniWx.Text : "";
    }

    static double IdleSeconds()
    {
        var i = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref i) ? (Environment.TickCount - (int)i.dwTime) / 1000.0 : 0;
    }

    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public uint cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public int l, t, r, b; public IntPtr lParam; }
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
    /// Панель задач скрывается сама? Тогда развёрнутое окно тоже закрывает весь экран, и это ещё не «полный экран».
    static bool TaskbarAutoHide()
    {
        var d = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
        return ((ulong)SHAppBarMessage(4 /* ABM_GETSTATE */, ref d) & 1) != 0;
    }

    // Полноэкранным считаем окно другой программы, закрывающее весь монитор острова (вместе с местом под панель задач).
    // Смотрим не только активное окно, но и то, что лежит поверх середины этого монитора: тогда клик по второму
    // монитору не «будит» остров, пока на его мониторе идёт видео во весь экран.
    bool DetectFullscreen()
    {
        try
        {
            var all = Forms.Screen.AllScreens;
            var target = all[Math.Clamp(cfg.MonitorIndex, 0, all.Length - 1)].Bounds;
            if (IsFullscreenOn(GetForegroundWindow(), target, true)) return true;
            var mid = WindowFromPoint(new POINTI { X = target.Left + target.Width / 2, Y = target.Top + target.Height / 2 });
            return IsFullscreenOn(GetAncestor(mid, 2), target, false);
        }
        catch { return false; }
    }

    bool IsFullscreenOn(IntPtr h, System.Drawing.Rectangle target, bool foreground)
    {
        if (h == IntPtr.Zero || h == hwnd || IsIconic(h)) return false;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == (uint)Environment.ProcessId) return false;
        var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64);
        if (sb.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (Forms.Screen.FromHandle(h).Bounds != target) return false;
        GetWindowRect(h, out var r);
        bool covers = r.L <= target.Left && r.T <= target.Top && r.R >= target.Right && r.B >= target.Bottom;
        if (covers)
        {
            // окно без заголовка во весь экран — точно полноэкранное; с заголовком (Firefox так делает) —
            // если оно не просто развёрнуто (развёрнутое закрывает весь экран только при скрытой панели задач)
            bool caption = (GetWindowLong(h, -16) & 0x00C00000) == 0x00C00000;
            if (!caption || !IsZoomed(h) || !TaskbarAutoHide()) return true;
            return foreground && SHQueryUserNotificationState(out var s2) == 0 && s2 is 2 or 3;
        }
        // полноэкранный Direct3D без «честного» размера окна
        return foreground && SHQueryUserNotificationState(out var s3) == 0 && s3 == 3;
    }

    readonly ShakeCursor shake = new();
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINTI pt; }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
    [StructLayout(LayoutKind.Sequential)] struct RECTC { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetClipCursor(out RECTC r);

    static readonly HashSet<string> VideoApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "firefox", "chrome", "msedge", "opera", "opera_gx", "brave", "browser", "vivaldi", "yandex", "arc", "zen", "librewolf", "waterfox",
        "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayermini", "potplayermini64", "mpv", "wmplayer", "video.ui", "telegram", "discord"
    };

    /// Курсор не трогаем в играх: курсор спрятан или заперт в окне, полноэкранный Direct3D,
    /// или на весь монитор открыто что-то кроме браузера/видеоплеера. Полноэкранное видео в браузере — можно.
    bool ShakeBlocked()
    {
        try
        {
            var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            if (GetCursorInfo(ref ci) && (ci.flags & 1) == 0) return true;            // курсор скрыт
            if (GetClipCursor(out var c))
            {
                var v = Forms.SystemInformation.VirtualScreen;
                if (c.L > v.Left || c.T > v.Top || c.R < v.Right || c.B < v.Bottom) return true;   // курсор заперт в окне игры
            }
            if (SHQueryUserNotificationState(out var q) == 0 && q == 3) return true;          // эксклюзивный полноэкранный Direct3D
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != hwnd)
            {
                GetWindowRect(fg, out var r);
                var m = Forms.Screen.FromHandle(fg).Bounds;
                if (r.L <= m.Left && r.T <= m.Top && r.R >= m.Right && r.B >= m.Bottom)
                {
                    GetWindowThreadProcessId(fg, out var pid);
                    string name = "";
                    try { using var pr = System.Diagnostics.Process.GetProcessById((int)pid); name = pr.ProcessName; } catch { }
                    if (!VideoApps.Contains(name)) return true;                            // на весь экран, но не браузер/плеер — скорее игра
                }
            }
        }
        catch { }
        return false;
    }

    IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)0x200 && cfg.ShakeToFind)
        {
            try { var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam); shake.Feed(m.X, m.Y); } catch { }
        }
        // только нажатия: левая, правая, средняя кнопка
        if (nCode >= 0 && st == St.Open && (wParam == (IntPtr)0x201 || wParam == (IntPtr)0x204 || wParam == (IntPtr)0x207))
        {
            var d = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            int x = d.X, y = d.Y;
            Dispatcher.InvokeAsync(() => ClickedAt(x, y));
        }
        return CallNextHookEx(mouseHook, nCode, wParam, lParam);
    }

    /// Клик где-то на экране: если мимо раскрытой панели — сворачиваем сразу, не дожидаясь ухода курсора.
    void ClickedAt(int x, int y)
    {
        if (st != St.Open || Held || menuOpen) return;
        if (InIsland(x, y)) return;
        // клик по своему же окну (меню, выпадающий список, настройки) — это не «мимо»
        var w = WindowFromPoint(new POINTI { X = x, Y = y });
        if (w != IntPtr.Zero)
        {
            GetWindowThreadProcessId(GetAncestor(w, 2), out var pid);
            if (pid == (uint)Environment.ProcessId) return;
        }
        Set(St.Idle, true);
    }

    bool OwnWindowAt(int x, int y)
    {
        var w = WindowFromPoint(new POINTI { X = x, Y = y });
        if (w == IntPtr.Zero) return false;
        GetWindowThreadProcessId(GetAncestor(w, 2), out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    bool InIsland(double x, double y)
    {
        if (!Island.IsVisible) return false;
        double sc = VisualTreeHelper.GetDpi(this).DpiScaleX, m = 6 * sc;
        var tl = Island.PointToScreen(new Point(0, 0));
        var br = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
        return x >= tl.X - m && x <= br.X + m && y >= tl.Y - 3 * sc && y <= br.Y + m;
    }

    // ---------- Основной цикл ----------
    int lastTimerSec = -1;

    // 30 кадров в секунду нужны только когда на панели живёт персонаж; в остальных случаях реже.
    void PaceTick()
    {
        bool wave = Wave && st != St.Open;
        int ms = cfg.Hidden ? 250
               : st == St.Open ? 33
               : fullscreen ? 100
               : (cfg.CharacterEnabled || wave) ? 33 : 60;
        if ((int)timer.Interval.TotalMilliseconds != ms) timer.Interval = TimeSpan.FromMilliseconds(ms);
    }

    void Tick()
    {
        var now = DateTime.Now;
        PaceTick();
        if (now.Minute != lastMinute || now.Day != lastDay)
        {
            lastMinute = now.Minute; lastDay = now.Day;
            MiniClock.Text = now.ToString("HH:mm");
            MiniDate.Text = DateText(now);
            UpdateHomeClock(now);
        }
        if (cfg.Hidden) return;

        if (now >= nextFsCheck)
        {
            nextFsCheck = now.AddMilliseconds(500);
            bool f = cfg.HideInFullscreen && DetectFullscreen();
            if (f != fullscreen) { fullscreen = f; if (st == St.Idle) Set(St.Idle); }
        }

        if (now >= monAt)
        {
            monAt = now.AddSeconds(1);
            var all = Forms.Screen.AllScreens;
            monBounds = all[Math.Clamp(cfg.MonitorIndex, 0, all.Length - 1)].Bounds;
        }
        var b = monBounds;
        var p = Forms.Cursor.Position;
        double sc = VisualTreeHelper.GetDpi(this).DpiScaleX, cx = IslandCenterX(b, sc);
        bool inEdge = p.Y <= b.Top + 2 && p.Y >= b.Top - 1 && Math.Abs(p.X - cx) < 150 * sc;
        var tl = Island.PointToScreen(new Point(0, 0));
        var br = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
        double m = 6 * sc;
        bool inWin = p.X >= tl.X - m && p.X <= br.X + m && p.Y >= tl.Y - 3 * sc && p.Y <= br.Y + m;

        // Клик (любой кнопкой мыши) мимо раскрытого острова закрывает его сразу, без анимации.
        bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;
        if (down && !mouseWasDown && st == St.Open && !inWin && !Held && !menuOpen && !OwnWindowAt(p.X, p.Y))   // запасной путь: Windows иногда молча снимает перехватчик
        {
            mouseWasDown = true;
            Set(St.Idle, true);
            return;
        }
        mouseWasDown = down;

        switch (st)
        {
            case St.Idle:
                if (cardOn)
                {
                    bool onActions = false;
                    if (CardActions.IsVisible && CardActions.Children.Count > 0)
                    {
                        var a0 = CardActions.PointToScreen(new Point(0, 0));
                        var a1 = CardActions.PointToScreen(new Point(CardActions.ActualWidth, CardActions.ActualHeight));
                        onActions = p.X >= a0.X - 6 && p.X <= a1.X + 6 && p.Y >= a0.Y - 6 && p.Y <= a1.Y + 6;
                    }
                    if (inWin && !onActions)
                    {
                        hoverSince ??= now;
                        if ((now - hoverSince.Value).TotalMilliseconds > 250) { cardUntil = DateTime.MinValue; Set(St.Open); }
                    }
                    else { hoverSince = null; if (inWin) cardUntil = now.AddSeconds(1.5); }
                }
                else if (Always)
                {
                    if (WantsOpen(now, inWin, new Point(p.X, p.Y), down, sc, Math.Clamp(cfg.HoverOpenMs, 120, 2000))) Set(St.Open);
                }
                else if (inEdge || inWin) Set(St.Peek);
                break;
            case St.Peek:
                if (WantsOpen(now, inWin, new Point(p.X, p.Y), down, sc, Math.Clamp(cfg.HoverOpenMs, 120, 2000))) Set(St.Open);
                else if (!inEdge && !inWin && (now - since).TotalMilliseconds > cfg.CollapseDelayMs) Set(St.Idle);
                break;
            case St.Open:
                // Раньше панель держалась открытой, пока у любой её кнопки был фокус клавиатуры —
                // а фокус остаётся после любого клика по вкладке или плитке. Теперь держит только
                // набор текста (поле ввода в фокусе и печатали недавно) и зажатый ползунок.
                // печатают — держим, но недолго после последней клавиши, если курсор ушёл
                bool typing = IsActive && Keyboard.FocusedElement is TextBox && Body.IsKeyboardFocusWithin
                              && (now - lastTyping).TotalSeconds < 4;
                // зажатый ползунок держит, только пока кнопка мыши действительно нажата:
                // WPF иногда оставляет «захват» у элемента после клика, и панель переставала сворачиваться
                bool holding = Mouse.Captured != null && !dragArmed && (GetAsyncKeyState(0x01) & 0x8000) != 0;
                if (inWin || Held || menuOpen || typing || holding) lastInside = now;
                else if ((now - lastInside).TotalMilliseconds > cfg.CollapseDelayMs) Set(St.Idle);
                break;
        }

        if (now >= nextFit) { nextFit = now.AddMilliseconds(400); FitMini(); }
        if (now >= nextTop) { nextTop = now.AddMilliseconds(1500); KeepOnTop(); }

        if (greetOn && (now > greetUntil || st == St.Open))
        {
            greetOn = false;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(cfg.ReduceMotion ? 0 : 200));
            fade.Completed += (_, _) => { if (!greetOn) MiniHello.Visibility = Visibility.Collapsed; };
            MiniHello.BeginAnimation(OpacityProperty, fade);
            if (st == St.Idle) Set(St.Idle);
        }

        if (cardOn && now > cardUntil)
        {
            cardOn = false; ToastCard.Visibility = Visibility.Collapsed; CardActions.Children.Clear();
            if (st == St.Idle) Set(St.Idle);
        }

        if (now >= nextMediaPoll) { nextMediaPoll = now.AddSeconds(3); media.Poll(); }
        if (st == St.Open && now >= nextMediaUi) { nextMediaUi = now.AddMilliseconds(400); UpdateProgress(); }
        if (st == St.Open && mixOpen && now >= nextMix) { nextMix = now.AddSeconds(2); SyncMixer(); }
        if (st == St.Open && StatsOn && PageControl.Visibility == Visibility.Visible && now >= nextStats)
        { nextStats = now.AddSeconds(1); UpdateStats(); }

        if (tEnd != null)
        {
            var rem = tEnd.Value - now;
            if (rem <= TimeSpan.Zero)
            {
                tEnd = null; TimerBtn.Content = "Старт"; UpdateTimerUi(tTotal);
                Notice?.Invoke("⏲ Таймер завершён");
                System.Media.SystemSounds.Asterisk.Play(); SetMood(Mood.Happy, 4);
            }
            else if (rem.Seconds != lastTimerSec) { lastTimerSec = rem.Seconds; UpdateTimerUi(rem); }
        }

        UpdateWave();

        if (cfg.CharacterEnabled && st == St.Idle)
        {
            var mood = IdleSeconds() > 300 ? Mood.Sleep : (moodOverride != null && now < moodUntil) ? moodOverride.Value : mediaPlaying ? Mood.Music : Mood.Normal;
            miniC?.Tick(mood, cfg.ReduceMotion, p);
        }
    }

    // quick = true: без анимации (мгновенно), для «экстренного» закрытия кликом мимо острова
    void Set(St s, bool quick = false)
    {
        if (s == St.Open && st != St.Open) batt?.RefreshSoon();
        st = s; since = lastInside = DateTime.Now; hoverSince = null;
        bool open = s == St.Open, always = Always, rm = cfg.ReduceMotion || quick;
        double w, h, o = 1;
        Rendering(open);
        if (open) { cardOn = false; w = 700; h = 382 + StatsExtra; }
        else if (cardOn) { w = 480; h = 80; }
        else if (always) { w = MiniWidth(); miniTarget = w; h = 34; }
        else if (s == St.Peek) { w = 150; h = 16; }
        else { w = 120; h = 3; o = fullscreen ? 0 : 0.35; }

        // Раскрытие — пружиной (быстрый старт, мягкая доводка), сворачивание — плавным торможением.
        var dur = TimeSpan.FromMilliseconds(rm ? 0 : open ? 420 : 280);
        IEasingFunction ease = open ? new SpringEase() : new QuinticEase { EasingMode = EasingMode.EaseOut };
        double wh = h + (open ? 40 : 0) + (Wave ? 22 : 0);
        if (wh > Height) Height = wh;
        var ha = new DoubleAnimation(h, dur) { EasingFunction = ease };
        ha.Completed += (_, _) => { if (st == s) Height = wh; };
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
        Island.BeginAnimation(HeightProperty, ha);
        Island.BeginAnimation(OpacityProperty, new DoubleAnimation(o, dur));

        var fast = TimeSpan.FromMilliseconds(rm ? 0 : 130);
        var delay = TimeSpan.FromMilliseconds(rm ? 0 : 50);
        if (open)
        {
            ToastCard.Visibility = Visibility.Collapsed;
            hiInit = false;
            SyncVolume(); RefreshCurrentPage(); UpdateHomeClock(DateTime.Now);
            Body.Visibility = Visibility.Visible;
            // На время анимации содержимое рисуется один раз в картинку, и масштабируется уже она:
            // раньше в каждом кадре заново перерисовывался весь текст, обложки и ползунки.
            if (!rm) Body.CacheMode = new BitmapCache { RenderAtScale = VisualTreeHelper.GetDpi(this).DpiScaleX, SnapsToDevicePixels = true };
            Body.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(rm ? 0 : 170)) { BeginTime = delay });
            var sa = new DoubleAnimation(1, dur) { EasingFunction = ease };
            sa.Completed += (_, _) => { if (st == St.Open) Body.CacheMode = null; };
            BodyScale.BeginAnimation(ScaleTransform.ScaleXProperty, sa);
            BodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, sa);
            var mf = new DoubleAnimation(0, fast);
            mf.Completed += (_, _) => { if (st == St.Open) Mini.Visibility = Visibility.Collapsed; };
            Mini.BeginAnimation(OpacityProperty, mf);
        }
        else
        {
            if (!rm && Body.Visibility == Visibility.Visible)
                Body.CacheMode = new BitmapCache { RenderAtScale = VisualTreeHelper.GetDpi(this).DpiScaleX, SnapsToDevicePixels = true };
            var fade = new DoubleAnimation(0, fast);
            fade.Completed += (_, _) => { if (st != St.Open) { Body.Visibility = Visibility.Collapsed; Body.CacheMode = null; } };
            Body.BeginAnimation(OpacityProperty, fade);
            var ss = new DoubleAnimation(0.96, fast);
            BodyScale.BeginAnimation(ScaleTransform.ScaleXProperty, ss);
            BodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, ss);
            if (mixOpen) { mixOpen = false; MixPanel.Visibility = Visibility.Collapsed; MixPanel.Children.Clear(); mixRows.Clear(); mixer.Dispose(); }
            ToastCard.Visibility = cardOn ? Visibility.Visible : Visibility.Collapsed;
            Mini.Visibility = !cardOn && always ? Visibility.Visible : Visibility.Collapsed;
            Mini.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(rm ? 0 : 220)) { BeginTime = delay });
        }
    }

    DateTime lastTyping;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && st == St.Open && !menuOpen && holds == 0)
        {
            Set(St.Idle, true); e.Handled = true; return;     // Esc — свернуть сразу
        }
        lastTyping = DateTime.Now;
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is TextBox) lastTyping = DateTime.Now;   // щёлкнули в поле — сейчас будут печатать
        base.OnPreviewGotKeyboardFocus(e);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (st == St.Open) Activate();
        base.OnPreviewMouseDown(e);
    }

    // ---------- Карточки-уведомления ----------
    public bool ShowCard(string icon, string title, string sub, (string label, Action? act)[]? actions, double secs)
    {
        if (cfg.Hidden || !Always || st == St.Open) return false;
        CardIconBox.Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
        CardIcon.Text = icon; CardTitle.Text = title; CardSub.Text = sub;
        CardSub.Visibility = sub.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        CardActions.Children.Clear();
        if (actions != null)
            foreach (var (label, act) in actions)
            {
                var btn = new Button { Content = label, Style = (Style)FindResource("Card"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
                btn.Click += (_, _) => { act?.Invoke(); cardUntil = DateTime.MinValue; };
                CardActions.Children.Add(btn);
            }
        cardUntil = DateTime.Now.AddSeconds(actions is { Length: > 0 } ? Math.Max(secs, 15) : secs);
        bool was = cardOn; cardOn = true;
        if (!was || st != St.Idle) Set(St.Idle);
        else { ToastCard.Visibility = Visibility.Visible; Mini.Visibility = Visibility.Collapsed; }
        return true;
    }

    string mainSig = "";
    void RegisterMainHotkeys()
    {
        if (hwnd == IntPtr.Zero) return;
        var sig = cfg.CommandHotkey + "|" + cfg.ScreenshotHotkey + "|" + cfg.CrosshairHotkey + "|" + cfg.ReplayHotkey + "|" + cfg.ClickerHotkey;
        if (sig == mainSig) return;
        mainSig = sig;
        UnregisterHotKey(hwnd, 1); UnregisterHotKey(hwnd, 2); UnregisterHotKey(hwnd, 3); UnregisterHotKey(hwnd, 4); UnregisterHotKey(hwnd, 5);
        Reg(1, cfg.CommandHotkey, "быстрых команд");
        Reg(2, cfg.ScreenshotHotkey, "снимка экрана");
        Reg(3, cfg.CrosshairHotkey, "прицела");
        Reg(4, cfg.ReplayHotkey, "сохранения отката");
        Reg(5, cfg.ClickerHotkey, "автокликера");
    }

    void RegisterHoldHotkeys()
    {
        if (hwnd == IntPtr.Zero) return;
        var sig = string.Join("|", cfg.HoldKeys.Select(a => a.Hotkey));
        if (sig == holdSig) return;
        holdSig = sig;
        for (int i = 0; i < holdHotkeys; i++) UnregisterHotKey(hwnd, 200 + i);
        holdHotkeys = 0;
        for (int i = 0; i < cfg.HoldKeys.Count; i++)
        {
            var hk = cfg.HoldKeys[i].Hotkey;
            if (string.IsNullOrWhiteSpace(hk)) continue;
            Reg(200 + i, hk, $"залипания клавиши {cfg.HoldKeys[i].Key}");
            holdHotkeys = i + 1;
        }
    }

    void RegisterPointHotkeys()
    {
        if (hwnd == IntPtr.Zero) return;
        var sig = string.Join("|", cfg.PointClicks.Select(a => a.Hotkey));
        if (sig == pointSig) return;
        pointSig = sig;
        for (int i = 0; i < pointHotkeys; i++) UnregisterHotKey(hwnd, 300 + i);
        pointHotkeys = 0;
        for (int i = 0; i < cfg.PointClicks.Count && i < 90; i++)
        {
            var hk = cfg.PointClicks[i].Hotkey;
            if (string.IsNullOrWhiteSpace(hk)) continue;
            var nm = string.IsNullOrWhiteSpace(cfg.PointClicks[i].Name) ? $"{cfg.PointClicks[i].X}, {cfg.PointClicks[i].Y}" : cfg.PointClicks[i].Name;
            Reg(300 + i, hk, $"клика в точку «{nm}»");
            pointHotkeys = i + 1;
        }
    }

    void RegisterAppHotkeys()
    {
        if (hwnd == IntPtr.Zero) return;
        var sig = string.Join("|", cfg.AppHotkeys.Select(a => a.Hotkey));
        if (sig == appSig) return;
        appSig = sig;
        for (int i = 0; i < appHotkeys; i++) UnregisterHotKey(hwnd, 100 + i);
        appHotkeys = 0;
        for (int i = 0; i < cfg.AppHotkeys.Count; i++)
        {
            var hk = cfg.AppHotkeys[i].Hotkey;
            if (string.IsNullOrWhiteSpace(hk)) continue;
            var nm = string.IsNullOrWhiteSpace(cfg.AppHotkeys[i].Name) ? cfg.AppHotkeys[i].Command : cfg.AppHotkeys[i].Name;
            Reg(100 + i, hk, $"запуска «{nm}»");
            appHotkeys = i + 1;
        }
    }

    void RegisterProtocolHotkeys()
    {
        if (hwnd == IntPtr.Zero) return;
        var sig = string.Join("|", cfg.Protocols.Select(p => p.Hotkey));
        if (sig == protoSig) return;
        protoSig = sig;
        for (int i = 0; i < protoHotkeys; i++) UnregisterHotKey(hwnd, 10 + i);
        protoHotkeys = 0;
        for (int i = 0; i < cfg.Protocols.Count; i++)
        {
            var hk = cfg.Protocols[i].Hotkey;
            if (string.IsNullOrWhiteSpace(hk)) continue;
            Reg(10 + i, hk, $"протокола «{cfg.Protocols[i].Name}»");
            protoHotkeys = i + 1;
        }
    }

    /// Приветствие при запуске: текст рядом с персонажем, панель на это время шире.
    public void ShowGreeting()
    {
        var text = (cfg.GreetingText ?? "").Trim();
        if (MinimalLayout || !MiniOn("char") || !cfg.GreetingEnabled || text.Length == 0 || cfg.Hidden || !Always || st == St.Open || cardOn) return;

        MiniHello.Text = text;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(MiniHello.FontFamily, MiniHello.FontStyle, MiniHello.FontWeight, MiniHello.FontStretch),
            MiniHello.FontSize, Brushes.White, dpi);
        greetWidth = Math.Ceiling(ft.Width) + 14;      // + отступ справа от текста

        greetOn = true;
        greetUntil = DateTime.Now.AddSeconds(Math.Clamp(cfg.GreetingSeconds, 2, 60));
        MiniHello.Visibility = Visibility.Visible;
        MiniHello.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(cfg.ReduceMotion ? 0 : 260)));
        SetMood(Mood.Happy, 3);                        // персонаж «улыбается» первые секунды
        Set(St.Idle);
    }

    public bool ShowText(string text, double secs) => ShowCard("⬇", text, "", null, secs);

    // ---------- Персонаж, тема, настроение ----------
    void BuildCharacter()
    {
        UIElement? a = null;
        if (cfg.Character == "Photo" && PhotoHead.Exists) a = new PhotoHead(28, PhotoParams.From(cfg));
        else if (cfg.Character == "Block" || cfg.Character == "Photo") a = new BlockHead();
        else if (cfg.Character == "Cat") a = new CatFace();
        else if (cfg.Character == "Eyes") a = new CharacterEyes();
        MiniChar.Content = a; miniC = a as ICharacter;
        MiniChar.Visibility = a == null || !MiniOn("char") ? Visibility.Collapsed : Visibility.Visible;
    }

    static readonly (string name, string bg, string accent)[] Themes =
    {
        ("Night", "#08080B", "#8FA8FF"), ("Ocean", "#06111A", "#6FD3E8"),
        ("Violet", "#0D0715", "#C69CFF"), ("Rose", "#150910", "#FF9EC0")
    };

    /// «Свой» профиль: вид (цвета, форма) берётся из выбранной основы, а состав — из «пазлов».
    string Profile => cfg.UiProfile;
    bool Custom => Profile == "Custom";
    string Look => Custom ? cfg.CustomBase : Profile;
    bool Modern => Look != "Classic";
    bool Amber => Look == "Amber";
    /// «Минимализм»: только самое нужное — без персонажа, приветствия, подсветки, волны,
    /// полоски нагрузки, инструментов и редких вкладок. Всё это возвращается сменой профиля.
    bool Minimal => Look == "Minimal";
    bool MinimalLayout => Profile == "Minimal";

    List<(string key, bool on)> MiniParts => Custom ? Puzzle.Parse(cfg.CustomMini, Puzzle.MiniDefault)
        : Puzzle.Parse("char,cover,clock,date,weather,music", Puzzle.MiniDefault);
    /// Можно ли показывать кусочек свёрнутой полоски (в профиле «Свой» решает пазл).
    bool MiniOn(string key) => !Custom || MiniParts.Any(p => p.key == key && p.on);
    bool Wave => cfg.WaveBottom && !Minimal;
    bool StatsOn => cfg.StatsEnabled;
    void Reshape()
    {
        double w = Island.ActualWidth, h = Island.ActualHeight;
        if (w <= 0 || h <= 0) return;
        ShapePath.Data = GlowPath.Data = ShapeHelper.Outer(w, h, waveAmp, wavePhase);
        Clipper.Clip = ShapeHelper.Inner(w, h);
    }

    /// Низ островка «дышит» по громкости того, что играет. Только в новом профиле и в свёрнутом виде.
    void UpdateWave()
    {
        if (!Wave || cfg.Hidden) meter.Sleep();
        bool on = Wave && !cfg.Hidden && st != St.Open && Island.ActualHeight >= 12;
        double target = 0;
        if (on)
        {
            float peak = meter.Peak();
            // Перцептивная шкала: тихий звук тоже заметно шевелит низ, громкий не упирается в потолок сразу.
            if (peak > 0.004f) target = 2 + Math.Sqrt(Math.Min(1f, peak)) * 16;
        }
        double before = waveAmp;
        waveAmp += (target - waveAmp) * 0.3;
        if (waveAmp < 0.3) waveAmp = 0;
        if (waveAmp > 0) wavePhase += 0.16;
        if (waveAmp > 0 || before > 0) Reshape();
    }

    /// Два профиля оформления: «Классический» — как было, «Новый» — крупнее скругления,
    /// мягче поверхности и подсветка цветом темы по нижнему краю.
    void ApplyProfile()
    {
        bool m = Modern, am = Amber;
        // Янтарный — чёрные блоки на янтарном фоне.
        string[] amber = { "#E6000000", "#E6000000", "#D9000000", "#CC000000", "#BF000000", "#59FFFFFF", "#73FFFFFF", "#4DFFFFFF", "#8CFFFFFF" };
        int ai = 0;
        ShapeHelper.F = m ? 18 : 14;
        ShapeHelper.MaxR = m ? 34 : 26;
        Clipper.Margin = new Thickness(ShapeHelper.F, 0, ShapeHelper.F, 0);
        void Set(string key, string color) => Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        Set("PanelBg",  am ? amber[ai++] : (m ? "#1AFFFFFF" : "#12FFFFFF"));
        Set("CardBg",   am ? amber[ai++] : (m ? "#1CFFFFFF" : "#14FFFFFF"));
        Set("SoftBg",   am ? amber[ai++] : (m ? "#20FFFFFF" : "#16FFFFFF"));
        Set("RowBg",    am ? amber[ai++] : (m ? "#22FFFFFF" : "#18FFFFFF"));
        Set("CircleBg", am ? amber[ai++] : (m ? "#2CFFFFFF" : "#22FFFFFF"));
        Set("HoverBg",  am ? amber[ai++] : (m ? "#33FFFFFF" : "#26FFFFFF"));
        Set("SelBg",    am ? amber[ai++] : (m ? "#3DFFFFFF" : "#2AFFFFFF"));
        Set("TrackBg",  am ? amber[ai++] : (m ? "#3AFFFFFF" : "#33FFFFFF"));
        Set("LineBg",   am ? amber[ai++] : (m ? "#55FFFFFF" : "#40FFFFFF"));
        MiniClock.FontSize = Custom && cfg.CustomClockSize > 0 ? Math.Clamp(cfg.CustomClockSize, 12, 24) : m ? 17 : 16;
        Resources["BlockR"] = new CornerRadius(Custom && cfg.CustomRound >= 0 ? Math.Clamp(cfg.CustomRound, 0, 30) : am ? 22 : 18);
        Island.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, new FontFamily(Custom && cfg.CustomFont.Trim().Length > 0 ? cfg.CustomFont.Trim() + ", Segoe UI" : "Segoe UI Variable Text, Segoe UI"));
        // разделитель стоит перед погодой: без погоды он не нужен
        bool sep = cfg.WeatherEnabled && MiniOn("weather") && WeatherHasLeftNeighbour();
        MiniSep.Visibility = sep ? Visibility.Visible : Visibility.Collapsed;
        if (Minimal)
        {
            // плоские спокойные поверхности, одна яркость на всё
            Set("PanelBg", "#12FFFFFF"); Set("CardBg", "#12FFFFFF"); Set("SoftBg", "#16FFFFFF");
            Set("RowBg", "#14FFFFFF"); Set("CircleBg", "#1CFFFFFF"); Set("HoverBg", "#24FFFFFF");
            Set("SelBg", "#26FFFFFF"); Set("TrackBg", "#2AFFFFFF"); Set("LineBg", "#38FFFFFF");
            Resources["BlockR"] = new CornerRadius(Custom && cfg.CustomRound >= 0 ? Math.Clamp(cfg.CustomRound, 0, 30) : 16);
        }
        ApplyLayoutProfile();
        waveAmp = 0; Reshape();
    }

    /// Состав и порядок раскрытой панели. «Минимализм» — главная (время, музыка, громкость), буфер,
    /// заметки, управление. «Свой» — как собрано в конструкторе. Остальные профили — всё подряд.
    List<(string key, bool on)> TabParts => Custom ? Puzzle.Parse(cfg.CustomTabs, Puzzle.TabsDefault)
        : MinimalLayout ? Puzzle.Parse("home,clip,!text,notes,!weather,control", Puzzle.TabsDefault)
        : Puzzle.Parse("home,clip,text,notes,weather,control", Puzzle.TabsDefault);
    List<(string key, bool on)> HomeParts => Custom ? Puzzle.Parse(cfg.CustomHome, Puzzle.HomeDefault)
        : MinimalLayout ? Puzzle.Parse(Puzzle.HomeDefault, Puzzle.HomeDefault)
        : Puzzle.Parse("clock,music,volume,quick,tools", Puzzle.HomeDefault);

    RadioButton TabFor(string key) => key switch
    {
        "clip" => TabClip, "text" => TabText, "notes" => TabNotes, "weather" => TabWeather, "control" => TabControl, _ => TabHome
    };

    RadioButton FirstTab => TabParts.Where(t => t.on).Select(t => TabFor(t.key)).FirstOrDefault() ?? TabHome;

    /// Свёрнутая полоска: кусочки встают в порядке из пазла (персонаж всегда вместе с приветствием,
    /// погода — со своим разделителем).
    void ApplyMiniOrder()
    {
        var groups = new Dictionary<string, UIElement[]>
        {
            ["char"] = new UIElement[] { MiniChar, MiniHello }, ["cover"] = new UIElement[] { MiniCoverBox },
            ["clock"] = new UIElement[] { MiniClock }, ["date"] = new UIElement[] { MiniDate },
            ["weather"] = new UIElement[] { MiniSep, MiniWx }, ["music"] = new UIElement[] { Eq },
            ["battery"] = new UIElement[] { MiniBattSep, MiniBatt }
        };
        var order = MiniParts.Select(p => p.key).ToList();
        if (!Custom) order = new() { "char", "cover", "clock", "date", "weather", "battery", "music" };
        if (!order.Contains("battery")) order.Add("battery");       // в конструкторе такого кусочка нет — ставим в конец
        Mini.Children.Clear();
        foreach (var k in order) if (groups.TryGetValue(k, out var g)) foreach (var el in g) Mini.Children.Add(el);
    }

    /// Разделитель перед погодой нужен, только если слева от неё что-то есть.
    bool WeatherHasLeftNeighbour()
    {
        foreach (var (k, on) in Custom ? MiniParts : new List<(string, bool)> { ("char", true), ("clock", true) })
        {
            if (k == "weather") return false;
            if (on && k is "clock" or "date" or "char" or "cover") return true;
        }
        return false;
    }

    void ApplyLayoutProfile()
    {
        bool min = Minimal;
        // вкладки: порядок и видимость
        var bar = (Panel)TabHome.Parent;
        bar.Children.Clear();
        var tabs = TabParts;
        if (!tabs.Any(t => t.on)) tabs[0] = (tabs[0].key, true);    // без вкладок панель бессмысленна
        foreach (var (k, on) in tabs) { var rb = TabFor(k); rb.Visibility = on ? Visibility.Visible : Visibility.Collapsed; bar.Children.Add(rb); }
        var cur = new[] { TabHome, TabClip, TabText, TabNotes, TabWeather, TabControl }.FirstOrDefault(r => r.IsChecked == true);
        if (cur == null || cur.Visibility != Visibility.Visible) FirstTab.IsChecked = true;   // выбранную вкладку убрали из-под ног

        // главная: блоки по строкам в порядке из пазла; музыке достаётся вся свободная высота
        var blocks = new Dictionary<string, FrameworkElement> { ["clock"] = HomeHeader, ["music"] = MusicCard, ["volume"] = VolCard, ["quick"] = QuickBox };
        HomeLeft.RowDefinitions.Clear();
        int row = 0; bool star = false, tools = false;
        foreach (var (k, on) in HomeParts)
        {
            if (k == "tools") { tools = on; continue; }
            var el = blocks[k];
            el.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) continue;
            HomeLeft.RowDefinitions.Add(new RowDefinition { Height = k == "music" ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(el, row);
            el.Margin = k == "clock" ? new Thickness(6, row == 0 ? 0 : 10, 6, 8) : new Thickness(0, row == 0 ? 0 : 8, 0, 0);
            star |= k == "music"; row++;
        }
        if (!star) HomeLeft.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        ToolsGrid.Visibility = tools ? Visibility.Visible : Visibility.Collapsed;
        HomeToolsCol.Width = new GridLength(tools ? 236 : 0);
        HomeLeft.Margin = new Thickness(0, 0, tools ? 8 : 0, 0);
        // В «Минимализме» музыке достаётся вся главная: крупная обложка во всю высоту карточки,
        // название в две строки, размытая обложка фоном — без пустых полос сверху и снизу.
        if (min)
        {
            CoverBox.VerticalAlignment = VerticalAlignment.Center;
            CoverBox.CornerRadius = new CornerRadius(16);
            SizeCover();
            MusicText.Margin = new Thickness(22, 0, 4, 0);
            MTitle.FontSize = 23; MTitle.TextWrapping = TextWrapping.Wrap; MTitle.MaxHeight = 62;
            MArtist.FontSize = 15; MArtist.Margin = new Thickness(0, 2, 0, 0);
        }
        else
        {
            CoverBox.Width = CoverBox.Height = 112;
            CoverBox.VerticalAlignment = VerticalAlignment.Center; CoverBox.CornerRadius = new CornerRadius(14);
            MusicText.Margin = new Thickness(16, 0, 0, 0);
            MTitle.FontSize = 19; MTitle.TextWrapping = TextWrapping.NoWrap; MTitle.MaxHeight = double.PositiveInfinity;
            MArtist.FontSize = 14; MArtist.Margin = new Thickness(0);
            CoverBg.Visibility = Visibility.Collapsed; CoverBg.Source = null;
        }
        ClipCard(); ClipCover();
        ApplyTilesOrder();
        if (wifiCircle != null) _ = RefreshControlAsync();   // кружки плиток зависят от профиля
    }

    void ApplyTheme()
    {
        var t = Themes.FirstOrDefault(x => x.name == cfg.Theme);
        if (t.name == null) t = Themes[0];
        if (Amber) t = ("Amber", "#C8761C", "#FFE7C4");   // у янтарного палитра своя
        if (Minimal) t = ("Minimal", "#0A0A0B", "#8FA8FF"); // чёрный фон, спокойный синий акцент
        if (Custom)
        {
            if (IsColor(cfg.CustomBg)) t.bg = cfg.CustomBg;
            if (IsColor(cfg.CustomAccent)) t.accent = cfg.CustomAccent;
        }
        if (Amber)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#D9862A"), 0));
            g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#A85E12"), 1));
            g.Freeze();
            ShapePath.Fill = g;
        }
        if (!Amber || (Custom && IsColor(cfg.CustomBg))) ShapePath.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(t.bg));
        ShapePath.Opacity = Custom ? Math.Clamp(cfg.CustomOpacity, 40, 100) / 100.0 : 1;
        accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString(t.accent));
        Eq1.Fill = Eq2.Fill = Eq3.Fill = accent; ProgFill.Background = accent;
        StCpuBar.Background = StGpuBar.Background = StRamBar.Background = accent;
        if (Custom ? cfg.CustomGlow : Modern && !Amber && !Minimal)   // на янтарном фоне подсветка снизу только мешает, в минимализме — лишняя
        {
            var ac = ((SolidColorBrush)accent).Color;
            var glow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, ac.R, ac.G, ac.B), 0.45));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(70, ac.R, ac.G, ac.B), 1));
            glow.Freeze();
            GlowPath.Fill = glow; GlowPath.Visibility = Visibility.Visible;
        }
        else GlowPath.Visibility = Visibility.Collapsed;
    }

    static bool IsColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        try { ColorConverter.ConvertFromString(s.Trim()); return true; } catch { return false; }
    }

    public void SetMood(Mood? m, double secs) { moodOverride = m; moodUntil = DateTime.Now.AddSeconds(secs); }

    // ---------- Вкладки ----------
    // Подсветка выбранной вкладки не «телепортируется», а плавно переезжает (и растягивается) к новой вкладке.
    double hiX, hiW;
    bool hiInit, menuOpen, rendering;

    // Кадровый обработчик включаем только на раскрытой панели: иначе WPF рисует 60 раз в секунду впустую.
    void Rendering(bool on)
    {
        if (on == rendering) return;
        rendering = on;
        if (on) CompositionTarget.Rendering += OnRendering; else CompositionTarget.Rendering -= OnRendering;
    }

    void OnRendering(object? s, EventArgs e) => UpdateTabHighlight();

    void UpdateTabHighlight()
    {
        if (pages == null || Body.Visibility != Visibility.Visible) return;
        var rb = pages.Keys.FirstOrDefault(k => k.IsChecked == true);
        if (rb == null || !rb.IsLoaded || rb.ActualWidth < 1) return;
        var pt = rb.TranslatePoint(new Point(0, 0), TabLayer);
        double tx = pt.X, tw = Math.Max(0, rb.ActualWidth - 4);
        if (!hiInit || cfg.ReduceMotion) { hiX = tx; hiW = tw; hiInit = true; }
        else
        {
            hiX += (tx - hiX) * 0.26; hiW += (tw - hiW) * 0.26;
            if (Math.Abs(tx - hiX) < 0.2) hiX = tx;
            if (Math.Abs(tw - hiW) < 0.2) hiW = tw;
        }
        ((TranslateTransform)TabHighlight.RenderTransform).X = hiX;
        TabHighlight.Width = hiW;
    }

    ContextMenu QuickMenu(UserCommand c)
    {
        var m = new ContextMenu();
        var hide = new MenuItem { Header = "Убрать с главной" };
        hide.Click += (_, _) => { c.Hidden = true; cfg.Save(); RefreshQuick(); };
        var del = new MenuItem { Header = "Удалить из программ" };
        del.Click += (_, _) => { cfg.Commands.Remove(c); cfg.Save(); RefreshQuick(); };
        m.Items.Add(hide); m.Items.Add(del);
        m.Opened += (_, _) => menuOpen = true;
        m.Closed += (_, _) => { menuOpen = false; lastInside = DateTime.Now; };
        return m;
    }

    // Переход между вкладками: старая страница гаснет, новая плавно выезжает со стороны, куда «переехала» вкладка.
    void Tab_Checked(object s, RoutedEventArgs e)
    {
        if (pages == null) return;
        var rb = (RadioButton)s;
        var next = pages[rb];
        var prev = pages.Values.FirstOrDefault(v => v.Visibility == Visibility.Visible && !ReferenceEquals(v, next));
        var order = pages.Keys.ToList();
        var prevKey = prev == null ? null : pages.First(kv => ReferenceEquals(kv.Value, prev)).Key;
        int dir = prevKey == null ? 0 : order.IndexOf(rb) > order.IndexOf(prevKey) ? 1 : -1;
        foreach (var kv in pages) if (!ReferenceEquals(kv.Value, next) && !ReferenceEquals(kv.Value, prev)) kv.Value.Visibility = Visibility.Collapsed;

        bool rm = cfg.ReduceMotion;
        if (prev != null)
        {
            if (rm) prev.Visibility = Visibility.Collapsed;
            else
            {
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(90));
                fade.Completed += (_, _) => { if (pages[rb] == next && !ReferenceEquals(prev, next)) prev.Visibility = Visibility.Collapsed; };
                prev.BeginAnimation(OpacityProperty, fade);
            }
        }

        next.Visibility = Visibility.Visible;
        if (ReferenceEquals(next, PageControl) && StatsOn) { nextStats = DateTime.MinValue; UpdateStats(); }
        if (rm) { next.BeginAnimation(OpacityProperty, null); next.Opacity = 1; next.RenderTransform = Transform.Identity; }
        else
        {
            var t = new TranslateTransform(dir * 28, 0);
            next.RenderTransform = t;
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dir * 22, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(30) });
            next.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { BeginTime = TimeSpan.FromMilliseconds(30), EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
        }
        RefreshCurrentPage();
    }

    void RefreshCurrentPage()
    {
        if (pages == null) return;
        if (TabHome.IsChecked == true) { SyncVolume(); UpdateProgress(); }
        else if (TabClip.IsChecked == true) view?.Refresh();
        else if (TabNotes.IsChecked == true) RefreshReminders();
        else if (TabWeather.IsChecked == true) FillWeather();
        else if (TabControl.IsChecked == true) _ = RefreshControlAsync();
    }

    void Settings_Click(object s, RoutedEventArgs e) => RunCommand?.Invoke("настройки");

    /// Маленький крестик в шапке: закрывает саму программу, поэтому спрашиваем.
    void Quit_Click(object s, RoutedEventArgs e)
    {
        holds++;          // пока висит вопрос, панель не убегает
        try
        {
            if (Confirm.Ask($"Закрыть {Branding.Name}? Панель пропадёт до следующего запуска — значок на рабочем столе вернёт её."))
                RunCommand?.Invoke("выход");
        }
        finally { holds = Math.Max(0, holds - 1); }
    }
    void Pin_Click(object s, RoutedEventArgs e)
    {
        pinned = !pinned;
        BtnPin.Content = pinned ? "\uE77A" : "\uE718";
        BtnPin.ToolTip = pinned ? "Закреплено: панель не сворачивается. Нажмите, чтобы снова сворачивать" : "Не сворачивать";
        if (pinned) BtnPin.Foreground = accent; else BtnPin.ClearValue(ForegroundProperty);
    }

    // ---------- Главная: плеер, громкость, инструменты, быстрые запуски ----------
    MediaInfo? pendingMedia;
    readonly DispatcherTimer mediaDebounce = new() { Interval = TimeSpan.FromMilliseconds(250) };

    void OnMedia(MediaInfo? m) { pendingMedia = m; mediaDebounce.Stop(); mediaDebounce.Start(); }

    // Windows присылает события о медиа пачками, поэтому ждём 250 мс. Место под обложку и эквалайзер всегда зарезервировано
    // (Hidden), так что содержимое мини-панели не сдвигается и персонаж не дрожит.
    void ApplyMedia(MediaInfo? m)
    {
        bool playing = m?.Playing ?? false, changed = playing != mediaPlaying;
        mediaPlaying = playing;
        MTitle.Text = m == null ? "Нет воспроизведения" : string.IsNullOrWhiteSpace(m.Title) ? "Без названия" : m.Title;
        MArtist.Text = m?.Artist ?? "";
        Cover.Source = m?.Cover;
        CoverNote.Visibility = m?.Cover == null ? Visibility.Visible : Visibility.Collapsed;
        SizeCover();
        if (!ReferenceEquals(blurFor, m?.Cover)) { blurFor = m?.Cover; blurred = Blurred(m?.Cover); }
        CoverBg.Source = Minimal ? blurred : null;
        CoverBg.Visibility = Minimal && m?.Cover != null ? Visibility.Visible : Visibility.Collapsed;
        bool coverOn = (Custom ? MiniOn("cover") : cfg.MiniCoverShown) && playing && m?.Cover != null;
        MiniCover.Source = coverOn ? m?.Cover : null;
        MiniCoverBox.Visibility = coverOn ? Visibility.Visible : Visibility.Collapsed;
        PlayBtn.Content = playing ? "\uE769" : "\uE768";
        Eq.Visibility = playing && MiniOn("music") ? Visibility.Visible : Visibility.Collapsed;
        if (!changed) return;
        int[] ms = { 420, 560, 480 };
        var bars = new[] { Eq1, Eq2, Eq3 };
        for (int i = 0; i < 3; i++)
        {
            var tr = (ScaleTransform)bars[i].RenderTransform;
            if (playing && !cfg.ReduceMotion)
                tr.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(ms[i])) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
            else { tr.BeginAnimation(ScaleTransform.ScaleYProperty, null); tr.ScaleY = 0.6; }
        }
    }

    static string Mmss(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void UpdateProgress()
    {
        var tl = media.Timeline();
        if (tl == null) { ProgFill.Width = 0; TElapsed.Text = TLeft.Text = ""; return; }
        var (pos, dur) = tl.Value;
        ProgFill.Width = Math.Max(0, ProgTrack.ActualWidth * pos.TotalSeconds / dur.TotalSeconds);
        TElapsed.Text = Mmss(pos); TLeft.Text = "-" + Mmss(dur - pos);
    }

    async void Play_Click(object s, RoutedEventArgs e) => await media.PlayPause();
    async void Next_Click(object s, RoutedEventArgs e) => await media.Next();
    async void Prev_Click(object s, RoutedEventArgs e) => await media.Prev();

    void SyncVolume()
    {
        updatingVol = true;
        Vol.IsEnabled = vol.Available;
        Vol.Value = vol.Get() * 100;
        VolText.Text = vol.Available ? ((int)Vol.Value).ToString() : "—";
        DevText.Text = vol.DeviceName;
        updatingVol = false;
    }
    void Vol_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingVol) return;
        VolText.Text = vol.Set((float)(e.NewValue / 100)) ? ((int)e.NewValue).ToString() : "!";
    }
    void Dev_Click(object s, RoutedEventArgs e) => SystemActions.OpenSettings("ms-settings:sound");

    // ---------- Нагрузка системы ----------
    /// На сколько выше раскрытая панель, когда показана полоска нагрузки.
    double StatsExtra => StatsOn ? 64 : 0;

    readonly SysMonitor sys = new();
    DateTime nextStats;

    void UpdateStats()
    {
        if (SpecLine.Text.Length == 0)   // характеристики не меняются — читаем один раз
        {
            try { SpecLine.Text = SysInfo.Line(); SpecLine.ToolTip = SysInfo.Details(); } catch { }
        }
        SysStats s;
        try { s = sys.Sample(); } catch { return; }
        Bar(StCpuA, StCpuB, StCpu, s.Cpu, s.Cpu >= 0 ? $"{s.Cpu:0}%" : "—");
        Bar(StGpuA, StGpuB, StGpu, s.Gpu, s.Gpu >= 0 ? $"{s.Gpu:0}%" : "—");
        Bar(StRamA, StRamB, StRam, s.RamPercent,
            s.RamPercent >= 0 ? $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0.0} ГБ" : "—");
        StNetDown.Text = "↓ " + SysMonitor.Speed(s.NetDown);
        StNetUp.Text = "↑ " + SysMonitor.Speed(s.NetUp);
    }

    static void Bar(ColumnDefinition fill, ColumnDefinition rest, TextBlock label, double percent, string text)
    {
        label.Text = text;
        double p = percent < 0 ? 0 : Math.Clamp(percent, 0, 100);
        fill.Width = new GridLength(p, GridUnitType.Star);
        rest.Width = new GridLength(100 - p, GridUnitType.Star);
    }

    // ---------- Громкость отдельных приложений ----------
    readonly AppMixer mixer = new();
    readonly List<(string key, Slider sl)> mixRows = new();
    bool mixOpen;
    DateTime nextMix;

    void Mix_Click(object s, RoutedEventArgs e)
    {
        mixOpen = !mixOpen;
        MixPanel.Visibility = mixOpen ? Visibility.Visible : Visibility.Collapsed;
        if (mixOpen) BuildMixer(); else { MixPanel.Children.Clear(); mixRows.Clear(); mixer.Dispose(); }
    }

    void BuildMixer()
    {
        var list = mixer.Refresh();
        MixPanel.Children.Clear(); mixRows.Clear();
        if (list.Count == 0)
        {
            MixPanel.Children.Add(new TextBlock { Text = "Сейчас звук не выводит ни одно приложение.", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB4)) });
            return;
        }
        foreach (var it in list.Take(8))
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            // колонки как у общей громкости: имя, ползунок, значение — ползунки встают ровно под ней
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            var name = new TextBlock { Text = it.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = it.Name };
            var sl = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(it.Volume * 100), Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var val = new TextBlock { FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB4)), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Text = ((int)sl.Value).ToString() };
            var item = it;
            sl.ValueChanged += (_, ev) => { item.Volume = (float)(ev.NewValue / 100); val.Text = ((int)ev.NewValue).ToString(); };
            Grid.SetColumn(sl, 1); Grid.SetColumn(val, 2);
            row.Children.Add(name); row.Children.Add(sl); row.Children.Add(val);
            MixPanel.Children.Add(row);
            mixRows.Add((item.Key, sl));
        }
    }

    /// Пока микшер открыт, подтягиваем значения — но не трогаем ползунок, который тянут мышью.
    void SyncMixer()
    {
        var list = mixer.Refresh();
        if (list.Count != mixRows.Count || !list.Select(x => x.Key).SequenceEqual(mixRows.Select(r => r.key)))
        { BuildMixer(); return; }
        for (int i = 0; i < list.Count; i++)
        {
            var sl = mixRows[i].sl;
            if (sl.IsMouseCaptureWithin || sl.IsKeyboardFocusWithin) continue;
            double v = Math.Round(list[i].Volume * 100);
            if (Math.Abs(sl.Value - v) > 0.9) sl.Value = v;
        }
    }

    static UIElement ToolContent(string icon, string label) => new StackPanel
    {
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new TextBlock { Text = icon, FontSize = 17, FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 5) },
            new TextBlock { Text = label, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }
        }
    };

    void BuildTools()
    {
        foreach (var (icon, label, cmd) in new[] { ("⛶", "Область", "скриншот"), ("🖥", "Весь экран", "скриншот экрана"), ("🔠", "Текст с экрана", "текст с экрана"),
                                                   ("💧", "Пипетка", "пипетка"), ("🧹", "Чистый текст", "чистый текст"), ("⌕", "Команда", "команда") })
        {
            var c = cmd;
            var b = new Button { Style = (Style)FindResource("Card"), Content = ToolContent(icon, label) };
            b.Click += (_, _) => RunCommand?.Invoke(c);
            ToolsGrid.Children.Add(b);
        }
    }

    ImageSource? IconOf(string path)
    {
        if (iconCache.TryGetValue(path, out var cached)) return cached;
        ImageSource? res = null;
        try
        {
            // .ico берём как есть (в хорошем размере), у программ — их собственный значок
            using var ic = path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? new System.Drawing.Icon(path, 48, 48) : System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (ic != null) { var bs = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()); bs.Freeze(); res = bs; }
        }
        catch { }
        iconCache[path] = res;
        return res;
    }

    public void RefreshQuick()
    {
        Quick.Children.Clear();
        foreach (var c in cfg.Commands.Where(x => !x.Hidden).Take(10))
        {
            var cc = c; var ico = IconOf(string.IsNullOrEmpty(c.Icon) ? c.Path : c.Icon);
            var btn = new Button { Style = (Style)FindResource("Flat"), Width = 46, Height = 46, Margin = new Thickness(2), ToolTip = c.Name };
            btn.Content = ico != null ? new System.Windows.Controls.Image { Source = ico, Width = 30, Height = 30 }
                                      : new TextBlock { Text = c.Name.Length > 0 ? c.Name[..1].ToUpper() : "?", FontSize = 18, FontWeight = FontWeights.SemiBold };
            btn.Click += (_, _) => { var err = CommandService.Launch(cc); if (err != null) Notice?.Invoke(err); };
            btn.ContextMenu = QuickMenu(cc);
            btn.ToolTip = c.Name + " (правая кнопка: убрать)";
            Quick.Children.Add(btn);
        }
        var add = new Button { Style = (Style)FindResource("Flat"), Width = 46, Height = 46, Margin = new Thickness(2), Content = "+", FontSize = 22, ToolTip = "Добавить программу" };
        add.Click += (_, _) => AddProgram();
        var hiddenCmds = cfg.Commands.Where(x => x.Hidden).ToList();
        if (hiddenCmds.Count > 0)
        {
            var rm = new ContextMenu();
            foreach (var h in hiddenCmds)
            {
                var hh = h; var mi = new MenuItem { Header = "Вернуть: " + hh.Name };
                mi.Click += (_, _) => { hh.Hidden = false; cfg.Save(); RefreshQuick(); };
                rm.Items.Add(mi);
            }
            rm.Opened += (_, _) => menuOpen = true;
            rm.Closed += (_, _) => { menuOpen = false; lastInside = DateTime.Now; };
            add.ContextMenu = rm; add.ToolTip = "Добавить программу (правая кнопка: вернуть убранные)";
        }
        Quick.Children.Add(add);
    }

    void AddProgram()
    {
        holds++;
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Выберите программу", Filter = "Программы и ярлыки|*.exe;*.lnk|Все файлы|*.*" };
            if (dlg.ShowDialog() == true)
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
                cfg.Commands.RemoveAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                cfg.Commands.Add(new UserCommand { Name = name, Path = dlg.FileName });
                cfg.Save(); RefreshQuick();
            }
        }
        finally { holds = Math.Max(0, holds - 1); }
    }

    // ---------- Буфер обмена ----------
    void Search_Changed(object s, TextChangedEventArgs e)
    {
        query = Search.Text;
        SearchHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        view?.Refresh();
    }

    void List_Click(object s, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
        if (e.OriginalSource is FrameworkElement fe && fe.DataContext is ClipEntry c)
        {
            var err = clips.Copy(c);
            Empty.Text = err ?? (c.IsFiles ? "Файлы в буфере. Вставьте их через Ctrl+V в нужной папке." : "Скопировано. Вставьте сами через Ctrl+V.");
        }
    }

    void ItemBtn_Click(object s, RoutedEventArgs e)
    {
        if (s is Button b && b.DataContext is ClipEntry c)
        {
            switch ((string)b.Tag)
            {
                case "pin": clips.TogglePin(c); break;
                case "save": SaveClipImage(c); break;
                default: clips.Remove(c); break;
            }
            view?.Refresh();
        }
        e.Handled = true;
    }

    /// Снимок из истории — в обычный файл PNG, куда скажут.
    void SaveClipImage(ClipEntry c)
    {
        if (!c.IsImage) return;
        holds++;        // окно не должно убежать, пока открыт диалог
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Изображение PNG (*.png)|*.png",
                FileName = $"Снимок {c.Time:yyyy-MM-dd HH-mm-ss}.png",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            };
            if (dlg.ShowDialog(this) != true) return;
            System.IO.File.Copy(c.Image, dlg.FileName, true);
        }
        catch (Exception ex) { Msg.Show("Не удалось сохранить: " + ex.Message, Branding.Name); }
        finally { holds = Math.Max(0, holds - 1); }
    }

    void ClearAll_Click(object s, RoutedEventArgs e)
    {
        holds++;
        if (Confirm.Ask("Удалить всю историю буфера, включая закреплённые?")) clips.Clear();
        holds = Math.Max(0, holds - 1);
    }

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null) { if (d is T t) return t; d = VisualTreeHelper.GetParent(d); }
        return null;
    }

    // ---------- Текст ----------
    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };

    void BuildTextTools()
    {
        statusTimer.Tick += (_, _) => { statusTimer.Stop(); TextStatusBox.Visibility = Visibility.Collapsed; };
        foreach (var (name, fn) in TextTools.All)
        {
            var n = name; var f = fn;
            var b = new Button { Style = (Style)FindResource("Card"), Content = new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }, MinHeight = 46 };
            b.Click += (_, _) => RunTextTool(n, f);
            TextToolsGrid.Children.Add(b);
        }
        Editor_Changed(null!, null!);
    }

    void ShowStatus(string text, bool ok)
    {
        TextStatus.Text = text;
        TextStatusBox.Background = new SolidColorBrush(ok ? Color.FromRgb(0x2A, 0x4D, 0x3C) : Color.FromRgb(0x55, 0x2B, 0x2B));
        TextStatus.Foreground = new SolidColorBrush(ok ? Color.FromRgb(0x9D, 0xF0, 0xC0) : Color.FromRgb(0xFF, 0xAA, 0xAA));
        TextStatusBox.Visibility = Visibility.Visible; statusTimer.Stop(); statusTimer.Start();
    }

    void RunTextTool(string name, Func<string, string> fn)
    {
        if (string.IsNullOrEmpty(Editor.Text)) { ShowStatus("Сначала введите текст или вставьте из буфера", false); return; }
        try
        {
            var r = fn(Editor.Text);
            Editor.Text = r; Clipboard.SetText(r);
            ShowStatus($"✓ {name}: готово, уже в буфере", true);
        }
        catch (Exception ex) { ShowStatus("Не получилось: " + (ex is JsonException ? "это не JSON" : ex is FormatException ? "это не Base64" : ex.Message), false); }
    }

    void PasteIntoEditor_Click(object s, RoutedEventArgs e) { try { Editor.Text = Clipboard.GetText(); } catch { } }

    void Editor_Changed(object? s, TextChangedEventArgs? e)
    {
        var t = Editor.Text;
        int words = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        int lines = t.Length == 0 ? 0 : t.Split('\n').Length;
        TextCount.Text = $"{t.Length} симв. · {t.Count(ch => !char.IsWhiteSpace(ch))} без пробелов · {words} слов · {lines} стр.";
    }

    // ---------- Заметки, таймер, напоминания ----------
    List<NoteTab> notes = new();
    int noteIdx;
    bool loadingNote;
    DateTime? tEnd;
    TimeSpan tTotal = TimeSpan.FromMinutes(5);
    static string NotesFile => System.IO.Path.Combine(Settings.Dir, "notes.json");

    void LoadNotes()
    {
        try { if (System.IO.File.Exists(NotesFile)) notes = JsonSerializer.Deserialize<List<NoteTab>>(System.IO.File.ReadAllText(NotesFile)) ?? new(); } catch { }
        if (notes.Count == 0) notes = new() { new NoteTab { Name = "Заметка" }, new NoteTab { Name = "Работа" }, new NoteTab { Name = "Покупки" } };
        SelectNote(0);
    }

    void SaveNotes() { try { System.IO.Directory.CreateDirectory(Settings.Dir); System.IO.File.WriteAllText(NotesFile, JsonSerializer.Serialize(notes)); } catch { } }

    void SelectNote(int i)
    {
        noteIdx = Math.Clamp(i, 0, notes.Count - 1);
        loadingNote = true; NoteBox.Text = notes[noteIdx].Text; loadingNote = false;
        NoteTabs.Children.Clear();
        for (int k = 0; k < notes.Count; k++)
        {
            int kk = k;
            var b = new Button { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(4, 0, 4, 0),
                Content = new TextBlock { Text = notes[k].Name, FontSize = 13, FontWeight = k == noteIdx ? FontWeights.SemiBold : FontWeights.Normal, Foreground = k == noteIdx ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xB5, 0xB8, 0xC8)) },
                ToolTip = "Правая кнопка: удалить" };
            b.Click += (_, _) => SelectNote(kk);
            b.MouseRightButtonUp += (_, _) =>
            {
                if (notes.Count > 1 && Confirm.Ask($"Удалить заметку «{notes[kk].Name}»?")) { notes.RemoveAt(kk); SaveNotes(); SelectNote(0); }
            };
            NoteTabs.Children.Add(b);
        }
        var add = new Button { Style = (Style)FindResource("Card"), Content = "+", Padding = new Thickness(4, 0, 4, 0), ToolTip = "Новая заметка" };
        add.Click += (_, _) =>
        {
            holds++;
            var n = Microsoft.VisualBasic.Interaction.InputBox("Название заметки:", "Новая заметка", "");
            holds = Math.Max(0, holds - 1);
            if (!string.IsNullOrWhiteSpace(n)) { notes.Add(new NoteTab { Name = n.Trim() }); SaveNotes(); SelectNote(notes.Count - 1); }
        };
        NoteTabs.Children.Add(add);
    }

    void NoteBox_Changed(object s, TextChangedEventArgs e)
    {
        NoteHint.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (loadingNote || notes.Count == 0) return;
        notes[noteIdx].Text = NoteBox.Text; SaveNotes();
    }

    void BuildPresets()
    {
        foreach (var m in new[] { 5, 10, 15, 25, 45 })
        {
            int mm = m;
            var b = new Button { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(0), Width = 34, Height = 30, Content = new TextBlock { Text = m.ToString(), FontSize = 13 } };
            b.Click += (_, _) => SetTimerMinutes(mm);
            Presets.Children.Add(b);
        }
        Presets.Children.Add(new TextBlock { Text = "мин", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB4)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        UpdateTimerUi(tTotal);
    }

    void SetTimerMinutes(double m)
    {
        tTotal = TimeSpan.FromMinutes(m); tEnd = null; TimerBtn.Content = "Старт"; UpdateTimerUi(tTotal);
    }

    void UpdateTimerUi(TimeSpan rem)
    {
        TimerText.Text = rem.TotalHours >= 1 ? $"{(int)rem.TotalHours}:{rem.Minutes:00}:{rem.Seconds:00}" : $"{(int)rem.TotalMinutes}:{rem.Seconds:00}";
        double prog = tEnd == null ? 1 : Math.Clamp(rem.TotalSeconds / tTotal.TotalSeconds, 0.001, 1);
        Ring.StrokeDashArray = new DoubleCollection { 49.2 * prog, 100 };
    }

    void TimerStart_Click(object s, RoutedEventArgs e)
    {
        if (tEnd == null) { tEnd = DateTime.Now + tTotal; TimerBtn.Content = "Стоп"; }
        else { tEnd = null; TimerBtn.Content = "Старт"; UpdateTimerUi(tTotal); }
    }

    void TimerCustom_Click(object s, RoutedEventArgs e)
    {
        holds++;
        var txt = Microsoft.VisualBasic.Interaction.InputBox("Сколько минут?", "Свой таймер", "7");
        holds = Math.Max(0, holds - 1);
        if (double.TryParse(txt.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m > 0) SetTimerMinutes(m);
    }

    void RefreshReminders() => RemList.ItemsSource = timers.Items.OrderBy(i => i.Due).ToList();

    void RemInput_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(RemInput.Text)) return;
        var r = ReminderParser.Parse("напомни " + RemInput.Text);
        if (r == null) { Notice?.Invoke("Не понял время. Пример: позвонить маме завтра в 9"); return; }
        timers.AddAt(r.Value.due, r.Value.title);
        RemInput.Clear(); RefreshReminders();
    }

    void RemInput_Changed(object s, TextChangedEventArgs e) =>
        RemHint.Visibility = RemInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    void RemDel_Click(object s, RoutedEventArgs e)
    {
        if (s is FrameworkElement fe && fe.DataContext is TimerItem t) { timers.Remove(t); RefreshReminders(); }
    }

    // ---------- Погода ----------
    Forecast? fc;
    string? wxError;

    public async Task RefreshWeatherAsync()
    {
        if (!cfg.WeatherEnabled) return;
        try
        {
            if ((cfg.Lat == null || cfg.Lon == null) && cfg.City.Trim().Length == 0)
            { fc = null; wxError = "укажите город в настройках"; ShowWeather(); return; }
            if (cfg.Lat == null || cfg.Lon == null)
            {
                var g = await WeatherService.Geocode(cfg.City);
                if (g == null) { fc = null; wxError = "город не найден"; ShowWeather(); return; }
                cfg.Lat = g.Value.lat; cfg.Lon = g.Value.lon; cfg.CityName = g.Value.name; cfg.Save();
            }
            fc = await WeatherService.FetchForecast(cfg.Lat.Value, cfg.Lon.Value);
            wxError = fc == null ? "нет данных" : null;
        }
        catch { wxError = "нет сети"; }
        ShowWeather();
    }

    static string Deg(double d) => (int)Math.Round(d) + "°";

    void ShowWeather()
    {
        var w = fc?.Current;
        MiniWx.Text = w == null ? "—" : $"{w.Icon} {Deg(w.Temp)}";
        if (PageWeather.Visibility == Visibility.Visible) FillWeather();
    }

    void FillWeather()
    {
        var dim = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB4));
        Hourly.Children.Clear(); Daily.Children.Clear();
        var w = fc?.Current;
        if (fc == null || w == null)
        {
            WCity.Text = cfg.CityName; WIcon.Text = ""; WTemp.Text = "—"; WDesc.Text = wxError ?? "загрузка…"; WExtra.Text = "";
            WStat1.Text = WStat2.Text = WStat3.Text = "";
            return;
        }
        var today = fc.Days.FirstOrDefault();
        WCity.Text = "📍 " + cfg.CityName; WIcon.Text = w.Icon; WTemp.Text = Deg(w.Temp); WDesc.Text = w.Desc;
        WExtra.Text = $"Ощущается как {Deg(w.Feels)}" + (today != null ? $" · {Deg(today.Min)}…{Deg(today.Max)}" : "");
        WStat1.Text = $"💨 {Math.Round(w.Wind)} км/ч"; WStat2.Text = $"💧 {w.Humidity}%"; WStat3.Text = $"☔ {w.Precip:0.#} мм";

        bool first = true;
        foreach (var h in fc.Hours)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = first ? "Сейчас" : h.Time.ToString("H:mm"), FontSize = 11, Foreground = dim, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = WeatherInfo.IconFor(h.Code), FontSize = 22, FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 2) });
            sp.Children.Add(new TextBlock { Text = Deg(h.Temp), FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            Hourly.Children.Add(sp); first = false;
        }

        double gmin = fc.Days.Min(d => d.Min), gmax = fc.Days.Max(d => d.Max), range = Math.Max(1, gmax - gmin);
        int row = 0;
        foreach (var d in fc.Days)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            foreach (var wd in new[] { new GridLength(78), new GridLength(34), new GridLength(38), new GridLength(1, GridUnitType.Star), new GridLength(38), new GridLength(60) })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = wd });
            void Put(UIElement el, int col) { Grid.SetColumn(el, col); g.Children.Add(el); }
            Put(new TextBlock { Text = row == 0 ? "Сегодня" : CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(d.Date.DayOfWeek), FontWeight = FontWeights.SemiBold, FontSize = 13 }, 0);
            Put(new TextBlock { Text = WeatherInfo.IconFor(d.Code), FontSize = 16, FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI") }, 1);
            Put(new TextBlock { Text = Deg(d.Min), FontSize = 12, Foreground = dim }, 2);
            var bar = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
            bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), CornerRadius = new CornerRadius(2) });
            var inner = new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, d.Min - gmin), GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, d.Max - d.Min), GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, gmax - d.Max), GridUnitType.Star) });
            var fill = new Border { Background = accent, CornerRadius = new CornerRadius(2) }; Grid.SetColumn(fill, 1); inner.Children.Add(fill);
            bar.Children.Add(inner);
            Put(bar, 3);
            Put(new TextBlock { Text = Deg(d.Max), FontSize = 13, FontWeight = FontWeights.SemiBold }, 4);
            Put(new TextBlock { Text = d.Precip >= 0.1 ? $"{d.Precip:0.#} мм" : "", FontSize = 11, Foreground = dim, HorizontalAlignment = HorizontalAlignment.Right }, 5);
            Daily.Children.Add(g); row++;
        }
    }

    // ---------- Управление ----------
    Border? wifiCircle, btCircle, themeCircle, crossCircle, replayCircle, clickCircle, holdCircle;
    TextBlock? replayState, clickState, holdState;
    TextBlock? crossState;
    TextBlock? wifiState, btState, themeState;

    Button Tile(string glyph, string title, out Border circle, out TextBlock state, Action click, bool emoji = false)
    {
        circle = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Left };
        circle.Child = new TextBlock { Text = glyph, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily(emoji ? "Segoe UI Emoji, Segoe UI" : "Segoe Fluent Icons, Segoe MDL2 Assets") };
        state = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB4)) };
        var sp = new Grid { VerticalAlignment = VerticalAlignment.Center };
        sp.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sp.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sp.Children.Add(circle);
        var texts = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold });
        texts.Children.Add(state);
        Grid.SetRow(texts, 1); sp.Children.Add(texts);
        // Viewbox — страховка: если плитке не хватит высоты, содержимое ужмётся целиком,
        // а не обрежется. Плитки в UniformGrid одного размера, поэтому ужмутся одинаково.
        var fit = new Viewbox
        {
            Child = sp, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
        };
        var b = new Button { Style = (Style)FindResource("Card"), Content = fit, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(6) };
        b.Template = (ControlTemplate)FindResource("TileTpl");
        b.Click += (_, _) => click();
        return b;
    }

    Button PowerBtn(string glyph, string label, string cmd)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = glyph, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") });
        sp.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        var fit = new Viewbox
        {
            Child = sp, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var b = new Button { Style = (Style)FindResource("Card"), Content = fit };
        b.Click += (_, _) => RunCommand?.Invoke(cmd);
        return b;
    }

    readonly Dictionary<string, UIElement> tileByKey = new(), powerByKey = new();

    /// Плитки «Управления» и нижний ряд — в порядке и составе из конструктора (в профиле «Свой»).
    void ApplyTilesOrder()
    {
        if (tileByKey.Count == 0) return;
        var tiles = Custom ? Puzzle.Parse(cfg.CustomTiles, Puzzle.TilesDefault) : Puzzle.Parse(Puzzle.TilesDefault, Puzzle.TilesDefault);
        var power = Custom ? Puzzle.Parse(cfg.CustomPower, Puzzle.PowerDefault) : Puzzle.Parse(Puzzle.PowerDefault, Puzzle.PowerDefault);
        ControlTiles.Children.Clear();
        foreach (var (k, on) in tiles) { var el = tileByKey[k]; el.Visibility = on ? Visibility.Visible : Visibility.Collapsed; ControlTiles.Children.Add(el); }
        PowerRow.Children.Clear();
        foreach (var (k, on) in power) { var el = powerByKey[k]; el.Visibility = on ? Visibility.Visible : Visibility.Collapsed; PowerRow.Children.Add(el); }
        int nt = tiles.Count(t => t.on), np = power.Count(t => t.on);
        ControlTiles.Columns = Math.Clamp(nt, 1, 4);
        PowerRow.Columns = Math.Max(1, np);
        PowerRow.Visibility = np == 0 ? Visibility.Collapsed : Visibility.Visible;
        ControlTiles.Visibility = nt == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void BuildControl()
    {
        ControlTiles.Children.Add(Tile("\uE701", "Wi‑Fi", out var c1, out var s1, () => _ = ToggleAndRefresh("wifi")));
        ControlTiles.Children.Add(Tile("\uE702", "Bluetooth", out var c2, out var s2, () => _ = ToggleAndRefresh("bluetooth")));
        ControlTiles.Children.Add(Tile("\uE706", "Тёмная тема", out var c3, out var s3, () => { SystemActions.ToggleDarkTheme(); _ = RefreshControlAsync(); }));
        ControlTiles.Children.Add(Tile("🛡", "VPN", out var c4, out var s4, () => SystemActions.OpenSettings("ms-settings:network-vpn"), true));
        wifiCircle = c1; wifiState = s1; btCircle = c2; btState = s2; themeCircle = c3; themeState = s3;
        s4.Text = "Открыть настройки"; vpnCircle = c4; PaintStatic(vpnCircle);
        ControlTiles.Children.Add(Tile("✛", "Прицел", out var c5, out var s5, () => _ = ToggleAndRefresh("прицел", 150), true));
        crossCircle = c5; crossState = s5; SetTile(crossCircle, crossState, cfg.CrosshairEnabled);
        ControlTiles.Children.Add(Tile("🎬", "Откат", out var c6, out var s6, () => _ = ToggleAndRefresh("откат", 2500), true));
        replayCircle = c6; replayState = s6; SetTile(replayCircle, replayState, cfg.ReplayEnabled, "Записывает", "Выключен");
        ControlTiles.Children.Add(Tile("🖱", "Автокликер", out var c7, out var s7, () => _ = ToggleAndRefresh("автокликер", 150), true));
        clickCircle = c7; clickState = s7; SetTile(clickCircle, clickState, false, "Кликает", "Выключен");
        ControlTiles.Children.Add(Tile("⌨", "Залипание", out var c8, out var s8, () => { RunCommand?.Invoke("залипание"); UpdateHoldTile(); }, true));
        holdCircle = c8; holdState = s8; UpdateHoldTile();
        PowerRow.Children.Add(PowerBtn("\uE72E", "Блокировка", "блокировка"));
        PowerRow.Children.Add(PowerBtn("\uE708", "Сон", "сон"));
        PowerRow.Children.Add(PowerBtn("\uE72C", "Перезагрузка", "перезагрузка"));
        PowerRow.Children.Add(PowerBtn("\uE7E8", "Выключение", "выключение"));
        string[] tk = { "wifi", "bt", "theme", "vpn", "cross", "replay", "click", "hold" }, pk = { "lock", "sleep", "restart", "shutdown" };
        for (int i = 0; i < tk.Length; i++) tileByKey[tk[i]] = ControlTiles.Children[i];
        for (int i = 0; i < pk.Length; i++) powerByKey[pk[i]] = PowerRow.Children[i];
    }

    async Task ToggleAndRefresh(string cmd, int delayMs = 1200)
    {
        RunCommand?.Invoke(cmd);
        await Task.Delay(delayMs);
        await RefreshControlAsync();
    }

    void UpdateHoldTile()
    {
        var hs = HoldStatus?.Invoke() ?? "";
        SetTile(holdCircle, holdState, hs.Length > 0, "Зажато: " + hs, "Выключено");
    }

    Border? vpnCircle;

    /// Кружок плитки без состояния (VPN): всегда серый.
    void PaintStatic(Border? circle)
    {
        if (circle == null) return;
        circle.Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
        ((TextBlock)circle.Child).Foreground = Brushes.White;
    }

    void SetTile(Border? circle, TextBlock? state, bool? on, string onText = "Включён", string offText = "Выключен")
    {
        if (circle == null || state == null) return;
        bool lit = on == true;                // цвет акцента — включено, серый — выключено
        circle.Background = lit ? accent : new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
        ((TextBlock)circle.Child).Foreground = lit ? new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x1A)) : Brushes.White;
        state.Text = on == null ? "Недоступно" : on == true ? onText : offText;
    }

    async Task RefreshControlAsync()
    {
        PaintStatic(vpnCircle);
        SetTile(wifiCircle, wifiState, await SystemActions.GetRadioState(RadioKind.WiFi));
        SetTile(btCircle, btState, await SystemActions.GetRadioState(RadioKind.Bluetooth));
        SetTile(themeCircle, themeState, SystemActions.IsDarkTheme());
        SetTile(crossCircle, crossState, cfg.CrosshairEnabled);
        SetTile(replayCircle, replayState, cfg.ReplayEnabled, "Записывает", "Выключен");
        SetTile(clickCircle, clickState, ClickerRunning?.Invoke() ?? false, "Кликает", "Выключен");
        UpdateHoldTile();
        if (themeState != null && themeState.Text == "Включён") themeState.Text = "Включена"; else if (themeState != null && themeState.Text == "Выключен") themeState.Text = "Выключена";
    }
}
