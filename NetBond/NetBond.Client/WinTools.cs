using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NetBond.Client;

/// <summary>Windows settings needed for an always-on home server.</summary>
static class WinTools
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool StartWithWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("NetBond") is string;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (value) k.SetValue("NetBond", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("NetBond", false);
        }
    }

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001;

    /// <summary>Don't let the computer fall asleep while the server runs (screen may still turn off).</summary>
    public static void KeepAwake(bool on) =>
        SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED : ES_CONTINUOUS);

    /// <summary>Allows incoming connections to the port in Windows Firewall (asks for admin rights).</summary>
    public static bool OpenFirewall(int port)
    {
        var cmd = $"/c netsh advfirewall firewall delete rule name=\"NetBond server\" >nul & " +
                  $"netsh advfirewall firewall add rule name=\"NetBond server\" dir=in action=allow protocol=TCP localport={port}";
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", cmd)
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p?.WaitForExit(15000);
            return p?.ExitCode == 0;
        }
        catch { return false; } // user pressed "No" in the admin prompt
    }

    /// <summary>On mains power: never sleep, never hibernate, closing the lid does nothing.</summary>
    public static bool SetServerPower()
    {
        var cmd = "/c powercfg /change standby-timeout-ac 0 & powercfg /change hibernate-timeout-ac 0 & " +
                  "powercfg /setacvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION 0 & powercfg /setactive SCHEME_CURRENT";
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", cmd)
            { UseShellExecute = false, CreateNoWindow = true });
            p?.WaitForExit(15000);
            return p?.ExitCode == 0;
        }
        catch { return false; }
    }
}
