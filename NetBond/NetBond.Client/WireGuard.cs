using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace NetBond.Client;

/// <summary>
/// VPN on the Windows server with the official WireGuard for Windows: installed silently during setup,
/// one tunnel "netbond" as a Windows service, traffic goes out through NAT (WinNAT, or connection sharing
/// where WinNAT is not available). Phones use the free WireGuard app.
/// </summary>
static class WireGuard
{
    public const string Tunnel = "netbond";
    static string ProgramDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard");
    public static string WgExe => Path.Combine(ProgramDir, "wg.exe");
    static string WireGuardExe => Path.Combine(ProgramDir, "wireguard.exe");
    static string ConfDir => Path.Combine(ServerService.Dir, "wg");
    public static string ConfPath => Path.Combine(ConfDir, Tunnel + ".conf");

    // ------------------------------------------------------------------ setup (elevated)

    /// <summary>Installs WireGuard if needed and starts the VPN tunnel. Returns what to undo later ("netnat"/"ics"), or null.</summary>
    public static string? Setup(ServerConfig cfg, Action<string> log)
    {
        if (!File.Exists(WgExe))
        {
            log("… VPN: скачиваю и устанавливаю WireGuard (официальная программа, 1–2 минуты)");
            var err = Install();
            if (err != null) { log("✖ VPN: WireGuard не установился: " + err); return null; }
        }
        var vc = cfg.Vpn;
        if (vc.ServerPrivate.Length == 0)
        {
            var (priv, pub) = NewKeys();
            vc.ServerPrivate = priv; vc.ServerPublic = pub;
        }

        // NAT: WinNAT first (Windows Pro etc.), connection sharing otherwise (Windows Home)
        string oldSubnet = vc.Subnet;
        Ps("Remove-NetNat -Name NetBondVPN -Confirm:$false -ErrorAction SilentlyContinue");
        if (Ps("New-NetNat -Name NetBondVPN -InternalIPInterfaceAddressPrefix 10.77.0.0/24 -ErrorAction Stop | Out-Null") == 0)
        { vc.Nat = "netnat"; vc.Subnet = "10.77.0"; }
        else { vc.Nat = "ics"; vc.Subnet = "192.168.137"; }
        if (oldSubnet != vc.Subnet && vc.Peers.Count > 0)
        {
            log("⚠ VPN: сеть VPN изменилась — устройства нужно подключить заново (в боте: 🔐 VPN)");
            vc.Peers.Clear();
        }

        Run(WireGuardExe, $"/uninstalltunnelservice {Tunnel}");
        Thread.Sleep(1500);
        Directory.CreateDirectory(ConfDir);
        File.WriteAllText(ConfPath, FullConf(vc));
        if (Run(WireGuardExe, $"/installtunnelservice \"{ConfPath}\"") != 0) { log("✖ VPN: туннель не запустился"); return vc.Nat; }
        // wait for the adapter
        for (int i = 0; i < 20 && Ps($"Get-NetAdapter -Name {Tunnel} -ErrorAction Stop | Out-Null") != 0; i++) Thread.Sleep(1000);

        if (vc.Nat == "netnat")
            Ps($"Set-NetIPInterface -InterfaceAlias {Tunnel} -Forwarding Enabled -ErrorAction SilentlyContinue");
        else if (Ps(IcsScript(true)) != 0)
            log("⚠ VPN: не удалось включить «Общий доступ к интернету» для VPN");

        Run("netsh", "advfirewall firewall delete rule name=\"NetBond VPN\"");
        Run("netsh", $"advfirewall firewall add rule name=\"NetBond VPN\" dir=in action=allow protocol=UDP localport={vc.Port} profile=any");
        log($"✔ VPN: работает (порт {vc.Port} UDP). Устройства подключаются в боте: «🔐 VPN»");
        return vc.Nat;
    }

    public static void Undo(string nat, Action<string> log)
    {
        if (File.Exists(WireGuardExe)) Run(WireGuardExe, $"/uninstalltunnelservice {Tunnel}");
        if (nat == "netnat") Ps("Remove-NetNat -Name NetBondVPN -Confirm:$false -ErrorAction SilentlyContinue");
        if (nat == "ics") Ps(IcsScript(false));
        Run("netsh", "advfirewall firewall delete rule name=\"NetBond VPN\"");
        log("✔ VPN: выключен (программа WireGuard осталась — её можно удалить в «Приложениях»)");
    }

