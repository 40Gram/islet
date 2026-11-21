using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace DynamicIsland;

/// Перенос настроек на другой компьютер: один .zip с настройками, заметками и картинкой персонажа.
/// История буфера и логи не попадают в файл — это личные данные, а не настройки.
public static class Backup
{
    static readonly string[] Files = { "settings.json", "notes.json", "character.png", "eyes.json" };

    public static string Export(string zipPath)
    {
        var dir = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        int n = 0;
        foreach (var name in Files)
        {
            var src = Path.Combine(Settings.Dir, name);
            if (!File.Exists(src)) continue;
            zip.CreateEntryFromFile(src, name, CompressionLevel.Optimal);
            n++;
        }
        if (n == 0) throw new InvalidOperationException("Нечего сохранять: файлов настроек пока нет.");
        return zipPath;
    }

    /// Возвращает число восстановленных файлов. Старые файлы сохраняются рядом как *.bak.
    public static int Import(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        if (!zip.Entries.Any(e => string.Equals(e.Name, "settings.json", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Это не файл настроек Dynamic Island: внутри нет settings.json.");
        Directory.CreateDirectory(Settings.Dir);
        int n = 0;
        foreach (var e in zip.Entries)
        {
            // берём только знакомые имена и игнорируем любые пути внутри архива
            var name = Path.GetFileName(e.Name);
            if (name.Length == 0 || !Files.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            var dest = Path.Combine(Settings.Dir, name);
            try { if (File.Exists(dest)) File.Copy(dest, dest + ".bak", true); } catch { }
            e.ExtractToFile(dest, true);
            n++;
        }
        if (n == 0) throw new InvalidOperationException("В архиве не нашлось файлов настроек.");
        return n;
    }

    public static string SuggestName() => $"DynamicIsland-настройки-{DateTime.Now:yyyy-MM-dd}.zip";
}
