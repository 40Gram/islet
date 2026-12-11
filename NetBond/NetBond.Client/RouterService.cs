using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using static NetBond.Client.ServerService;

namespace NetBond.Client;

/// <summary>
/// The home router module: NetBond.exe --router runs from Task Scheduler as SYSTEM at boot (its own task, separate
/// from the server — either one or both can be on). Setup and removal run elevated (one admin prompt).
/// </summary>
static class RouterService
{
    public const string TaskName = "NetBondRouter";
    public static string ConfigPath => Path.Combine(Dir, "router.json");
    public static string StatusPath => Path.Combine(Dir, "router-status.json");
    public static string SetupLog => Path.Combine(Dir, "router-setup.log");
    const string HotspotKey = @"HKLM\SYSTEM\CurrentControlSet\Services\icssvc\Settings";

    /// <summary>The router writes its status every 3 seconds: fresh file = it is running.</summary>
    public static bool IsRunning()
    {
        try
        {
            if (!File.Exists(StatusPath) || DateTime.UtcNow - File.GetLastWriteTimeUtc(StatusPath) > TimeSpan.FromSeconds(30)) return false;
            var s = JsonSerializer.Deserialize<RouterStatus>(File.ReadAllText(StatusPath));
            return s != null && DateTime.UtcNow - s.Time.ToUniversalTime() < TimeSpan.FromSeconds(30);
        }
        catch { return false; }
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    // ---------------------------------------------------------------- --router

    public static void RunService()
    {
        Directory.CreateDirectory(Dir);
        SetThreadExecutionState(0x80000000 | 0x00000001); // never sleep while the router works
        OwnDns.Restore(); // left over from a crash: start clean, the router decides again
        var hotspot = new WinHotspot();
        var host = new RouterHost(ConfigPath, StatusPath)
        {
            Hotspot = hotspot,
            Wifi = new WinWifi(),
            UseOwnDns = on => { if (on) OwnDns.Use(); else OwnDns.Restore(); },
        };
        hotspot.Log = host.LogLine;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { OwnDns.Restore(); } catch { } };
        host.Start();
        Thread.Sleep(Timeout.Infinite);
    }

    // ---------------------------------------------------------------- --setup-router (elevated)

    public static int Setup(string user)
    {
        var log = new StringBuilder();
        void L(string s) => log.AppendLine(s);
        try
        {
            Directory.CreateDirectory(Dir);
            Run("schtasks", $"/end /tn {TaskName}");
            InstallExe(TaskName);
            L("✔ Программа установлена в " + Dir);
            if (!string.IsNullOrWhiteSpace(user))
                Run("icacls", $"\"{Dir}\" /grant \"{user}:(OI)(CI)M\" /T /Q");

            var cfg = RouterConfig.Load(ConfigPath);
            cfg.Enabled = true;
            cfg.Save(ConfigPath);

            // DNS and the settings page: only from the home network and the hotspot
            Run("netsh", "advfirewall firewall delete rule name=\"NetBond router\"");
            bool fw = true;
            foreach (var proto in new[] { "UDP", "TCP" })
                fw &= Run("netsh", $"advfirewall firewall add rule name=\"NetBond router\" dir=in action=allow protocol={proto} localport=53 remoteip=localsubnet,192.168.137.0/24 profile=any") == 0;
            fw &= Run("netsh", $"advfirewall firewall add rule name=\"NetBond router\" dir=in action=allow protocol=TCP localport={cfg.WebPort} remoteip=localsubnet,192.168.137.0/24 profile=any") == 0;
            L(fw ? $"✔ Брандмауэр: DNS (53) и страница настроек ({cfg.WebPort}) открыты только для домашней сети" : "✖ Брандмауэр: не удалось открыть порты");

            ApplyNoSleep(L);

            // Windows switches the hotspot off after 5 minutes without devices — not for a router
            bool hs = Run("reg", $"add \"{HotspotKey}\" /v PeerlessTimeoutEnabled /t REG_DWORD /d 0 /f") == 0;
            L(hs ? "✔ Раздача Wi-Fi не будет выключаться сама, когда нет устройств" : "⚠ Не удалось отключить авто-выключение раздачи");

            var xml = Path.Combine(Dir, "router-task.xml");
            File.WriteAllText(xml, TaskXml(), Encoding.Unicode);
            bool task = Run("schtasks", $"/create /tn {TaskName} /xml \"{xml}\" /f") == 0;
            try { File.Delete(xml); } catch { }
            L(task ? "✔ Автозапуск: роутер стартует при включении компьютера (даже без входа в Windows) и перезапускается при сбое"
                   : "✖ Автозапуск: не удалось создать задачу");
            bool run = Run("schtasks", $"/run /tn {TaskName}") == 0;
            L(run ? "✔ Роутер запущен" : "✖ Не удалось запустить роутер");
            if (TaskExists(ServerService.TaskName))
                L("ℹ Сервер тоже включён: блокировку рекламы и устройства теперь ведёт роутер (у него свой бот), остальное — сервер.");
            if (File.Exists(Path.Combine(Dir, "before-server.json")) && File.ReadAllText(Path.Combine(Dir, "before-server.json")).Contains("\"ics\""))
                L("⚠ VPN сервера работает через «общий доступ» Windows, а он бывает только для одной сети: раздача Wi-Fi и VPN могут мешать друг другу. Если раздача не включается — выключите VPN в боте сервера.");
            File.WriteAllText(SetupLog, log.ToString());
            return task && run ? 0 : 1;
        }
        catch (Exception ex)
        {
            L("✖ Ошибка: " + ex.Message);
            try { File.WriteAllText(SetupLog, log.ToString()); } catch { }
            return 1;
        }
    }

    public static int Remove()
    {
        var log = new StringBuilder();
        Run("schtasks", $"/end /tn {TaskName}");
        Run("schtasks", $"/delete /tn {TaskName} /f");
        try { File.Delete(StatusPath); } catch { }
        try
        {
            var cfg = RouterConfig.Load(ConfigPath);
            cfg.Enabled = false;
            cfg.Save(ConfigPath);
        }
        catch { }
        log.AppendLine("✔ Роутер выключен и убран из автозапуска (настройки, бот и списки сохранены)");
        OwnDns.Restore();
        try { new WinHotspot().StopAsync().Wait(15_000); log.AppendLine("✔ Раздача Wi-Fi выключена"); } catch { }
        Run("reg", $"delete \"{HotspotKey}\" /v PeerlessTimeoutEnabled /f");
        Run("netsh", "advfirewall firewall delete rule name=\"NetBond router\"");
        log.AppendLine("✔ Брандмауэр: порты роутера закрыты");
        UndoNoSleep(log, ServerService.TaskName);
        try { File.WriteAllText(SetupLog, log.ToString()); } catch { }
        return 0;
    }

    static string TaskXml() => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>NetBond home router (Wi-Fi hotspot, ad-blocking DNS, Telegram bot)</Description></RegistrationInfo>
          <Triggers><BootTrigger><Enabled>true</Enabled></BootTrigger></Triggers>
          <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
            <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <RunOnlyIfIdle>false</RunOnlyIfIdle>
            <WakeToRun>false</WakeToRun>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
            <RestartOnFailure><Interval>PT1M</Interval><Count>999</Count></RestartOnFailure>
          </Settings>
          <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(ExePath)}</Command><Arguments>--router</Arguments></Exec></Actions>
        </Task>
        """;
}
