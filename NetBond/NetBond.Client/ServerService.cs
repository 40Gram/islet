using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace NetBond.Client;

/// <summary>
/// Autonomous server: NetBond.exe --service runs from Task Scheduler as SYSTEM at boot — no window,
/// no login needed, restarts itself if it crashes. Setup and removal run elevated (one admin prompt).
/// </summary>
static class ServerService
{
    public const string TaskName = "NetBondServer";
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetBond");
    public static string ExePath => Path.Combine(Dir, "NetBond.exe");
    public static string ConfigPath => Path.Combine(Dir, "server.json");
    public static string StatusPath => Path.Combine(Dir, "status.json");
    public static string SetupLog => Path.Combine(Dir, "setup.log");
    /// <summary>How the computer was set up before it became a server — put back when the server is switched off.</summary>
    static string BackupPath => Path.Combine(Dir, "before-server.json");

    sealed class Backup
    {
        public Dictionary<string, uint> Power { get; set; } = new();
        public bool AsusBattery { get; set; }
        public List<int> Ports { get; set; } = new();
        public List<int> UdpPorts { get; set; } = new();
        /// <summary>VPN set up: "netnat" or "ics" (what to undo), empty = no VPN.</summary>
        public string Vpn { get; set; } = "";
    }

    // power settings the server changes: (subgroup, setting)
    static readonly (string sub, string name)[] PowerSettings =
    {
        ("SUB_SLEEP", "STANDBYIDLE"), ("SUB_SLEEP", "HIBERNATEIDLE"), ("SUB_VIDEO", "VIDEOIDLE"),
        ("SUB_BUTTONS", "LIDACTION"), ("SUB_SLEEP", "HYBRIDSLEEP"),
    };

