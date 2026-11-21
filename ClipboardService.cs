using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

public class ClipEntry
{
    public string Text { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
    public bool Pinned { get; set; }
    /// Если в буфер скопированы файлы или папки, здесь их пути (сами файлы приложение не копирует и не хранит).
    public List<string> Files { get; set; } = new();
    [JsonIgnore] public bool IsFiles => Files.Count > 0;
    /// Скопированная картинка (в том числе снимок экрана): лежит отдельным png рядом с настройками.
    public string Image { get; set; } = "";
    public int ImgW { get; set; }
    public int ImgH { get; set; }
    /// Ключ картинки «IMG:ширинаxвысота:отпечаток» — по нему узнаём, что это та же самая картинка.
    public string Key { get; set; } = "";
    [JsonIgnore] public bool IsImage => Image.Length > 0;
    [JsonIgnore] public string Glyph => IsImage ? "🖼" : IsFiles ? "📄" : "T";
    /// Кнопка «сохранить в файл» нужна только картинкам.
    [JsonIgnore] public Visibility ImageOnly => IsImage ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public ImageSource? Thumb
    {
        get
        {
            if (!IsImage || !File.Exists(Image)) return null;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bi.DecodePixelHeight = 160;   // запас под масштаб экрана 125–200 %
                bi.UriSource = new Uri(Image); bi.EndInit(); bi.Freeze();
                return bi;
            }
            catch { return null; }
        }
    }
    [JsonIgnore] public string Preview
    {
        get
        {
            if (IsImage) return L.T($"Картинка {ImgW}×{ImgH}");
            if (IsFiles)
            {
                string Name(string f) => (Directory.Exists(f) ? "📁 " : "📄 ") + Path.GetFileName(f.TrimEnd('\\', '/'));
                var s = Files.Count == 1 ? Name(Files[0]) : L.T($"📎 {Files.Count} файлов: ") + string.Join(", ", Files.Take(3).Select(f => Path.GetFileName(f.TrimEnd('\\', '/')))) + (Files.Count > 3 ? "…" : "");
                return s.Length > 90 ? s[..90] + "…" : s;
            }
            return (Text.Length > 90 ? Text[..90] + "…" : Text).Replace('\r', ' ').Replace('\n', ' ');
        }
    }
    public string Source { get; set; } = "";
    [JsonIgnore] public string Sub => (IsImage ? L.T("картинка · ") : "") + (IsFiles ? (Files.Count == 1 ? L.T("файл · ") : L.T($"{Files.Count} файлов · ")) : "") + (Source.Length > 0 ? Source + " · " : "") + Ago(Time) + (Pinned ? " · 📌" : "");
    static string Ago(DateTime t) { var d = DateTime.Now - t; return d.TotalMinutes < 1 ? L.T("сейчас") : d.TotalMinutes < 60 ? L.T($"{(int)d.TotalMinutes} мин") : d.TotalHours < 24 ? L.T($"{(int)d.TotalHours} ч") : t.ToString("dd.MM"); }
    [JsonIgnore] public string Stamp => Time.ToString("dd.MM HH:mm") + (Pinned ? "  📌" : "");
}

