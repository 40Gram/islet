using System.Collections.Concurrent;

namespace NetBond;

public enum BondMode { Balance, Server }

public sealed class ClientOptions
{
    public BondMode Mode { get; set; } = BondMode.Balance;
    public string Server { get; set; } = "";
    public int ServerPort { get; set; } = 7443;
    public string Key { get; set; } = "";
    public int ProxyPort { get; set; } = 1080;
    public bool AllowLan { get; set; }
    public bool SystemProxy { get; set; } = true;
    public int LinksPerInterface { get; set; } = 2;
    /// <summary>Use any phone (USB modem) automatically when it is plugged in.</summary>
    public bool AutoPhones { get; set; } = true;
    /// <summary>Adapters ticked by hand (Wi-Fi, cable, phones).</summary>
    public HashSet<string> Included { get; set; } = new();
    /// <summary>Phones unticked by hand (not used even with AutoPhones).</summary>
    public HashSet<string> Excluded { get; set; } = new();
    /// <summary>Windows app: switch the "this PC is the server" mode on at start-up.</summary>
    public bool ServerAutoStart { get; set; }
}

/// <summary>Runs the local proxy and the chosen mode. Shared by the Windows app and the console client.</summary>
public sealed class ClientEngine : IDisposable
{
    public readonly ClientOptions Options;
    public readonly ConcurrentDictionary<string, IfState> States = new();
    public event Action<string>? Log;
    LocalProxy? _proxy;
    BondClient? _bond;
    Timer? _sampler;
    /// <summary>Extra adapters not detected by the scan (console client --bind, tests).</summary>
    public List<NetIf> ExtraInterfaces { get; } = new();

    public ClientEngine(ClientOptions o) { Options = o; }

    public bool Running => _proxy != null;
    public BondClient? Bond => _bond;
    public int ActiveConnections => _proxy?.Active ?? 0;

    public bool IsSelected(NetIf n) =>
        Options.Included.Contains(n.Id) || (Options.AutoPhones && n.IsPhone && !Options.Excluded.Contains(n.Id));

    public List<NetIf> SelectedInterfaces()
    {
        var list = NetInterfaces.Scan().Where(IsSelected).ToList();
        list.AddRange(ExtraInterfaces);
        return list;
    }

    public IfState State(string id) => States.GetOrAdd(id, _ => new IfState());

    void L(string s) => Log?.Invoke(s);

    public void Start()
    {
        if (Running) return;
        IConnector connector;
        if (Options.Mode == BondMode.Server)
        {
            if (string.IsNullOrWhiteSpace(Options.Server)) throw new InvalidOperationException("Укажите адрес сервера");
            if (string.IsNullOrWhiteSpace(Options.Key)) throw new InvalidOperationException("Укажите ключ доступа");
            _bond = new BondClient(Options.Server.Trim(), Options.ServerPort, Options.Key, Options.LinksPerInterface,
                SelectedInterfaces, State, L);
            _bond.Start();
            connector = _bond;
        }
        else
        {
            connector = new BalancedConnector(SelectedInterfaces, State, L);
        }
        try
        {
            _proxy = new LocalProxy(Options.ProxyPort, Options.AllowLan, connector, L);
            _proxy.Start();
        }
        catch
        {
            _proxy = null;
            _bond?.Dispose();
            _bond = null;
            throw;
        }
        _sampler = new Timer(_ => { foreach (var s in States.Values) s.Sample(); }, null, 1000, 1000);
        if (Options.Mode == BondMode.Balance)
            foreach (var n in SelectedInterfaces()) State(n.Id).Status = "используется";
        L($"Запущено: прокси 127.0.0.1:{Options.ProxyPort}, режим: " +
          (Options.Mode == BondMode.Server ? $"через сервер {Options.Server}" : "без сервера"));
    }

    public void Stop()
    {
        _sampler?.Dispose(); _sampler = null;
        _proxy?.Dispose(); _proxy = null;
        _bond?.Dispose(); _bond = null;
        foreach (var s in States.Values) s.Status = "";
        L("Остановлено");
    }

    public void Dispose() => Stop();
}
