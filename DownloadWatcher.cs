using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DynamicIsland;

public record DlInfo(string Name, long Size, double Speed);

/// Следит за временными файлами браузеров (.crdownload, .part, .opdownload) в папке «Загрузки».
/// Общий размер и оставшееся время браузеры так не сообщают, поэтому показываются имя, скачанный объём и скорость.
public class DownloadWatcher
{
    readonly string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    static readonly string[] Exts = { ".crdownload", ".part", ".opdownload", ".download" };
    Dictionary<string, (long size, DateTime t)> prev = new();
    public event Action<DlInfo?>? Changed;
    public event Action<string>? Finished;

    DateTime lastTick = DateTime.MinValue;

    public void Tick()
    {
        if ((DateTime.Now - lastTick).TotalSeconds < 1.8) return;
        lastTick = DateTime.Now;
        try
        {
            if (!Directory.Exists(dir)) return;
            var now = DateTime.Now;
            var cur = new Dictionary<string, (long, DateTime)>();
            DlInfo? top = null;
            foreach (var f in Exts.SelectMany(e => new DirectoryInfo(dir).EnumerateFiles("*" + e)).Where(f => Exts.Contains(f.Extension.ToLowerInvariant())))
            {
                long size = f.Length; double speed = 0;
                if (prev.TryGetValue(f.FullName, out var p) && (now - p.t).TotalSeconds > 0.2) speed = (size - p.size) / (now - p.t).TotalSeconds;
                cur[f.FullName] = (size, now);
                if (top == null || size > top.Size) top = new DlInfo(Path.GetFileNameWithoutExtension(f.Name), size, Math.Max(0, speed));
            }
            foreach (var k in prev.Keys.Where(k => !cur.ContainsKey(k)))
            {
                var final = Path.ChangeExtension(k, null);
                if (File.Exists(final)) Finished?.Invoke(Path.GetFileName(final));
            }
            prev = cur;
            Changed?.Invoke(top);
        }
        catch { }
    }
}
