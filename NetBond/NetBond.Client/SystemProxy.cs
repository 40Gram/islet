using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace NetBond.Client;

/// <summary>
/// Turns the Windows proxy (Settings → Network → Proxy) on and off. The old settings are saved
/// to a file first, so they come back even if the app crashed.
/// </summary>
static class SystemProxy
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    static string BackupPath => Path.Combine(AppSettings.Dir, "proxy-backup.json");

    sealed class Backup
    {
        public int Enable { get; set; }
        public string? Server { get; set; }
        public string? Override { get; set; }
        public string? AutoConfig { get; set; }
    }

    [DllImport("wininet.dll", SetLastError = true)]
    static extern bool InternetSetOption(IntPtr h, int option, IntPtr buf, int len);

    static void Notify()
    {
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // INTERNET_OPTION_SETTINGS_CHANGED
        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // INTERNET_OPTION_REFRESH
    }

    public static void Enable(int port)
    {
        using var k = Registry.CurrentUser.CreateSubKey(KeyPath, true);
        if (!File.Exists(BackupPath))
        {
            var b = new Backup
            {
                Enable = k.GetValue("ProxyEnable") is int e ? e : 0,
                Server = k.GetValue("ProxyServer") as string,
                Override = k.GetValue("ProxyOverride") as string,
                AutoConfig = k.GetValue("AutoConfigURL") as string,
            };
            Directory.CreateDirectory(AppSettings.Dir);
            File.WriteAllText(BackupPath, JsonSerializer.Serialize(b));
        }
        k.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        k.SetValue("ProxyServer", $"127.0.0.1:{port}");
        k.SetValue("ProxyOverride", "localhost;127.*;10.*;172.16.*;192.168.*;<local>");
        if (k.GetValue("AutoConfigURL") != null) k.DeleteValue("AutoConfigURL", false);
        Notify();
    }

    /// <summary>Puts back what was there before (also called at start-up after a crash).</summary>
    public static void Restore()
    {
        if (!File.Exists(BackupPath)) return;
        try
        {
            var b = JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupPath)) ?? new Backup();
            using var k = Registry.CurrentUser.CreateSubKey(KeyPath, true);
            k.SetValue("ProxyEnable", b.Enable, RegistryValueKind.DWord);
            if (b.Server != null) k.SetValue("ProxyServer", b.Server); else k.DeleteValue("ProxyServer", false);
            if (b.Override != null) k.SetValue("ProxyOverride", b.Override); else k.DeleteValue("ProxyOverride", false);
            if (b.AutoConfig != null) k.SetValue("AutoConfigURL", b.AutoConfig);
            Notify();
        }
        catch { }
        try { File.Delete(BackupPath); } catch { }
    }
}
