namespace NetBond;

/// <summary>A set of domains; a domain matches if it or any parent domain is in the set.</summary>
public sealed class DomainSet
{
    HashSet<string> _set = new(StringComparer.OrdinalIgnoreCase);
    public int Count => _set.Count;

    public void Replace(HashSet<string> s) => _set = s;

    public bool Match(string name)
    {
        var set = _set;
        if (set.Count == 0) return false;
        name = name.TrimEnd('.');
        while (true)
        {
            if (set.Contains(name)) return true;
            int dot = name.IndexOf('.');
            if (dot < 0) return false;
            name = name[(dot + 1)..];
        }
    }

    public static string? Normalize(string s)
    {
        s = s.Trim().TrimEnd('.').ToLowerInvariant();
        if (s.StartsWith("http://")) s = s[7..];
        if (s.StartsWith("https://")) s = s[8..];
        int slash = s.IndexOfAny(new[] { '/', ':', '?' });
        if (slash >= 0) s = s[..slash];
        if (s.StartsWith("www.")) s = s[4..];
        if (s.Length < 3 || !s.Contains('.') || s.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_'))) return null;
        return s;
    }
}

/// <summary>
/// Ad/tracker list (AdGuard DNS filter, made for DNS blocking — few broken sites) and an adult-sites list
/// (StevenBlack porn-only). Downloaded once a day, kept on disk so they work right after a restart.
/// </summary>
public sealed class Blocklists
{
    public readonly DomainSet Ads = new(), AdsAllow = new(), Adult = new();
    public DateTime Updated { get; private set; }
    readonly string _dir;
    readonly Action<string> _log;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };

    const string AdsUrl = "https://adguardteam.github.io/AdGuardSDNSFilter/Filters/filter.txt";
    const string AdultUrl = "https://raw.githubusercontent.com/StevenBlack/hosts/master/alternates/porn-only/hosts";

    public Blocklists(string dir, Action<string> log) { _dir = dir; _log = log; }

    string AdsFile => Path.Combine(_dir, "ads.txt");
    string AdultFile => Path.Combine(_dir, "adult.txt");

    public void LoadFromDisk()
    {
        try { if (File.Exists(AdsFile)) LoadAds(File.ReadLines(AdsFile)); } catch { }
        try { if (File.Exists(AdultFile)) Adult.Replace(ParseHosts(File.ReadLines(AdultFile))); } catch { }
        if (File.Exists(AdsFile)) Updated = File.GetLastWriteTimeUtc(AdsFile);
    }

    /// <summary>Downloads fresh lists if the ones on disk are older than a day.</summary>
    public async Task RefreshAsync(bool force = false)
    {
        if (!force && Ads.Count > 0 && DateTime.UtcNow - Updated < TimeSpan.FromHours(24)) return;
        Directory.CreateDirectory(_dir);
        try
        {
            var text = await Http.GetStringAsync(AdsUrl);
            var lines = text.Split('\n');
            LoadAds(lines);
            if (Ads.Count > 1000) await File.WriteAllTextAsync(AdsFile, text);
            Updated = DateTime.UtcNow;
        }
        catch (Exception ex) { _log("Блокировщик: список рекламы не скачался: " + ex.Message); }
        try
        {
            var text = await Http.GetStringAsync(AdultUrl);
            var set = ParseHosts(text.Split('\n'));
            if (set.Count > 1000) { Adult.Replace(set); await File.WriteAllTextAsync(AdultFile, text); }
        }
        catch (Exception ex) { _log("Блокировщик: список «18+» не скачался: " + ex.Message); }
        _log($"Блокировщик: в списках {Ads.Count:N0} рекламных и {Adult.Count:N0} сайтов «18+»");
    }

    void LoadAds(IEnumerable<string> lines)
    {
        var block = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            var l = raw.Trim();
            if (l.Length == 0 || l[0] is '!' or '#') continue;
            bool ex = l.StartsWith("@@");
            if (ex) l = l[2..];
            // only plain "||domain^" rules; rules with options ($...) or wildcards are skipped
            if (!l.StartsWith("||") || !l.EndsWith('^') || l.Contains('*') || l.Contains('$')) continue;
            var d = l[2..^1];
            if (d.Length == 0 || d.Contains('/')) continue;
            (ex ? allow : block).Add(d);
        }
        if (block.Count == 0) return;
        Ads.Replace(block);
        AdsAllow.Replace(allow);
    }

    static HashSet<string> ParseHosts(IEnumerable<string> lines)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            var l = raw.Trim();
            if (l.Length == 0 || l[0] == '#') continue;
            var p = l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2 || p[0] is not ("0.0.0.0" or "127.0.0.1")) continue;
            if (p[1] is "localhost" or "0.0.0.0" or "localhost.localdomain" or "local") continue;
            set.Add(p[1]);
        }
        return set;
    }
}

/// <summary>
/// The router's lists: several sources merged into one set (hosts files, "||domain^" rules and plain domain lists
/// are all understood), plus built-in lists: ad networks of adult/casino/game sites, and the adult sites themselves
/// that must keep working (only their ads are blocked).
/// </summary>
public sealed class RouterLists
{
    public sealed record Source(string Id, string Name, string Url);

