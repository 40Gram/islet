using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public static class SystemActions
{
    [DllImport("user32.dll")] static extern bool LockWorkStation();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    public static int CountWindows(string titlePart)
    {
        int n = 0;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var sb = new System.Text.StringBuilder(256); GetWindowText(h, sb, 256);
            if (sb.ToString().Contains(titlePart, StringComparison.OrdinalIgnoreCase)) n++;
            return true;
        }, IntPtr.Zero);
        return n;
    }

    /// Вежливо закрывает (WM_CLOSE) видимые окна, в заголовке которых есть фрагмент. Возвращает число окон.
    public static int CloseWindows(string titlePart)
    {
        int n = 0;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var sb = new System.Text.StringBuilder(256); GetWindowText(h, sb, 256);
            if (sb.ToString().Contains(titlePart, StringComparison.OrdinalIgnoreCase)) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); n++; }
            return true;
        }, IntPtr.Zero);
        return n;
    }

    public static void Lock() => LockWorkStation();
    public static void Shutdown() => Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });

    public static bool IsDarkTheme()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(Personalize); return k?.GetValue("AppsUseLightTheme") is int v && v == 0; }
        catch { return false; }
    }

    public static void ToggleDarkTheme()
    {
        try
        {
            int v = IsDarkTheme() ? 1 : 0;
            using var k = Registry.CurrentUser.OpenSubKey(Personalize, true);
            k?.SetValue("AppsUseLightTheme", v, RegistryValueKind.DWord);
            k?.SetValue("SystemUsesLightTheme", v, RegistryValueKind.DWord);
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 200, out _);
        }
        catch { }
    }

    public static async Task<bool?> GetRadioState(RadioKind kind)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return null;
            var r = (await Radio.GetRadiosAsync()).FirstOrDefault(x => x.Kind == kind);
            return r == null ? null : r.State == RadioState.On;
        }
        catch { return null; }
    }
    public static void Restart() => Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
    public static void Sleep() => Forms.Application.SetSuspendState(Forms.PowerState.Suspend, false, false);
    /// Вкладка «Запись» в классическом окне звука: там включается «Стерео микшер».
    public static void OpenRecordingDevices()
    {
        try { Process.Start(new ProcessStartInfo("control", "mmsys.cpl,,1") { UseShellExecute = true }); }
        catch { OpenSettings("ms-settings:sound"); }
    }

    public static void OpenSettings(string uri) { try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { } }

    /// Включает/выключает Wi-Fi или Bluetooth через API радиомодулей Windows. Возвращает (успех, текст).
    public static async Task<(bool ok, string msg)> ToggleRadio(RadioKind kind)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return (false, "Windows не дал доступ к радиомодулям.");
            var r = (await Radio.GetRadiosAsync()).FirstOrDefault(x => x.Kind == kind);
            if (r == null) return (false, "Такого модуля в системе нет.");
            var target = r.State == RadioState.On ? RadioState.Off : RadioState.On;
            if (await r.SetStateAsync(target) != RadioAccessStatus.Allowed) return (false, "Windows отклонил переключение.");
            return (true, target == RadioState.On ? "Включено." : "Выключено.");
        }
        catch (Exception e) { return (false, e.Message); }
    }

    /// mode: internal | external | clone | extend (штатная утилита Windows DisplaySwitch.exe).
    public static string? Display(string mode)
    {
        try { Process.Start(new ProcessStartInfo("DisplaySwitch.exe", "/" + mode) { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(5000); return null; }
        catch (Exception e) { return e.Message; }
    }
}

/// Небольшое тёмное окно «Да / Нет» с необязательной авто-отменой.
public static class Confirm
{
    public static bool Ask(string text, int seconds = 0) => Answer(text, seconds) == true;

    /// Да — true, Нет — false, закрыли окно крестиком (или Esc, или истекло время) — null.
    public static bool? Answer(string text, int seconds = 0)
    {
        bool? res = null; int left = seconds;
        var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14), Foreground = Brushes.White, MaxWidth = 380 };
        var yes = new Button { Content = "Да", Width = 80, Margin = new Thickness(0, 0, 8, 0) };
        var no = new Button { Content = "Нет", Width = 80 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(yes); row.Children.Add(no);
        var sp = new StackPanel { Margin = new Thickness(18) }; sp.Children.Add(tb); sp.Children.Add(row);
        var w = new Window
        {
            Title = Branding.Name, Content = sp, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromRgb(30, 30, 39))
        };
        DispatcherTimer? t = null;
        if (seconds > 0)
        {
            t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += (_, _) => { left--; tb.Text = $"{text} (автоотмена через {left} с)"; if (left <= 0) w.Close(); };
            t.Start();
        }
        yes.Click += (_, _) => { res = true; w.Close(); };
        no.Click += (_, _) => { res = false; w.Close(); };
        w.ShowDialog(); t?.Stop();
        return res;
    }
}
