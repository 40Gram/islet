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
