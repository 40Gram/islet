using NetBond;

// NetBond server: runs on your VPS or any always-on computer. Phones' links come in here, data is
// put back together and sent to the internet. Only people with one of the keys can connect.
//
//   netbond-server                 start (first start creates a key and prints it)
//   netbond-server add-key NAME    make a key for a person
//   netbond-server remove-key NAME take it away
//   netbond-server keys            list keys

if (args.Length > 1 && args[0] == "router-password")
{
    // password of the router's settings web page (only its hash is stored)
    var rPath = args.Length > 2 ? args[2] : Path.Combine(AppContext.BaseDirectory, "router.json");
    var rc = RouterConfig.Load(rPath);
    rc.WebPasswordHash = RouterConfig.HashPassword(args[1]);
    rc.Save(rPath);
    Console.WriteLine("Пароль веб-страницы роутера сохранён.");
    return 0;
}
if (args.Length > 0 && args[0] == "router")
{
    // the home router alone (DNS, lists, bot, web page) — on Linux there is no hotspot / Wi-Fi switching
    var rPath = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "router.json");
    using var router = new RouterHost(rPath, Path.ChangeExtension(rPath, ".status.json")) { Echo = Console.WriteLine };
    router.Start();
    var stop = new TaskCompletionSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.TrySetResult(); };
    AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.TrySetResult();
    await stop.Task;
    return 0;
}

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
        Console.WriteLine("Работающий сервер подхватит его сам через пару секунд.");
        return 0;
    }
    case "remove-key":
    {
        if (args.Length < 2) { Console.WriteLine("Укажите имя: remove-key NAME"); return 1; }
        int n = cfg.Keys.RemoveAll(k => k.Name == args[1]);
        cfg.Save(cfgPath);
        Console.WriteLine(n > 0 ? $"Ключ «{args[1]}» удалён (сервер применит сам)." : "Такого ключа нет");
        return 0;
    }
    case "set-telegram":
        if (args.Length < 2) { Console.WriteLine("set-telegram ТОКЕН_ОТ_BOTFATHER"); return 1; }
        cfg.TelegramToken = args[1];
        cfg.Save(cfgPath);
        Console.WriteLine("Токен сохранён (сервер подхватит его сам). Код для бота смотрите в журнале сервера.");
        return 0;
    case "enable":
        cfg.Disabled = false;
        cfg.Save(cfgPath);
        Console.WriteLine("Сервер снова включён. Запустите его: sudo systemctl restart netbond");
        return 0;
    case "keys":
        foreach (var k in cfg.Keys) Console.WriteLine($"{k.Name,-20} {k.Key}");
        return 0;
    case "help" or "--help" or "-h":
        Console.WriteLine("netbond-server [add-key NAME | remove-key NAME | keys | set-telegram TOKEN | enable] [--port N]   (настройки: " + cfgPath + ")");
        return 0;
}

for (int i = 0; i < args.Length - 1; i++)
    if (args[i] == "--port") { cfg.Port = int.Parse(args[i + 1]); cfg.Save(cfgPath); }

if (cfg.Disabled)
{
    Console.WriteLine("Сервер выключен через Telegram. Включить: netbond-server enable");
    return 0;
}

bool firstRun = cfg.Keys.Count == 0;
using var host = new ServerHost(cfgPath, null) { Echo = Console.WriteLine };
var quit = new TaskCompletionSource();
host.TurnOff = () => quit.TrySetResult(); // exit code 0: systemd (Restart=on-failure) leaves it off
if (firstRun)
{
    Console.WriteLine("Создан первый ключ доступа (сохранён в " + cfgPath + "):");
    Console.WriteLine();
    Console.WriteLine("    " + host.Config.Keys[0].Key);
    Console.WriteLine();
}
if (host.Config.TelegramToken.Length > 0)
    Console.WriteLine($"Telegram: чтобы управлять сервером, отправьте боту  /start {host.Config.PairCode}");
host.Start();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => quit.TrySetResult();
await quit.Task;
return 0;
