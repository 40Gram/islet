using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace NetBond.Client;

/// <summary>The laptop's Wi-Fi hotspot through Windows "Mobile hotspot" (the same thing as in Settings).</summary>
sealed class WinHotspot : IHotspot
{
    static NetworkOperatorTetheringManager? Manager()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        return profile == null ? null : NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
    }

    public async Task<string?> StartAsync(string ssid, string password)
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile == null) return "у ноутбука сейчас нет интернета — нечего раздавать (подключите кабель или Wi-Fi)";
            var cap = NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile);
            if (cap != TetheringCapability.Enabled) return CapabilityText(cap);
            var m = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
            var c = m.GetCurrentAccessPointConfiguration();
            bool changed = c.Ssid != ssid || c.Passphrase != password;
            if (changed)
            {
                c.Ssid = ssid;
                c.Passphrase = password;
                await m.ConfigureAccessPointAsync(c);
            }
            if (m.TetheringOperationalState == TetheringOperationalState.On)
            {
                if (!changed) { _ = Task.Run(EnsureAddressesAsync); return null; }
                await m.StopTetheringAsync(); // new name/password take effect after a restart
            }
            var r = await m.StartTetheringAsync();
            if (r.Status != TetheringOperationStatus.Success) return StatusText(r.Status, r.AdditionalErrorMessage);
            _ = Task.Run(EnsureAddressesAsync);
            return null;
        }
        catch (Exception ex) { return "Windows не включил раздачу: " + ex.Message + UsbHint; }
    }

    const string UsbHint = ". Если Wi-Fi-адаптер ноутбука не умеет одновременно принимать и раздавать Wi-Fi — подключите интернет кабелем или купите USB Wi-Fi-адаптер (от 500 ₽) для раздачи.";

    static string CapabilityText(TetheringCapability c) => c switch
    {
        TetheringCapability.DisabledByHardwareLimitation =>
            "Wi-Fi-адаптер ноутбука не умеет раздавать, пока сам подключён к Wi-Fi. Решения: подключите интернет кабелем, или вставьте USB Wi-Fi-адаптер для раздачи",
        TetheringCapability.DisabledByGroupPolicy => "раздача запрещена политикой Windows (рабочий/школьный компьютер)",
        TetheringCapability.DisabledBySku => "эта версия Windows не умеет раздавать Wi-Fi",
        TetheringCapability.DisabledByOperator => "раздачу запретил оператор связи этого подключения",
        TetheringCapability.DisabledBySystemCapability => "у ноутбука нет Wi-Fi-адаптера, который умеет раздавать" + UsbHint,
        _ => "Windows не разрешает раздачу с этого подключения (" + c + ")" + UsbHint,
    };

    static string StatusText(TetheringOperationStatus s, string? more) => s switch
    {
        TetheringOperationStatus.WiFiDeviceOff => "Wi-Fi выключен — включите Wi-Fi на ноутбуке (или режим «В самолёте» включён)",
        TetheringOperationStatus.OperationInProgress => "Windows уже включает/выключает раздачу — попробую ещё раз через минуту",
        TetheringOperationStatus.NetworkLimitedConnectivity => "у подключения ноутбука нет доступа в интернет — нечего раздавать",
        _ => $"Windows не включил раздачу ({s}{(string.IsNullOrEmpty(more) ? "" : ": " + more)})" + UsbHint,
    };

    public Action<string>? Log;

    /// <summary>Is anything handing out IP addresses (DHCP, UDP port 67) on this computer?</summary>
    static bool DhcpRunning() =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e => e.Port == 67);

    /// <summary>
    /// Some laptops bring the hotspot up (the password is accepted) but Windows never starts connection sharing on it:
    /// nothing hands out addresses and phones hang on "obtaining IP address". Then switch sharing on ourselves:
    /// from the adapter with the internet to the hotspot adapter (that also starts DHCP on 192.168.137.1).
    /// </summary>
    int _ensuring;

    public async Task EnsureAddressesAsync()
    {
        if (Interlocked.Exchange(ref _ensuring, 1) == 1) return; // already checking
        try
        {
            for (int i = 0; i < 10; i++)
            {
                if (DhcpRunning()) return;
                await Task.Delay(1000);
            }
            if (!IsOn) return;
            Log?.Invoke("Раздача включена, но Windows не выдаёт устройствам адреса — включаю «общий доступ» для раздачи сам");
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                var (code, output) = RunPs(SharingScript(restartService: attempt == 2));
                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    Log?.Invoke("  " + line);
                for (int i = 0; i < 15; i++)
                {
                    if (DhcpRunning()) { Log?.Invoke("✔ Общий доступ включён: устройства получают адреса"); return; }
                    await Task.Delay(1000);
                }
                if (code == 2) { Log?.Invoke("⚠ Не нашёл адаптер раздачи или адаптер с интернетом"); return; }
                if (attempt == 1) Log?.Invoke("Не вышло — перезапускаю службу общего доступа Windows и пробую ещё раз");
            }
            Log?.Invoke("⚠ Windows так и не начал выдавать адреса устройствам — пришлите эти строки журнала");
        }
        finally { Interlocked.Exchange(ref _ensuring, 0); }
    }

    // public = adapter with the default route; private = the hotspot's virtual adapter (Wi-Fi Direct Virtual Adapter).
    // Prints what it sees and every error, for the log.
    static string SharingScript(bool restartService) =>
        "[Console]::OutputEncoding = [Text.Encoding]::UTF8; $ErrorActionPreference = 'Continue'; " +
        (restartService ? "Restart-Service SharedAccess -Force -ErrorAction SilentlyContinue; Start-Sleep 3; " : "") +
        "$pub = (Get-NetRoute -DestinationPrefix 0.0.0.0/0 -ErrorAction SilentlyContinue | Sort-Object { $_.RouteMetric + $_.InterfaceMetric } | Select-Object -First 1).InterfaceAlias; " +
        "$priv = (Get-NetAdapter | Where-Object { $_.Status -eq 'Up' -and $_.InterfaceDescription -like '*Wi-Fi Direct Virtual*' } | Select-Object -First 1).Name; " +
        "if (-not $priv) { $priv = (Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -like '192.168.137.*' } | Select-Object -First 1).InterfaceAlias }; " +
        "\"интернет: $pub · раздача: $priv\"; " +
        "\"службы: \" + ((Get-Service MpsSvc,BFE,SharedAccess,icssvc,Dhcp -ErrorAction SilentlyContinue | ForEach-Object { \"$($_.Name)=$($_.Status)\" }) -join ', '); " +
        "\"адреса 192.168.137.x: \" + ((Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -like '192.168.137.*' } | ForEach-Object { \"$($_.InterfaceAlias)=$($_.IPAddress)\" }) -join ', '); " +
        "if (-not $priv -or -not $pub) { exit 2 }; " +
        "$m = New-Object -ComObject HNetCfg.HNetShare; " +
        "foreach ($c in $m.EnumEveryConnection) { $p = $m.NetConnectionProps.Invoke($c); $s = $m.INetSharingConfigurationForINetConnection.Invoke($c); " +
        "if ($s.SharingEnabled) { try { $s.DisableSharing() } catch { \"не выключился общий доступ у $($p.Name): $($_.Exception.Message)\" } } }; " +
        "$ok = 0; foreach ($c in $m.EnumEveryConnection) { $p = $m.NetConnectionProps.Invoke($c); $s = $m.INetSharingConfigurationForINetConnection.Invoke($c); " +
        "if ($p.Name -eq $pub) { try { $s.EnableSharing(0); $ok++; \"общий доступ: $pub → включён\" } catch { \"ошибка у $($pub): $($_.Exception.Message)\" } } " +
        "elseif ($p.Name -eq $priv) { try { $s.EnableSharing(1); $ok++; \"раздача: $priv → включена\" } catch { \"ошибка у $($priv): $($_.Exception.Message)\" } } }; " +
        "if ($ok -lt 2) { exit 1 }";

    static (int code, string output) RunPs(string script)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            })!;
            var err = p.StandardError.ReadToEndAsync();
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(120_000);
            var e = err.Result.Trim();
            return (p.ExitCode, o + (e.Length > 0 ? "\nошибка PowerShell: " + e.Split('\n')[0] : ""));
        }
        catch (Exception ex) { return (-1, "PowerShell не запустился: " + ex.Message); }
    }

    public async Task StopAsync()
    {
        try
        {
            var m = Manager();
            if (m != null && m.TetheringOperationalState != TetheringOperationalState.Off) await m.StopTetheringAsync();
        }
        catch { }
    }

    public bool IsOn
    {
        get { try { return Manager()?.TetheringOperationalState == TetheringOperationalState.On; } catch { return false; } }
    }

    /// <summary>Windows gives the hotspot network 192.168.137.1 (unless changed in the registry): find it on the virtual adapter.</summary>
    public string? Address
    {
        get
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && a.Address.ToString().StartsWith("192.168.137."))
                            return a.Address.ToString();
                }
            }
            catch { }
            return null;
        }
    }

    public List<(string mac, string name)> Clients()
    {
        var list = new List<(string, string)>();
        try
        {
            var m = Manager();
            if (m == null) return list;
            foreach (var c in m.GetTetheringClients())
            {
                var mac = new string(c.MacAddress.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
                var name = c.HostNames.Select(h => h.DisplayName).FirstOrDefault(n => !string.IsNullOrEmpty(n) && !char.IsDigit(n[0])) ?? "";
                if (name.EndsWith(".mshome.net")) name = name[..^11];
                if (mac.Length == 12) list.Add((mac, name));
            }
        }
        catch { }
        return list;
    }
}