/// Текст и файлы (хранятся пути, не содержимое файлов). Содержимое, помеченное менеджерами паролей как исключённое из мониторинга, не сохраняется.
public class ClipboardService
{
    public ObservableCollection<ClipEntry> Items { get; } = new();
    readonly Settings cfg;
    public event Action<ClipEntry>? Added;
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    static string OwnerName()
    {
        try
        {
            var h = GetClipboardOwner(); if (h == IntPtr.Zero) return "";
            GetWindowThreadProcessId(h, out var pid);
            if (pid == (uint)Environment.ProcessId) return Branding.Name;
            return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
        }
        catch { return ""; }
    }
    static string FilePath => Path.Combine(Settings.Dir, "clipboard.json");
    /// Картинки держим не в настройках, а рядом с временными файлами.
    public static string ImageDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "clips");

    public ClipboardService(Settings c)
    {
        cfg = c;
        try
        {
            if (File.Exists(FilePath))
                foreach (var e in JsonSerializer.Deserialize<ClipEntry[]>(File.ReadAllText(FilePath)) ?? Array.Empty<ClipEntry>())
                    Items.Add(e);
        }
        catch { }
        Prune();
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(Items.ToArray())); }
        catch { }
    }

    void DropImage(ClipEntry e)
    {
        if (!e.IsImage) return;
        try { if (File.Exists(e.Image)) File.Delete(e.Image); } catch { }
    }

    public void Prune()
    {
        var cut = DateTime.Now.AddDays(-cfg.HistoryDays);
        foreach (var e in Items.Where(x => !x.Pinned && x.Time < cut).ToList()) { DropImage(e); Items.Remove(e); }
        while (Items.Count(x => !x.Pinned) > cfg.HistoryMax) { var e = Items.Last(x => !x.Pinned); DropImage(e); Items.Remove(e); }
        Save();
    }

    public void OnClipboardChanged()
    {
        string? t = null;
        List<string>? files = null;
        BitmapSource? img = null;
        byte[]? png = null;
        for (int i = 0; i < 3 && t == null; i++)
        {
            try
            {
                if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) return;
                if (Clipboard.ContainsImage() && !Clipboard.ContainsFileDropList())
                {
                    img = Clipboard.GetImage();
                    if (img == null) return;
                    png = EncodePng(img);
                    if (png == null) return;
                    // ключ по самой картинке: Windows присылает уведомление об одной вставке
                    // по нескольку раз, и по времени одна картинка превращалась в две записи
                    t = $"IMG:{img.PixelWidth}x{img.PixelHeight}:{Fingerprint(png)}";
                }
                else if (Clipboard.ContainsFileDropList())
                {
                    files = Clipboard.GetFileDropList().Cast<string>().Take(100).ToList();
                    t = string.Join("\n", files);
                }
                else
                {
                    if (!Clipboard.ContainsText()) return;
                    t = Clipboard.GetText();
                }
            }
            catch (System.Runtime.InteropServices.COMException) { System.Threading.Thread.Sleep(30); }
        }
        if (string.IsNullOrWhiteSpace(t)) return;
        var old = Items.FirstOrDefault(x => (x.Key.Length > 0 ? x.Key : x.Text) == t);
        bool pin = old?.Pinned ?? false;
        string reuse = old?.Image ?? "";
        if (old != null) Items.Remove(old);
        var entry = new ClipEntry
        {
            Text = png == null ? t : "", Key = png == null ? "" : t,
            Files = files ?? new List<string>(), Pinned = pin, Source = OwnerName()
        };
        if (png != null)
        {
            entry.ImgW = img!.PixelWidth; entry.ImgH = img.PixelHeight;
            // та же картинка уже лежит на диске — второй файл не нужен
            if (reuse.Length > 0 && File.Exists(reuse)) entry.Image = reuse;
            else if (!SaveImage(entry, png)) return;
        }
        Items.Insert(0, entry);
        Prune();
        if (old == null) Added?.Invoke(entry);
    }

    /// Возвращает текст ошибки или null. Для файлов кладёт в буфер список файлов (если они ещё на месте).
    /// Сохраняет картинку в png рядом с программой. false — если не вышло (тогда запись не добавляем).
    static byte[]? EncodePng(BitmapSource img)
    {
        try
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
        catch { return null; }
    }

    /// Короткий отпечаток содержимого: одинаковые картинки дают одинаковую строку.
    static string Fingerprint(byte[] data) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))[..16];

    static bool SaveImage(ClipEntry e, byte[] png)
    {
        try
        {
            Directory.CreateDirectory(ImageDir);
            var path = Path.Combine(ImageDir, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            File.WriteAllBytes(path, png);
            e.Image = path;
            return true;
        }
        catch { return false; }
    }

    public string? Copy(ClipEntry e)
    {
        try
        {
            if (e.IsImage)
            {
                if (!File.Exists(e.Image)) return "Картинка уже удалена.";
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bi.UriSource = new Uri(e.Image); bi.EndInit(); bi.Freeze();
                Clipboard.SetImage(bi);
                return null;
            }
            if (e.IsFiles)
            {
                var existing = e.Files.Where(f => File.Exists(f) || Directory.Exists(f)).ToList();
                if (existing.Count == 0) return "Файлы уже перемещены или удалены.";
                var sc = new System.Collections.Specialized.StringCollection();
                sc.AddRange(existing.ToArray());
                Clipboard.SetFileDropList(sc);
                return existing.Count < e.Files.Count ? $"Часть файлов не найдена: скопировано {existing.Count} из {e.Files.Count}." : null;
            }
            Clipboard.SetText(e.Text);
            return null;
        }
        catch { return "Не удалось записать в буфер обмена."; }
    }

    public void TogglePin(ClipEntry e)
    {
        int i = Items.IndexOf(e);
        if (i < 0) return;
        e.Pinned = !e.Pinned;
        Items.RemoveAt(i); Items.Insert(i, e); Save();
    }

    public void Remove(ClipEntry e) { DropImage(e); Items.Remove(e); Save(); }

    public void Clear()
    {
        foreach (var e in Items) DropImage(e);
        Items.Clear(); Save();
    }
}