    static Backup? LoadBackup()
    {
        try { return File.Exists(BackupPath) ? System.Text.Json.JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupPath)) : null; }
        catch { return null; }
    }
    static void SaveBackup(Backup b) => File.WriteAllText(BackupPath, System.Text.Json.JsonSerializer.Serialize(b));

    /// <summary>Current "plugged in" value of a power setting. powercfg prints the AC and then the DC value last.</summary>
    static uint? QueryAc(string sub, string name)
    {
        var o = RunOut("powercfg", $"/query SCHEME_CURRENT {sub} {name}");
        var m = System.Text.RegularExpressions.Regex.Matches(o, @"0x([0-9a-fA-F]{8})");
        return m.Count >= 2 ? Convert.ToUInt32(m[^2].Groups[1].Value, 16) : null;
    }

    /// <summary>Puts the computer back the way it was before it became a server.</summary>
    static void UndoSystemChanges(StringBuilder log)
    {
        Run("netsh", "advfirewall firewall delete rule name=\"NetBond server\"");
        Run("netsh", "advfirewall firewall delete rule name=\"NetBond DNS\"");
        log.AppendLine("✔ Брандмауэр: порты NetBond закрыты");
        var b = LoadBackup();
        if (b == null) return;
        if (b.Vpn.Length > 0) WireGuard.Undo(b.Vpn, s => log.AppendLine(s));
        if (b.Power.Count > 0)
        {
            foreach (var (key, v) in b.Power)
            {
                var parts = key.Split(' ');
                Run("powercfg", $"/setacvalueindex SCHEME_CURRENT {parts[0]} {parts[1]} {v}");
            }
            Run("powercfg", "/setactive SCHEME_CURRENT");
            log.AppendLine("✔ Питание: сон, экран и крышка — как было до сервера");
        }
        if (b.AsusBattery)
        {
            int r = Run("powershell", "-NoProfile -Command \"$o=Get-CimInstance -Namespace root/wmi -ClassName AsusAtkWmi_WMNB -ErrorAction Stop; " +
                                      "Invoke-CimMethod -InputObject $o -MethodName DEVS -Arguments @{Device_ID=[uint32]0x00120057; Control_status=[uint32]100} -ErrorAction Stop | Out-Null\"");
            log.AppendLine(r == 0 ? "✔ Батарея: снова заряжается до 100%" : "⚠ Батарея: верните зарядку до 100% в MyASUS");
        }
        if (b.Ports.Count > 0)
        {
            bool ok = true;
            foreach (var port in b.Ports)
                try { var t = PortTools.RemoveForwardAsync(port); ok &= t.Wait(10_000) && t.Result; } catch { ok = false; }
            foreach (var port in b.UdpPorts)
                try { PortTools.RemoveForwardAsync(port, "UDP").Wait(10_000); } catch { }
            log.AppendLine(ok ? "✔ Роутер: проброс портов убран" : "ℹ Роутер: проброс портов убрать не получилось (не страшно)");
        }
        try { File.Delete(BackupPath); } catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PowerStatus { public byte AC, Flag, Percent, Reserved; public int Life, Full; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus s);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    static (bool? ac, int? pct) Power()
    {
        if (!GetSystemPowerStatus(out var p)) return (null, null);
        bool? ac = p.AC == 255 ? null : p.AC == 1;
        int? pct = p.Percent == 255 || (p.Flag & 128) != 0 ? null : p.Percent;
        return (ac, pct);
    }

    // ---------------------------------------------------------------- --service

    public static void RunService()
    {
        Directory.CreateDirectory(Dir);
        SetThreadExecutionState(0x80000000 | 0x00000001); // ES_CONTINUOUS | ES_SYSTEM_REQUIRED: never sleep
        var host = new ServerHost(ConfigPath, StatusPath)
        {
            PlatformStatus = () =>
            {
                var (ac, pct) = Power();
                if (pct == null) return ac == false ? "🔋 Работает от батареи" : null;
                return ac == false ? $"🔋 От батареи: {pct}% (нет питания!)" : $"🔌 От сети, батарея {pct}%";
            },
            Reboot = () => Process.Start(new ProcessStartInfo("shutdown", "/r /t 5 /f") { CreateNoWindow = true, UseShellExecute = false }),
        };
        host.TurnOff = () =>
        {
            // no autostart until switched on again in the app; then quit (exit code 0 = no restart)
            Run("schtasks", $"/change /tn {TaskName} /disable");
            host.Dispose();
            try { var log = new StringBuilder(); UndoSystemChanges(log); File.WriteAllText(SetupLog, log.ToString()); } catch { }
            try { File.Delete(StatusPath); } catch { }
            Environment.Exit(0);
        };
        host.Vpn = new WireGuard.Backend(() => host.Config);
        host.Start();
        // tell the owners when mains power goes away / comes back
        bool? lastAc = Power().ac;
        while (true)
        {
            Thread.Sleep(30_000);
            var (ac, pct) = Power();
            if (ac != null && lastAc != null && ac != lastAc)
                _ = host.Notify(ac == true ? "🔌 Питание вернулось." : $"⚠️ Пропало питание! Сервер работает от батареи ({pct}%).");
            lastAc = ac ?? lastAc;
        }
    }

    // ---------------------------------------------------------------- --setup-server (elevated)

    public static int Setup(int port, string user)
    {
        var log = new StringBuilder();
        void L(string s) => log.AppendLine(s);
        try
        {
            Directory.CreateDirectory(Dir);
            StopRunning();

            var self = Environment.ProcessPath!;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(self, ExePath, true);
            }
            L("✔ Программа установлена в " + Dir);

            if (!string.IsNullOrWhiteSpace(user))
                Run("icacls", $"\"{Dir}\" /grant \"{user}:(OI)(CI)M\" /T /Q");

            var cfg = File.Exists(ConfigPath) ? ServerConfig.Load(ConfigPath) : new ServerConfig { Upnp = true };
            cfg.Port = port;
            cfg.Disabled = false;
            cfg.Save(ConfigPath);

            Run("netsh", "advfirewall firewall delete rule name=\"NetBond server\"");
            bool fw = Run("netsh", $"advfirewall firewall add rule name=\"NetBond server\" dir=in action=allow protocol=TCP localport={port},{cfg.CloudPortOrDefault} profile=any") == 0;
            Run("netsh", $"advfirewall firewall add rule name=\"NetBond server\" dir=in action=allow program=\"{ExePath}\" profile=any");
            L(fw ? $"✔ Брандмауэр: порты {port} (NetBond) и {cfg.CloudPortOrDefault} (облако) открыты" : "✖ Брандмауэр: не удалось открыть порт");

            // remember how things were (only the first time: "apply again" must not overwrite the original)
            var backup = LoadBackup();
            if (backup == null)
            {
                backup = new Backup();
                foreach (var (sub, name) in PowerSettings)
                    if (QueryAc(sub, name) is uint v) backup.Power[$"{sub} {name}"] = v;
            }
            backup.Ports = new List<int> { port, cfg.CloudPortOrDefault };
            SaveBackup(backup);

            // power: on mains never sleep/hibernate, lid does nothing, screen off after 1 min
            int p = 0;
            p |= Run("powercfg", "/change standby-timeout-ac 0");
            p |= Run("powercfg", "/change hibernate-timeout-ac 0");
            p |= Run("powercfg", "/change monitor-timeout-ac 1");
            p |= Run("powercfg", "/setacvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION 0");
            p |= Run("powercfg", "/setacvalueindex SCHEME_CURRENT SUB_SLEEP HYBRIDSLEEP 0");
            Run("powercfg", "/setactive SCHEME_CURRENT");
            L(p == 0 ? "✔ Питание: от сети не засыпает, закрытие крышки ничего не делает, экран гаснет через 1 мин"
                     : "⚠ Питание: часть настроек не применилась");

            // home network: DNS ad blocker (only from the home network and the VPN)
            Run("netsh", "advfirewall firewall delete rule name=\"NetBond DNS\"");
            foreach (var proto in new[] { "UDP", "TCP" })
                Run("netsh", $"advfirewall firewall add rule name=\"NetBond DNS\" dir=in action=allow protocol={proto} localport=53 remoteip=localsubnet,10.77.0.0/24,192.168.137.0/24 profile=any");
            L("✔ Блокировщик рекламы: DNS-сервер для домашней сети разрешён в брандмауэре");

            // VPN
            var nat = WireGuard.Setup(cfg, L);
            if (nat != null) { backup.Vpn = nat; backup.UdpPorts = new List<int> { cfg.Vpn.Port }; }
            cfg.Save(ConfigPath);
            SaveBackup(backup);

            var bat = BatteryLimit();
            L(bat);
            if (bat.Contains("(ASUS)") && bat.StartsWith("✔")) { backup.AsusBattery = true; SaveBackup(backup); }

            var xml = Path.Combine(Dir, "task.xml");
            File.WriteAllText(xml, TaskXml(), Encoding.Unicode);
            bool task = Run("schtasks", $"/create /tn {TaskName} /xml \"{xml}\" /f") == 0;
            try { File.Delete(xml); } catch { }
            L(task ? "✔ Автозапуск: сервер стартует при включении компьютера, даже без входа в Windows"
                   : "✖ Автозапуск: не удалось создать задачу");

            bool run = Run("schtasks", $"/run /tn {TaskName}") == 0;
            L(run ? "✔ Сервер запущен" : "✖ Не удалось запустить сервер");
            L("ℹ Совет: в BIOS включите «Restore on AC Power Loss / Power On after power failure», если есть — тогда после отключения света ноутбук включится сам.");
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
        StopRunning();
        Run("schtasks", $"/delete /tn {TaskName} /f");
        try { File.Delete(StatusPath); } catch { }
        log.AppendLine("✔ Автономный сервер выключен и убран из автозапуска (ключи сохранены)");
        UndoSystemChanges(log);
        try { File.WriteAllText(SetupLog, log.ToString()); } catch { }
        return 0;
    }

    static void StopRunning()
    {
        Run("schtasks", $"/end /tn {TaskName}");
        foreach (var p in Process.GetProcessesByName("NetBond"))
        {
            try
            {
                if (p.Id != Environment.ProcessId &&
                    string.Equals(p.MainModule?.FileName, ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
            }
            catch { }
        }
    }

    static string RunOut(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30_000);
            return o;
        }
        catch { return ""; }
    }

    static int Run(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(30_000);
            return p.ExitCode;
        }
        catch { return -1; }
    }

    static string TaskXml() => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>NetBond server (combines mobile internet)</Description></RegistrationInfo>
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
          <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(ExePath)}</Command><Arguments>--service</Arguments></Exec></Actions>
        </Task>
        """;

    /// <summary>Limit charging to ~80% so a laptop that is always plugged in keeps its battery healthy.</summary>
    static string BatteryLimit()
    {
        string maker = "";
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            maker = (k?.GetValue("SystemManufacturer") as string ?? "").Trim();
        }
        catch { }
        var m = maker.ToUpperInvariant();
        if (m.Contains("ASUS"))
        {
            int r = Run("powershell", "-NoProfile -Command \"$o=Get-CimInstance -Namespace root/wmi -ClassName AsusAtkWmi_WMNB -ErrorAction Stop; " +
                                      "Invoke-CimMethod -InputObject $o -MethodName DEVS -Arguments @{Device_ID=[uint32]0x00120057; Control_status=[uint32]80} -ErrorAction Stop | Out-Null\"");
            if (r == 0) return "✔ Батарея: зарядка ограничена 80% (ASUS)";
            return "⚠ Батарея: включите ограничение в MyASUS → Настройки → «Battery Health Charging» → 80%";
        }
        string hint = m switch
        {
            _ when m.Contains("LENOVO") => "Lenovo Vantage → Питание → «Режим сохранения» (Conservation mode)",
            _ when m.Contains("HP") || m.Contains("HEWLETT") => "HP: BIOS (F10) → «Adaptive Battery Optimizer» / «Battery Care Function» 80%",
            _ when m.Contains("DELL") => "Dell Power Manager (или BIOS) → «Primarily AC use»",
            _ when m.Contains("ACER") => "Acer Care Center → «Battery charge limit»",
            _ when m.Contains("MICRO-STAR") || m.Contains("MSI") => "MSI Center → Battery Master → «Best for battery» (80%)",
            _ when m.Contains("HUAWEI") || m.Contains("HONOR") => "PC Manager → «Умная зарядка»",
            _ when m.Contains("SAMSUNG") => "Samsung Settings → «Защита батареи» (85%)",
            _ when m.Contains("MICROSOFT") => "Surface: UEFI → «Enable Battery Limit»",
            _ => "в фирменной программе производителя или в BIOS (ищите «Battery charge limit» / «80%»)",
        };
        return $"⚠ Батарея: Windows не умеет сама ограничивать зарядку на этом ноутбуке ({(maker.Length > 0 ? maker : "?")}). Включите 80%: {hint}";
    }
}
