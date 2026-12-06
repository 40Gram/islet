using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;

namespace NetBond;

/// <summary>IP → MAC address of devices on the home network (the ARP table), to recognise a phone when its IP changes.</summary>
public static class Neighbors
{
    static Dictionary<string, string> _map = new();
    static long _time;
    static readonly SemaphoreSlim Gate = new(1, 1);

    public static string? Cached(IPAddress ip) => _map.GetValueOrDefault(ip.ToString());

    /// <summary>Re-reads the table (at most every 20 s) and returns the MAC for this IP.</summary>
    public static async Task<string?> LookupAsync(IPAddress ip)
    {
        var key = ip.ToString();
        if (_map.TryGetValue(key, out var m)) return m;
        if (Environment.TickCount64 - _time < 20_000) return null;
        await Gate.WaitAsync();
        try
        {
            if (Environment.TickCount64 - _time >= 20_000)
            {
                _map = await Task.Run(Read);
                _time = Environment.TickCount64;
            }
        }
        finally { Gate.Release(); }
        return _map.GetValueOrDefault(key);
    }

    static Dictionary<string, string> Read()
    {
        var map = new Dictionary<string, string>();
        try
        {
            string text;
            if (OperatingSystem.IsWindows())
            {
                using var p = Process.Start(new ProcessStartInfo("arp", "-a") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
                text = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
            }
            else text = File.Exists("/proc/net/arp") ? File.ReadAllText("/proc/net/arp") : "";
            foreach (Match x in Regex.Matches(text, @"(\d+\.\d+\.\d+\.\d+)\s+(?:0x\w+\s+0x\w+\s+)?([0-9a-fA-F]{2}([-:])[0-9a-fA-F]{2}(?:\3[0-9a-fA-F]{2}){4})"))
            {
                var mac = x.Groups[2].Value.Replace("-", "").Replace(":", "").ToLowerInvariant();
                if (mac is "000000000000" or "ffffffffffff" || mac.StartsWith("01005e")) continue;
                map[x.Groups[1].Value] = mac;
            }
        }
        catch { }
        return map;
    }
}
