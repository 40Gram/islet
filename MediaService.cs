using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace DynamicIsland;

public record MediaInfo(string Title, string Artist, bool Playing, BitmapImage? Cover);

/// Данные приходят от любого приложения, публикующего сессию в системном медиа-контроле Windows
/// (Spotify, браузеры, плееры). Если приложение этого не делает, панель показывает «нет воспроизведения».
public class MediaService
{
    GlobalSystemMediaTransportControlsSessionManager? mgr;
    GlobalSystemMediaTransportControlsSession? ses;
    public event Action<MediaInfo?>? Changed;
    bool playing;
    string lastKey = "", sesId = "";
    BitmapImage? lastCover;

    public (TimeSpan pos, TimeSpan dur)? Timeline()
    {
        try
        {
            var s = ses; if (s == null) return null;
            var t = s.GetTimelineProperties();
            var dur = t.EndTime - t.StartTime; if (dur <= TimeSpan.Zero) return null;
            var pos = t.Position - t.StartTime;
            if (playing) pos += DateTimeOffset.Now - t.LastUpdatedTime;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero; if (pos > dur) pos = dur;
            return (pos, dur);
        }
        catch { return null; }
    }

    public async Task InitAsync()
    {
        try
        {
            mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            mgr.CurrentSessionChanged += (_, _) => Hook();
            mgr.SessionsChanged += (_, _) => Hook();
            Hook();
        }
        catch { Changed?.Invoke(null); }
    }

    void Hook()
    {
        if (ses != null) { ses.MediaPropertiesChanged -= OnChg; ses.PlaybackInfoChanged -= OnChg; }
        ses = mgr?.GetCurrentSession();
        sesId = ses?.SourceAppUserModelId ?? "";
        if (ses != null) { ses.MediaPropertiesChanged += OnChg; ses.PlaybackInfoChanged += OnChg; }
        _ = Refresh();
    }

    void OnChg(object? s, object a) => _ = Refresh();

    async Task Refresh()
    {
        var s = ses;
        if (s == null) { Changed?.Invoke(null); return; }
        try
        {
            var status = s.GetPlaybackInfo().PlaybackStatus;
            // Закрытое или остановленное приложение: показывать его обложку больше не нужно.
            if (status is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed
                       or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped)
            { playing = false; Changed?.Invoke(null); return; }
            var p = await s.TryGetMediaPropertiesAsync();
            playing = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            BitmapImage? img = null;
            var key = p.Title + "|" + p.Artist;
            if (key == lastKey && lastCover != null) img = lastCover; // та же дорожка: обложку заново не декодируем
            else if (p.Thumbnail != null)
            {
                try
                {
                    using var rs = await p.Thumbnail.OpenReadAsync();
                    using var st = rs.AsStreamForRead();
                    var ms = new MemoryStream(); await st.CopyToAsync(ms); ms.Position = 0;
                    // Раньше обложка ужималась до 256 px, а на экране растягивалась почти вдвое — отсюда «пиксели».
                    // Теперь берётся родной размер, но не больше 640 px (чтобы не держать в памяти огромные картинки).
                    int nativeW = 0;
                    try { nativeW = System.Windows.Media.Imaging.BitmapFrame.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).PixelWidth; } catch { }
                    ms.Position = 0;
                    img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad;
                    if (nativeW > 640) img.DecodePixelWidth = 640;   // с запасом для крупной обложки на экране 150 %
                    img.StreamSource = ms; img.EndInit(); img.Freeze();
                    lastKey = key; lastCover = img;
                }
                catch { img = null; }
            }
            Changed?.Invoke(new MediaInfo(p.Title, p.Artist, playing, img));
        }
        catch { Changed?.Invoke(null); }
    }

    /// Повторная проверка: приложение могли закрыть, а сессия ещё висит.
    public void Poll()
    {
        try
        {
            var cur = mgr?.GetCurrentSession();
            var id = cur?.SourceAppUserModelId ?? "";
            if (id != sesId) { Hook(); return; }
            _ = Refresh();
        }
        catch { }
    }

    public async Task PlayPause() { try { if (ses != null) await ses.TryTogglePlayPauseAsync(); } catch { } }
    public async Task Next() { try { if (ses != null) await ses.TrySkipNextAsync(); } catch { } }
    public async Task Prev() { try { if (ses != null) await ses.TrySkipPreviousAsync(); } catch { } }
}