    public static readonly Source[] Sources =
    {
        new("hagezi-pro", "HaGeZi Pro (реклама, трекеры)", "https://raw.githubusercontent.com/hagezi/dns-blocklists/main/wildcard/pro-onlydomains.txt"),
        new("stevenblack", "StevenBlack (реклама, вредоносные)", "https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts"),
        new("adguard-cname", "AdGuard — скрытые трекеры (CNAME)", "https://raw.githubusercontent.com/AdguardTeam/cname-trackers/master/data/combined_disguised_trackers_justdomains.txt"),
        new("hagezi-popup", "HaGeZi — всплывающая реклама", "https://raw.githubusercontent.com/hagezi/dns-blocklists/main/wildcard/popupads-onlydomains.txt"),
    };
    const string AdultUrl = "https://raw.githubusercontent.com/StevenBlack/hosts/master/alternates/porn-only/hosts";

    /// <summary>Ad networks used by adult sites, casinos, "AI girlfriend" apps and mobile games.</summary>
    public static readonly string[] AdNetworks =
    {
        "exoclick.com", "exosrv.com", "exdynsrv.com", "realsrv.com", "pemsrv.com", "trafficjunky.com", "trafficjunky.net",
        "juicyads.com", "juicyads.me", "trafficstars.com", "tsyndicate.com", "adsterra.com", "popads.net", "popcash.net",
        "propellerads.com", "propellerclick.com", "onclickads.net", "onclkds.com", "clickadu.com", "hilltopads.net",
        "adcash.com", "plugrush.com", "trafficfactory.biz", "ero-advertising.com", "twinred.com", "adspyglass.com",
        "galaksion.com", "admaven.com", "ad-maven.com", "clickaine.com", "richads.com", "adxpansion.com", "trafficshop.com",
        "tubecorporate.com", "crakrevenue.com", "a-ads.com", "adnium.com", "trafficforce.com", "pushground.com",
    };

    /// <summary>Adult sites and their video servers: never blocked by the ad lists (their ads are).</summary>
    public static readonly string[] AdultSites =
    {
        "pornhub.com", "phncdn.com", "xvideos.com", "xvideos-cdn.com", "xnxx.com", "xnxx-cdn.com", "xhamster.com", "xhcdn.com",
        "redtube.com", "rdtcdn.com", "youporn.com", "ypncdn.com", "spankbang.com", "chaturbate.com", "highwebmedia.com",
        "onlyfans.com", "stripchat.com", "eporner.com", "tube8.com", "porntrex.com", "txxx.com",
    };

    public readonly DomainSet Block = new(), AdultSet = new(), Networks = new(), AdultOk = new();
    public Dictionary<string, int> Counts { get; private set; } = new();
    public DateTime Updated { get; private set; }
    public string? LastError { get; private set; }
    readonly string _dir;
    readonly Action<string> _log;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public RouterLists(string dir, Action<string> log)
    {
        _dir = dir; _log = log;
        Networks.Replace(new HashSet<string>(AdNetworks, StringComparer.OrdinalIgnoreCase));
        AdultOk.Replace(new HashSet<string>(AdultSites, StringComparer.OrdinalIgnoreCase));
    }

    string FileOf(string id) => Path.Combine(_dir, id + ".txt");

    public void LoadFromDisk()
    {
        Merge();
        var f = FileOf(Sources[0].Id);
        if (File.Exists(f)) Updated = File.GetLastWriteTime(f);
    }

    /// <summary>Downloads all lists; a list that fails keeps its previous copy.</summary>
    public async Task UpdateAsync()
    {
        Directory.CreateDirectory(_dir);
        var errors = new List<string>();
        foreach (var src in Sources.Append(new Source("adult", "18+", AdultUrl)))
        {
            try
            {
                var text = await Http.GetStringAsync(src.Url);
                if (Parse(text.Split('\n')).Count < 100) throw new IOException("список пустой");
                await File.WriteAllTextAsync(FileOf(src.Id), text);
            }
            catch (Exception ex) { errors.Add($"{src.Name}: {ex.Message}"); }
        }
        LastError = errors.Count == 0 ? null : string.Join("; ", errors);
        if (errors.Count < Sources.Length + 1) Updated = DateTime.Now;
        Merge();
        _log($"Списки обновлены: блокируется {Block.Count:N0} адресов" + (LastError != null ? " (не скачались: " + LastError + ")" : ""));
    }

    void Merge()
    {
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<string, int>();
        foreach (var s in Sources)
        {
            try
            {
                if (!File.Exists(FileOf(s.Id))) continue;
                var set = Parse(File.ReadLines(FileOf(s.Id)));
                counts[s.Id] = set.Count;
                all.UnionWith(set);
            }
            catch { }
        }
        all.UnionWith(AdNetworks);
        Block.Replace(all);
        Counts = counts;
        try { if (File.Exists(FileOf("adult"))) AdultSet.Replace(Parse(File.ReadLines(FileOf("adult")))); } catch { }
        GC.Collect();
    }

    /// <summary>Understands hosts files, "||domain^" rules and plain lists of domains.</summary>
    public static HashSet<string> Parse(IEnumerable<string> lines)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            var l = raw.Trim();
            if (l.Length == 0 || l[0] is '#' or '!' || l.StartsWith("@@")) continue;
            string d;
            if (l.StartsWith("||"))
            {
                if (!l.EndsWith('^') || l.Contains('*') || l.Contains('$')) continue;
                d = l[2..^1];
            }
            else
            {
                var p = l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 2 && p[0] is "0.0.0.0" or "127.0.0.1") d = p[1];
                else if (p.Length == 1) d = p[0].StartsWith("*.") ? p[0][2..] : p[0];
                else continue;
            }
            d = d.TrimEnd('.').ToLowerInvariant();
            if (d.Length < 3 || !d.Contains('.') || d is "localhost.localdomain" || d.Contains('/')) continue;
            set.Add(d);
        }
        return set;
    }
}