    static string? Install()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            var arch = RuntimeInformation.OSArchitecture switch { Architecture.Arm64 => "arm64", Architecture.X86 => "x86", _ => "amd64" };
            const string baseUrl = "https://download.wireguard.com/windows-client/";
            var list = http.GetStringAsync(baseUrl).Result;
            var msi = Regex.Matches(list, $@"wireguard-{arch}-([\d.]+)\.msi").Select(m => (name: m.Value, ver: Version.Parse(m.Groups[1].Value)))
                .OrderByDescending(x => x.ver).FirstOrDefault().name;
            if (msi == null) return "не найден установщик";
            var file = Path.Combine(Path.GetTempPath(), msi);
            File.WriteAllBytes(file, http.GetByteArrayAsync(baseUrl + msi).Result);
            int r = Run("msiexec", $"/i \"{file}\" /qn /norestart DO_NOT_LAUNCH=1", 300_000);
            try { File.Delete(file); } catch { }
            return File.Exists(WgExe) ? null : $"установщик вернул код {r}";
        }
        catch (Exception ex) { return ex.InnerException?.Message ?? ex.Message; }
    }

    /// <summary>Windows "Internet connection sharing": from the adapter with the default route to the VPN adapter.</summary>
    static string IcsScript(bool enable) => enable
        ? "$pub = (Get-NetRoute -DestinationPrefix 0.0.0.0/0 | Sort-Object { $_.RouteMetric + $_.InterfaceMetric } | Select-Object -First 1).InterfaceAlias; " +
          "$m = New-Object -ComObject HNetCfg.HNetShare; $ok = 0; " +
          "foreach ($c in $m.EnumEveryConnection) { $p = $m.NetConnectionProps.Invoke($c); $s = $m.INetSharingConfigurationForINetConnection.Invoke($c); " +
          $"if ($p.Name -eq $pub) {{ $s.EnableSharing(0); $ok++ }} elseif ($p.Name -eq '{Tunnel}') {{ $s.EnableSharing(1); $ok++ }} }}; " +
          "if ($ok -lt 2) { exit 1 }"
        : "$m = New-Object -ComObject HNetCfg.HNetShare; " +
          "foreach ($c in $m.EnumEveryConnection) { $s = $m.INetSharingConfigurationForINetConnection.Invoke($c); if ($s.SharingEnabled) { $s.DisableSharing() } }";

    // ------------------------------------------------------------------ shared

    public static (string priv, string pub) NewKeys()
    {
        var priv = RunOut(WgExe, "genkey", null).Trim();
        var pub = RunOut(WgExe, "pubkey", priv + "\n").Trim();
        if (priv.Length != 44 || pub.Length != 44) throw new IOException("wg.exe не создал ключи");
        return (priv, pub);
    }

    static string WgConf(VpnConfig vc)
    {
        var sb = new StringBuilder();
        sb.Append($"[Interface]\nPrivateKey = {vc.ServerPrivate}\nListenPort = {vc.Port}\n");
        foreach (var p in vc.Peers) sb.Append($"\n[Peer]\n# {p.Name.Replace('\n', ' ')}\nPublicKey = {p.Public}\nAllowedIPs = {p.Ip}/32\n");
        return sb.ToString();
    }

    static string FullConf(VpnConfig vc)
    {
        var wg = WgConf(vc);
        int i = wg.IndexOf('\n');
        return wg[..(i + 1)] + $"Address = {vc.Subnet}.1/24\n" + wg[(i + 1)..];
    }

    /// <summary>Runtime part used by the service (as SYSTEM): add/remove phones without restarting the tunnel.</summary>
    public sealed class Backend : IVpnBackend
    {
        readonly Func<ServerConfig> _cfg;
        string? _problem;
        long _checked;

        public Backend(Func<ServerConfig> cfg) { _cfg = cfg; }

        public string? Problem
        {
            get
            {
                if (Environment.TickCount64 - _checked < 30_000 && _checked != 0) return _problem;
                _checked = Environment.TickCount64;
                var vc = _cfg().Vpn;
                _problem = !File.Exists(WgExe) ? "WireGuard не установлен"
                    : vc.ServerPublic.Length == 0 || !File.Exists(ConfPath) ? "VPN ещё не настроен"
                    : !RunOut("sc", $"query WireGuardTunnel${Tunnel}", null).Contains("RUNNING") ? "туннель WireGuard не запущен"
                    : null;
                return _problem;
            }
        }

        public (string priv, string pub) NewKeys() => WireGuard.NewKeys();

        public void Apply(VpnConfig vc)
        {
            File.WriteAllText(ConfPath, FullConf(vc));
            var tmp = Path.Combine(ConfDir, "sync.conf");
            File.WriteAllText(tmp, WgConf(vc));
            try
            {
                if (Run(WgExe, $"syncconf {Tunnel} \"{tmp}\"") == 0) return;
                // older wg.exe: one by one
                var dump = RunOut(WgExe, $"show {Tunnel} peers", null).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (var old in dump.Where(k => vc.Peers.All(p => p.Public != k))) Run(WgExe, $"set {Tunnel} peer {old} remove");
                foreach (var p in vc.Peers)
                    if (Run(WgExe, $"set {Tunnel} peer {p.Public} allowed-ips {p.Ip}/32") != 0) throw new IOException("wg.exe отказал");
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        public string DnsAddress(VpnConfig vc)
        {
            if (vc.Nat != "ics") return vc.Subnet + ".1";
            try
            {
                using var s = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
                s.Connect("1.1.1.1", 53);
                return ((System.Net.IPEndPoint)s.LocalEndPoint!).Address.ToString();
            }
            catch { return "1.1.1.1"; }
        }
    }

    static int Ps(string script) =>
        Run("powershell", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)), 120_000);

    static int Run(string exe, string args, int timeout = 60_000)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { try { p.Kill(); } catch { } return -1; }
            return p.ExitCode;
        }
        catch { return -1; }
    }

    static string RunOut(string exe, string args, string? stdin)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin != null })!;
            if (stdin != null) { p.StandardInput.Write(stdin); p.StandardInput.Close(); }
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30_000);
            return o;
        }
        catch { return ""; }
    }
}