/// <summary>Which Wi-Fi network the laptop itself uses — through netsh (works from the background task too).</summary>
sealed class WinWifi : IWifiClient
{
    /// <summary>Fixed "show" commands only: run through cmd for chcp 65001 (Cyrillic names come out right).</summary>
    static string NetshShow(string args) => Exec("cmd.exe", "/c chcp 65001 >nul & netsh " + args);

    /// <summary>Commands with a network name in them: straight to netsh, never through cmd (names come from nearby networks).</summary>
    static string Netsh(string args) => Exec("netsh", args);

    static string Exec(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            })!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30_000);
            return o;
        }
        catch { return ""; }
    }

    public string? Current()
    {
        foreach (var line in NetshShow("wlan show interfaces").Split('\n'))
        {
            // "    SSID                   : Home" (the label is the same in every language; BSSID is a different line)
            var m = Regex.Match(line, @"^\s+SSID\s*:\s*(.+?)\s*$");
            if (m.Success) return m.Groups[1].Value;
        }
        return null;
    }

    public Task<List<(string ssid, int signal, bool secured)>> ScanAsync() => Task.Run(() =>
    {
        var res = new Dictionary<string, (int signal, bool secured)>();
        string? ssid = null; int signal = 0; bool secured = true;
        void Flush() { if (!string.IsNullOrEmpty(ssid) && (!res.TryGetValue(ssid, out var o) || o.signal < signal)) res[ssid] = (signal, secured); }
        foreach (var raw in NetshShow("wlan show networks mode=bssid").Split('\n'))
        {
            var line = raw.TrimEnd();
            var s = Regex.Match(line, @"^SSID \d+\s*:\s*(.*)$");
            if (s.Success) { Flush(); ssid = s.Groups[1].Value.Trim(); signal = 0; secured = true; continue; }
            if (ssid == null) continue;
            var pct = Regex.Match(line, @":\s*(\d{1,3})%\s*$");
            if (pct.Success) signal = Math.Max(signal, int.Parse(pct.Groups[1].Value));
            // authentication: "Open" / "Открытая" means no password
            if (Regex.IsMatch(line, @":\s*(Open|Открыт\w*)\s*$", RegexOptions.IgnoreCase)) secured = false;
        }
        Flush();
        return res.OrderByDescending(x => x.Value.signal).Select(x => (x.Key, x.Value.signal, x.Value.secured)).ToList();
    });

    public async Task<string?> ConnectAsync(string ssid, string password)
    {
        if (ssid.Length is 0 or > 32 || ssid.Any(ch => ch == '"' || char.IsControl(ch)))
            return "у этой сети странное имя (кавычки или служебные символы) — подключите её вручную на ноутбуке";
        var before = Current();
        var file = Path.Combine(ServerService.Dir, "wifi-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            Directory.CreateDirectory(ServerService.Dir);
            await File.WriteAllTextAsync(file, ProfileXml(ssid, password), new UTF8Encoding(false));
            Netsh($"wlan add profile filename=\"{file}\" user=all"); // the connect check below tells if it worked
        }
        finally { try { File.Delete(file); } catch { } } // the password must not stay in a file
        Netsh($"wlan connect name=\"{ssid}\" ssid=\"{ssid}\"");
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(1500);
            if (Current() == ssid) return null;
        }
        // did not work (wrong password, too far): back to the old network so the router stays reachable
        if (before != null && before != ssid && !before.Contains('"')) Netsh($"wlan connect name=\"{before}\"");
        return "не подключился за 30 секунд (неверный пароль или слабый сигнал) — ноутбук вернулся в «" + (before ?? "прежнюю сеть") + "»";
    }

    static string ProfileXml(string ssid, string password)
    {
        var name = System.Security.SecurityElement.Escape(ssid);
        var hex = Convert.ToHexString(Encoding.UTF8.GetBytes(ssid));
        var security = password.Length == 0
            ? "<authEncryption><authentication>open</authentication><encryption>none</encryption><useOneX>false</useOneX></authEncryption>"
            : "<authEncryption><authentication>WPA2PSK</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>" +
              $"<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>{System.Security.SecurityElement.Escape(password)}</keyMaterial></sharedKey>";
        return $"""<?xml version="1.0"?><WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1"><name>{name}</name><SSIDConfig><SSID><hex>{hex}</hex><name>{name}</name></SSID></SSIDConfig><connectionType>ESS</connectionType><connectionMode>auto</connectionMode><MSM><security>{security}</security></MSM></WLANProfile>""";
    }
}

