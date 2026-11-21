using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// Следит за нажатием клавиши, НЕ перехватывая её: нажатие доходит и до игры тоже.
public static class KeyWatcher
{
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);

    static IntPtr hook;
    static HookProc? proc;                       // ссылку держим, иначе сборщик мусора снимет хук
    static readonly List<(int vk, Action act)> watchers = new();

    public static void Add(int vk, Action act)
    {
        lock (watchers)
        {
            watchers.Add((vk, act));
            if (hook == IntPtr.Zero)
            {
                proc = Hook;
                hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
            }
        }
    }

    public static void Remove(Action act)
    {
        lock (watchers)
        {
            watchers.RemoveAll(w => w.act == act);
            if (watchers.Count == 0 && hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; proc = null; }
        }
    }

    static IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        try
        {
            if (code >= 0 && (w == 0x0100 || w == 0x0104))
            {
                int vk = Marshal.ReadInt32(l);
                List<Action> fire = new();
                lock (watchers) foreach (var x in watchers) if (x.vk == vk) fire.Add(x.act);
                foreach (var a in fire)
                    Application.Current?.Dispatcher.BeginInvoke(a);
            }
        }
        catch { }
        return CallNextHookEx(hook, code, w, l);   // клавишу всегда пропускаем дальше
    }
}

/// Карточка напоминания поверх всего, в том числе поверх игры. Не забирает фокус и не блокирует клавиши.
public class ReminderOverlay : Window
{
    const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20;
    const uint SWP_NOSIZE = 1, SWP_NOACTIVATE = 0x10;
    static readonly IntPtr HWND_TOPMOST = new(-1);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);

    static readonly List<ReminderOverlay> open = new();

    readonly Settings cfg;
    readonly Action<string>? snooze;
    readonly string title;
    readonly DispatcherTimer top = new() { Interval = TimeSpan.FromSeconds(2) };
    Action? onEnter, onSnooze;
    IntPtr hwnd;
    int slot;

    public ReminderOverlay(Settings c, string text, Action<string>? snoozeAction)
    {
        cfg = c; title = text; snooze = snoozeAction;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight; Focusable = false; IsHitTestVisible = false;

        var icon = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Margin = new Thickness(0, 0, 14, 0),
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "🔔", FontSize = 20, FontFamily = new FontFamily("Segoe UI Emoji"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520 };
        texts.Children.Add(new TextBlock { Text = text, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = "Напоминание · Enter — закрыть", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB4)) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 14, 24, 16) };
        row.Children.Add(icon); row.Children.Add(texts);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x16)), CornerRadius = new CornerRadius(0, 0, 22, 22),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), BorderThickness = new Thickness(1, 0, 1, 1),
            Margin = new Thickness(16), Child = row,
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.6 }
        };
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI Variable Text, Segoe UI"));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);
        Place();
        top.Tick += (_, _) => { if (IsVisible) SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, 2 | SWP_NOSIZE | SWP_NOACTIVATE); };
        top.Start();

        // Больше четырёх карточек не копим: самая старая уходит.
        while (open.Count >= 4) open[0].Close();
        slot = open.Count; open.Add(this);

        onEnter = () => Close();
        KeyWatcher.Add(0x0D, onEnter);          // Enter
        KeyWatcher.Add(0x6C, onEnter);          // Enter на цифровом блоке
        if (snooze != null)
        {
            onSnooze = () => { snooze(title); Close(); };
            KeyWatcher.Add(0x20, onSnooze);     // Пробел — отложить
        }
        SizeChanged += (_, _) => Place();       // размеры известны только после разметки
    }

    void Place()
    {
        if (hwnd == IntPtr.Zero) return;
        var all = Forms.Screen.AllScreens;
        var s = all[Math.Clamp(cfg.MonitorIndex, 0, all.Length - 1)].Bounds;
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Round((ActualWidth > 0 ? ActualWidth : Width) * dpi.DpiScaleX);
        int y = s.Top + (int)Math.Round(slot * 76 * dpi.DpiScaleY);
        SetWindowPos(hwnd, HWND_TOPMOST, s.Left + (s.Width - w) / 2, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    protected override void OnClosed(EventArgs e)
    {
        top.Stop();
        if (onEnter != null) KeyWatcher.Remove(onEnter);
        if (onSnooze != null) KeyWatcher.Remove(onSnooze);
        onEnter = null; onSnooze = null;
        open.Remove(this);
        for (int i = 0; i < open.Count; i++) { open[i].slot = i; open[i].Place(); }
        base.OnClosed(e);
    }
}
