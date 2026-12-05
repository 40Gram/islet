using NetBond;

// NetBond server: runs on your VPS or any always-on computer. Phones' links come in here, data is
// put back together and sent to the internet. Only people with one of the keys can connect.
//
//   netbond-server                 start (first start creates a key and prints it)
//   netbond-server add-key NAME    make a key for a person
//   netbond-server remove-key NAME take it away
//   netbond-server keys            list keys

var cfgPath = Environment.GetEnvironmentVariable("NETBOND_CONFIG")
    ?? Path.Combine(AppContext.BaseDirectory, "netbond-server.json");
ServerConfig cfg;
try { cfg = ServerConfig.Load(cfgPath); }
catch (Exception ex) { Console.WriteLine("Не удалось прочитать " + cfgPath + ": " + ex.Message); return 1; }

string? cmd = args.Length > 0 ? args[0] : null;
switch (cmd)
{
    case "add-key":
    {
        var name = args.Length > 1 ? args[1] : "key" + (cfg.Keys.Count + 1);
        if (cfg.Keys.Any(k => k.Name == name)) { Console.WriteLine($"Ключ «{name}» уже есть"); return 1; }
        var k = cfg.AddKey(name);
        cfg.Save(cfgPath);
        Console.WriteLine($"Ключ для «{name}»: {k.Key}");
        Console.WriteLine("Перезапустите сервер, чтобы он начал действовать (systemctl restart netbond).");
        return 0;
    }
    case "remove-key":
    {
        if (args.Length < 2) { Console.WriteLine("Укажите имя: remove-key NAME"); return 1; }
        int n = cfg.Keys.RemoveAll(k => k.Name == args[1]);
        cfg.Save(cfgPath);
        Console.WriteLine(n > 0 ? $"Ключ «{args[1]}» удалён. Перезапустите сервер." : "Такого ключа нет");
        return 0;
    }
    case "keys":
        foreach (var k in cfg.Keys) Console.WriteLine($"{k.Name,-20} {k.Key}");
        return 0;
    case "help" or "--help" or "-h":
        Console.WriteLine("netbond-server [add-key NAME | remove-key NAME | keys] [--port N]   (настройки: " + cfgPath + ")");
        return 0;
}

for (int i = 0; i < args.Length - 1; i++)
    if (args[i] == "--port") cfg.Port = int.Parse(args[i + 1]);

if (cfg.Keys.Count == 0)
{
    cfg.AddKey("me");
    cfg.Save(cfgPath);
    Console.WriteLine("Создан первый ключ доступа (сохранён в " + cfgPath + "):");
    Console.WriteLine();
    Console.WriteLine("    " + cfg.Keys[0].Key);
    Console.WriteLine();
}

using var server = new BondServer(cfg, s => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {s}"));
server.Start();
var quit = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.TrySetResult();
await quit.Task;
return 0;