/// <summary>
/// Points this computer's own DNS at the router (127.0.0.1) — needed when Windows connection sharing keeps the
/// hotspot's DNS for itself: it then asks us. The old settings are saved and put back.
/// </summary>
static class OwnDns
{
    static string BackupPath => Path.Combine(ServerService.Dir, "router-dns-backup.json");
    sealed record Saved(string Name, string Id, string V4, string V6);
    static readonly object Lock = new();

    static string Reg(string stack, string id)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{stack}\Parameters\Interfaces\{id}");
            return (k?.GetValue("NameServer") as string ?? "").Trim();
        }
        catch { return ""; }
    }

    public static void Use()
    {
        lock (Lock)
        {
            if (File.Exists(BackupPath)) return; // already on
            var saved = new List<Saved>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var ip = ni.GetIPProperties();
                if (!ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any))) continue;
                if (ip.UnicastAddresses.Any(a => a.Address.ToString().StartsWith("192.168.137."))) continue;
                saved.Add(new Saved(ni.Name, ni.Id, Reg("Tcpip", ni.Id), Reg("Tcpip6", ni.Id)));
            }
            if (saved.Count == 0) return;
            File.WriteAllText(BackupPath, JsonSerializer.Serialize(saved));
            foreach (var s in saved)
            {
                Run($"interface ipv4 set dnsservers name=\"{s.Name}\" source=static address=127.0.0.1 register=none validate=no");
                Run($"interface ipv6 set dnsservers name=\"{s.Name}\" source=static address=none register=none validate=no");
            }
            Run("interface ip delete destinationcache");
        }
    }

    public static void Restore()
    {
        lock (Lock)
        {
            if (!File.Exists(BackupPath)) return;
            List<Saved>? saved = null;
            try { saved = JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(BackupPath)); } catch { }
            foreach (var s in saved ?? new())
            {
                Put("ipv4", s.Name, s.V4);
                Put("ipv6", s.Name, s.V6);
            }
            try { File.Delete(BackupPath); } catch { }
        }
    }

    static void Put(string stack, string name, string servers)
    {
        var list = servers.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (list.Length == 0) { Run($"interface {stack} set dnsservers name=\"{name}\" source=dhcp"); return; }
        Run($"interface {stack} set dnsservers name=\"{name}\" source=static address={list[0]} register=primary validate=no");
        for (int i = 1; i < list.Length; i++) Run($"interface {stack} add dnsservers name=\"{name}\" address={list[i]} index={i + 1} validate=no");
    }

    static void Run(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(20_000);
        }
        catch { }
    }
}
