using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NetBond;

/// <summary>Helpers for running a server at home: public IP check and router port forwarding (UPnP).</summary>
public static class PortTools
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(6) };

    /// <summary>The address the internet sees for this computer.</summary>
    public static async Task<string?> GetPublicIpAsync()
    {
        foreach (var url in new[] { "https://api.ipify.org", "https://ifconfig.me/ip", "https://icanhazip.com" })
        {
            try
            {
                var s = (await Http.GetStringAsync(url)).Trim();
                if (IPAddress.TryParse(s, out _)) return s;
            }
            catch { }
        }
        return null;
    }

    public static bool IsGrey(string ip)
    {
        if (!IPAddress.TryParse(ip, out var a) || a.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
    }

    public sealed record UpnpResult(bool Ok, string Message, string? RouterExternalIp);

    /// <summary>Asks the router (UPnP) to forward TCP <paramref name="port"/> to this computer.</summary>
    public static async Task<UpnpResult> ForwardPortAsync(int port, string description = "NetBond", string proto = "TCP")
    {
        var gw = await DiscoverAsync();
        if (gw == null)
            return new(false, "Роутер не ответил по UPnP. Включите UPnP в настройках роутера или пробросьте порт вручную.", null);
        var (controlUrl, serviceType, localIp) = gw.Value;
        string? ext = null;
        try
        {
            var r = await Soap(controlUrl, serviceType, "GetExternalIPAddress", "");
            ext = Regex.Match(r, "<NewExternalIPAddress>([^<]*)</NewExternalIPAddress>").Groups[1].Value.Trim();
        }
        catch { }
        try
        {
            await Soap(controlUrl, serviceType, "AddPortMapping",
                "<NewRemoteHost></NewRemoteHost>" +
                $"<NewExternalPort>{port}</NewExternalPort><NewProtocol>{proto}</NewProtocol>" +
                $"<NewInternalPort>{port}</NewInternalPort><NewInternalClient>{localIp}</NewInternalClient>" +
                "<NewEnabled>1</NewEnabled>" +
                $"<NewPortMappingDescription>{description}</NewPortMappingDescription><NewLeaseDuration>0</NewLeaseDuration>");
            return new(true, $"Роутер пробросил порт {port} на этот компьютер ({localIp}).", string.IsNullOrEmpty(ext) ? null : ext);
        }
        catch (Exception ex)
        {
            return new(false, "Роутер отказал в пробросе порта: " + ex.Message + ". Пробросьте порт вручную.", ext);
        }
    }

    /// <summary>Asks the router to stop forwarding TCP <paramref name="port"/> (when the server is switched off).</summary>
    public static async Task<bool> RemoveForwardAsync(int port, string proto = "TCP")
    {
        var gw = await DiscoverAsync();
        if (gw == null) return false;
        try
        {
            await Soap(gw.Value.controlUrl, gw.Value.serviceType, "DeletePortMapping",
                $"<NewRemoteHost></NewRemoteHost><NewExternalPort>{port}</NewExternalPort><NewProtocol>{proto}</NewProtocol>");
            return true;
        }
        catch { return false; }
    }

    static async Task<(string controlUrl, string serviceType, string localIp)?> DiscoverAsync()
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        var targets = new[]
        {
            "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
            "urn:schemas-upnp-org:service:WANIPConnection:1",
            "urn:schemas-upnp-org:service:WANPPPConnection:1",
            "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
        };
        var ep = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        foreach (var st in targets)
        {
            var msg = Encoding.ASCII.GetBytes(
                $"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {st}\r\n\r\n");
            try { await udp.SendAsync(msg, msg.Length, ep); } catch { }
        }
        var seen = new HashSet<string>();
        var until = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < until)
        {
            UdpReceiveResult res;
            try
            {
                using var cts = new CancellationTokenSource(until - DateTime.UtcNow);
                res = await udp.ReceiveAsync(cts.Token);
            }
            catch { break; }
            var text = Encoding.ASCII.GetString(res.Buffer);
            var loc = Regex.Match(text, @"(?im)^LOCATION:\s*(\S+)").Groups[1].Value;
            if (loc.Length == 0 || !seen.Add(loc)) continue;
            try
            {
                var xml = XDocument.Parse(await Http.GetStringAsync(loc));
                XNamespace ns = xml.Root!.GetDefaultNamespace();
                var baseUrl = xml.Root.Element(ns + "URLBase")?.Value;
                foreach (var svc in xml.Descendants(ns + "service"))
                {
                    var type = svc.Element(ns + "serviceType")?.Value ?? "";
                    if (!type.Contains("WANIPConnection") && !type.Contains("WANPPPConnection")) continue;
                    var ctrl = svc.Element(ns + "controlURL")?.Value ?? "";
                    var full = new Uri(new Uri(string.IsNullOrEmpty(baseUrl) ? loc : baseUrl), ctrl).ToString();
                    return (full, type, LocalIpTowards(res.RemoteEndPoint.Address));
                }
            }
            catch { }
        }
        return null;
    }

    static string LocalIpTowards(IPAddress router)
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s.Connect(router, 1900);
        return ((IPEndPoint)s.LocalEndPoint!).Address.ToString();
    }

    static async Task<string> Soap(string url, string serviceType, string action, string args)
    {
        var body = "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" " +
                   "s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>" +
                   $"<u:{action} xmlns:u=\"{serviceType}\">{args}</u:{action}></s:Body></s:Envelope>";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
        req.Headers.TryAddWithoutValidation("SOAPAction", $"\"{serviceType}#{action}\"");
        using var resp = await Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            var err = Regex.Match(text, "<errorDescription>([^<]*)</errorDescription>").Groups[1].Value;
            throw new IOException(err.Length > 0 ? err : ((int)resp.StatusCode).ToString());
        }
        return text;
    }
}
