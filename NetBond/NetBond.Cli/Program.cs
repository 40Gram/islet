using System.Net;
using NetBond;

// Console client (Linux / macOS / Windows without the window).
//   netbond --list
//   netbond --if usb0 --if usb1                          (no server, spread connections)
//   netbond --server my.vps.com --key XXXX --if usb0 --if usb1   (real bonding through your server)
// Options: --port 7443  --proxy 1080  --links 2  --lan  --bind IP (adapter by address)

var o = new ClientOptions { AutoPhones = false, SystemProxy = false };
var names = new List<string>();
var binds = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("нет значения для " + args[i]);
    switch (args[i])
    {
        case "--list":
            foreach (var n in NetInterfaces.Scan(true))
                Console.WriteLine($"{n.Name,-16} {n.Kind,-14} {n.Address,-16} {n.Description}");
            return 0;
        case "--server": o.Server = Next(); o.Mode = BondMode.Server; break;
        case "--port": o.ServerPort = int.Parse(Next()); break;
        case "--key": o.Key = Next(); break;
        case "--proxy": o.ProxyPort = int.Parse(Next()); break;
        case "--links": o.LinksPerInterface = int.Parse(Next()); break;
        case "--lan": o.AllowLan = true; break;
        case "--auto": o.AutoPhones = true; break;
        case "--if": names.Add(Next()); break;
        case "--bind": binds.Add(Next()); break;
        default:
            Console.WriteLine("netbond [--list] [--server HOST --key KEY [--port 7443]] --if NAME... [--proxy 1080] [--links 2] [--lan] [--auto]");
            return 1;
    }
}
if (o.Key == "" && Environment.GetEnvironmentVariable("NETBOND_KEY") is { } envKey) o.Key = envKey;

var engine = new ClientEngine(o);
foreach (var n in NetInterfaces.Scan(true).Where(n => names.Contains(n.Name))) o.Included.Add(n.Id);
foreach (var b in binds)
    engine.ExtraInterfaces.Add(new NetIf("bind:" + b + "#" + engine.ExtraInterfaces.Count, "bind" + engine.ExtraInterfaces.Count,
        "bind " + b, IPAddress.Parse(b), 0, "", false, "bind"));
engine.Log += s => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {s}");
var sel = engine.SelectedInterfaces();
if (sel.Count == 0) { Console.WriteLine("Не выбрано ни одного подключения (--if NAME, список: --list)"); return 1; }
Console.WriteLine("Подключения: " + string.Join(", ", sel));
engine.Start();

// test hook: NETBOND_CHAOS=N kills a random link every N seconds (checks that nothing breaks)
if (int.TryParse(Environment.GetEnvironmentVariable("NETBOND_CHAOS"), out var chaos) && chaos > 0)
    _ = Task.Run(async () =>
    {
        while (true)
        {
            await Task.Delay(chaos * 1000);
            var links = engine.Bond?.Session.Links ?? Array.Empty<MuxLink>();
            if (links.Length > 1) { var l = links[Random.Shared.Next(links.Length)]; Console.WriteLine("CHAOS: kill " + l.Name); l.Close("chaos"); }
        }
    });

var quit = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.TrySetResult();
while (!quit.Task.IsCompleted)
{
    await Task.WhenAny(quit.Task, Task.Delay(5000));
    var parts = sel.Select(n => { var st = engine.State(n.Id); return $"{n.Name}: ↓{st.DownBps * 8 / 1e6:F1} ↑{st.UpBps * 8 / 1e6:F1} Мбит/с {st.Status}"; });
    if (Environment.GetEnvironmentVariable("NETBOND_QUIET") == null)
        Console.WriteLine($"{DateTime.Now:HH:mm:ss} [{engine.ActiveConnections} соед.] " + string.Join(" | ", parts));
}
engine.Stop();
return 0;
