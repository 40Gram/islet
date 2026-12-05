using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace NetBond;

public interface IConnector
{
    /// <summary>Opens a connection to host:port. Throws on failure.</summary>
    Task<IRemote> ConnectAsync(string host, int port, CancellationToken ct);
}

/// <summary>Live per-adapter state shown in the UI.</summary>
public sealed class IfState
{
    public readonly TrafficCounter Counter = new();
    public volatile string Status = "";
    // speed measured by the UI/engine once per second
    public double DownBps, UpBps, PeakDownBps;
    long _lastRx, _lastTx, _lastT = Environment.TickCount64;

    public void Sample()
    {
        long now = Environment.TickCount64, rx = Counter.Rx, tx = Counter.Tx;
        double secs = Math.Max(0.001, (now - _lastT) / 1000.0);
        DownBps = (rx - _lastRx) / secs;
        UpBps = (tx - _lastTx) / secs;
        _lastRx = rx; _lastTx = tx; _lastT = now;
        PeakDownBps = Math.Max(DownBps, PeakDownBps * 0.995);
    }
}

/// <summary>
/// Mode without a server: every new connection goes out through one of the phones, chosen so
/// that faster and less busy phones get more connections. Browsers, downloaders, torrents and
/// game launchers open many connections at once, so together they use all phones.
/// One single connection (one file in one stream) is still limited to one phone's speed.
/// </summary>
public sealed class BalancedConnector : IConnector
{
    readonly Func<List<NetIf>> _ifs;
    readonly Func<string, IfState> _state;
    readonly Action<string> _log;

    public BalancedConnector(Func<List<NetIf>> ifs, Func<string, IfState> state, Action<string> log)
    {
        _ifs = ifs; _state = state; _log = log;
    }

    public async Task<IRemote> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var ifs = _ifs();
        if (ifs.Count == 0) throw new IOException("нет выбранных подключений");
        var ips = await NetInterfaces.ResolveV4Async(host, ct);
        var order = ifs.Select(i => (nif: i, st: _state(i.Id)))
            .OrderBy(x => (x.st.Counter.Active + 1) / Math.Max(1.0, x.st.PeakDownBps / 125_000.0)) // per Mbit/s
            .ThenBy(_ => Random.Shared.Next())
            .ToList();
        Exception? last = null;
        foreach (var (nif, st) in order)
        {
            var ip = ips[Random.Shared.Next(ips.Length)];
            try
            {
                var s = await NetInterfaces.ConnectViaAsync(nif, new IPEndPoint(ip, port), 8000, ct);
                return new SocketRemote(s, st.Counter);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                last = ex;
                st.Status = "ошибка: " + ex.Message;
            }
        }
        throw last ?? new IOException("не удалось подключиться");
    }
}

/// <summary>
/// Mode with your own server (VPS): every phone keeps encrypted links to the server, and the data
/// of each single connection is split across all of them and put back together on the server.
/// This really adds speeds even for one download or one video stream.
/// </summary>
public sealed class BondClient : IConnector, IDisposable
{
    readonly string _server;
    readonly int _port;
    readonly byte[] _psk;
    readonly int _linksPerIf;
    readonly Func<List<NetIf>> _ifs;
    readonly Func<string, IfState> _state;
    readonly Action<string> _log;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<string, Task> _workers = new();
    readonly Guid _group = Guid.NewGuid();
    bool _everConnected;
    public readonly MuxSession Session = new(isServer: false);

    public BondClient(string server, int port, string key, int linksPerIf, Func<List<NetIf>> ifs,
        Func<string, IfState> state, Action<string> log)
    {
        _server = server; _port = port; _psk = SecureLink.DeriveKey(key);
        _linksPerIf = Math.Clamp(linksPerIf, 1, 8);
        _ifs = ifs; _state = state; _log = log;
    }

    public void Start() => _ = Task.Run(SupervisorLoop);

    async Task SupervisorLoop()
    {
        var ct = _cts.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var ifs = _ifs();
                foreach (var nif in ifs)
                    for (int k = 0; k < _linksPerIf; k++)
                    {
                        int kk = k;
                        string key = nif.Id + "#" + kk;
                        if (!_workers.TryGetValue(key, out var t) || t.IsCompleted)
                            _workers[key] = Task.Run(() => LinkWorker(nif.Id, kk, key, ct));
                    }
                // adapter unticked or unplugged: drop its links (their data is re-sent on the others)
                var ids = ifs.Select(i => i.Id).ToHashSet();
                foreach (var l in Session.Links)
                    if (!ids.Contains(l.IfId)) l.Close("подключение убрано");
            }
            catch (Exception ex) { _log("Ошибка: " + ex.Message); }
            try { await Task.Delay(2000, ct); } catch { }
        }
    }

    async Task LinkWorker(string ifId, int k, string key, CancellationToken ct)
    {
        int backoff = 1000;
        var st = _state(ifId);
        {
            while (!ct.IsCancellationRequested)
            {
                var nif = _ifs().FirstOrDefault(i => i.Id == ifId);
                if (nif == null) { if (k == 0) st.Status = "отключено"; return; } // adapter gone / unticked
                MuxLink? link = null;
                try
                {
                    if (k == 0) st.Status = "подключение к серверу…";
                    var ips = await NetInterfaces.ResolveV4Async(_server, ct);
                    var sock = await NetInterfaces.ConnectViaAsync(nif, new IPEndPoint(ips[0], _port), 10_000, ct);
                    using var hs = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    hs.CancelAfter(10_000);
                    var (sl, existed) = await SecureLink.ClientHandshakeAsync(sock, _psk, _group, hs.Token);
                    lock (this)
                    {
                        if (!existed && _everConnected)
                        {
                            _log("Сервер начал новую сессию (перезапуск?) — открытые соединения сброшены");
                            Session.Reset();
                        }
                        _everConnected = true;
                    }
                    link = new MuxLink(sl, $"{nif.Name}#{k + 1}", ifId, st.Counter);
                    await link.SendConfirmAsync(ct);
                    Session.AddLink(link);
                    if (k == 0) { st.Status = "работает"; _log($"{nif.Name}: канал к серверу установлен"); }
                    backoff = 1000;
                    await link.Completion.WaitAsync(ct);
                    if (k == 0) { st.Status = "переподключение…"; _log($"{nif.Name}: канал оборвался ({link.CloseReason})"); }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { link?.Close(); return; }
                catch (Exception ex)
                {
                    link?.Close(ex.Message);
                    if (k == 0) st.Status = "нет связи: " + ex.Message;
                }
                try { await Task.Delay(backoff, ct); } catch { return; }
                backoff = Math.Min(backoff * 2, 10_000);
            }
        }
    }

    public async Task<IRemote> ConnectAsync(string host, int port, CancellationToken ct)
    {
        for (int i = 0; i < 100 && Session.LinkCount == 0; i++) await Task.Delay(100, ct);
        if (Session.LinkCount == 0) throw new IOException("нет связи с сервером");
        var s = Session.OpenStream(host, port);
        byte status;
        try { status = await s.Opened.WaitAsync(TimeSpan.FromSeconds(25), ct); }
        catch { s.Abort(); throw new IOException("сервер не ответил"); }
        if (status != 0)
        {
            await s.DisposeAsync();
            throw new IOException(status switch { 2 => "адрес запрещён на сервере", 3 => "имя не найдено", _ => "сервер не смог подключиться" });
        }
        return s;
    }

    public void Dispose()
    {
        _cts.Cancel();
        Session.Close();
    }
}
