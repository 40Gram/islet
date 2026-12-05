using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace NetBond;

/// <summary>A network adapter that has internet (an IPv4 address and a gateway).</summary>
public sealed record NetIf(string Id, string Name, string Description, IPAddress Address, int Index,
    string Gateway, bool IsPhone, string Kind)
{
    public override string ToString() => $"{Name} ({Kind}, {Address})";
}

public static class NetInterfaces
{
    static readonly Regex PhoneRx = new(
        @"RNDIS|Remote NDIS|Apple Mobile Device|iPhone|iPad|Android|Mobile Broadband|Modem|Tether|USB Ethernet|NCM|Pixel|Samsung|Xiaomi|Huawei|Honor|Realme|OnePlus|Motorola",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly object _lock = new();
    static List<NetIf>? _cache;
    static long _cacheTime;

    static NetInterfaces()
    {
        try { NetworkChange.NetworkAddressChanged += (_, _) => { lock (_lock) _cache = null; }; } catch { }
    }

    /// <summary>All adapters with internet access. Cached for 2 s.</summary>
    public static List<NetIf> Scan(bool force = false)
    {
        lock (_lock)
        {
            if (!force && _cache != null && Environment.TickCount64 - _cacheTime < 2000) return _cache;
        }
        var list = new List<NetIf>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var p = ni.GetIPProperties();
                var addr = p.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork
                    && !a.Address.ToString().StartsWith("169.254."))?.Address;
                if (addr == null) continue;
                var gw = p.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                    && !g.Address.Equals(IPAddress.Any))?.Address;
                if (gw == null) continue;
                int index = 0;
                try { index = p.GetIPv4Properties()?.Index ?? 0; } catch { }
                bool phone = PhoneRx.IsMatch(ni.Description) || PhoneRx.IsMatch(ni.Name)
                    || (OperatingSystem.IsLinux() && Regex.IsMatch(ni.Name, @"^(usb|rndis|enx|wwan)"));
                string kind = phone ? "Телефон (USB)"
                    : ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi"
                    : ni.NetworkInterfaceType is NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 ? "Модем"
                    : "Кабель";
                list.Add(new NetIf(ni.Id, ni.Name, ni.Description, addr, index, gw.ToString(), phone, kind));
            }
            catch { }
        }
        lock (_lock) { _cache = list; _cacheTime = Environment.TickCount64; }
        return list;
    }

    /// <summary>
    /// Makes the socket go out through this adapter only (not the Windows default route).
    /// Windows: bind to the adapter's address + IP_UNICAST_IF. Linux: SO_BINDTODEVICE (needs root).
    /// </summary>
    public static void BindTo(Socket s, NetIf nif)
    {
        if (OperatingSystem.IsWindows())
        {
            s.Bind(new IPEndPoint(nif.Address, 0));
            if (nif.Index > 0 && s.AddressFamily == AddressFamily.InterNetwork)
            {
                try { s.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31 /*IP_UNICAST_IF*/,
                    IPAddress.HostToNetworkOrder(nif.Index)); } catch { }
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            if (!string.IsNullOrEmpty(nif.Name) && nif.Index > 0)
            {
                try { s.SetRawSocketOption(1 /*SOL_SOCKET*/, 25 /*SO_BINDTODEVICE*/, Encoding.ASCII.GetBytes(nif.Name + "\0")); }
                catch { }
            }
            s.Bind(new IPEndPoint(nif.Address, 0));
        }
        else
        {
            s.Bind(new IPEndPoint(nif.Address, 0));
        }
    }

    /// <summary>TCP connect through a specific adapter with a timeout.</summary>
    public static async Task<Socket> ConnectViaAsync(NetIf nif, IPEndPoint ep, int timeoutMs, CancellationToken ct)
    {
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            s.NoDelay = true;
            BindTo(s, nif);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            await s.ConnectAsync(ep, cts.Token);
            return s;
        }
        catch
        {
            s.Dispose();
            throw;
        }
    }

    public static async Task<IPAddress[]> ResolveV4Async(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var ip)) return new[] { ip };
        var all = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, ct);
        if (all.Length == 0) throw new IOException($"не найден адрес {host}");
        return all;
    }
}
