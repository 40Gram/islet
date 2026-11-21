using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;

namespace DynamicIsland;

public record ImportResult(bool FaceFound, double Lx, double Ly, double Rx, double Ry, double EyeSize);

/// Загружает фото, находит лицо встроенным детектором Windows (локально, без интернета), вырезает квадрат 128×128
/// и расставляет глаза по пропорциям лица. Если лицо не найдено, берётся центр кадра: глаза можно поставить вручную.
public static class PhotoImport
{
    public static async Task<ImportResult> ImportAsync(string path)
    {
        var bi = new BitmapImage();
        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache; bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze();
        BitmapSource src = bi;
        int maxSide = Math.Max(bi.PixelWidth, bi.PixelHeight);
        if (maxSide > 900)
        {
            double k = 900.0 / maxSide;
            var tb = new TransformedBitmap(bi, new ScaleTransform(k, k)); tb.Freeze(); src = tb;
        }
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0); conv.Freeze();
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4]; conv.CopyPixels(px, w * 4, 0);

        BitmapBounds? face = null;
        try
        {
            using var sb = SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
            using var gray = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Gray8);
            var det = await FaceDetector.CreateAsync();
            var faces = await det.DetectFacesAsync(gray);
            var best = faces.OrderByDescending(f => (long)f.FaceBox.Width * f.FaceBox.Height).FirstOrDefault();
            if (best != null) face = best.FaceBox;
        }
        catch { }

        double side, x0, y0, lx = 0.33, ly = 0.42, rx = 0.67, ry = 0.42, eye = 0.24;
        if (face is { } fb)
        {
            double fx = fb.X, fy = fb.Y, fw = fb.Width, fh = fb.Height;
            side = Math.Min(Math.Min(w, h), fw * 1.6);
            x0 = Math.Clamp(fx + fw / 2 - side / 2, 0, w - side);
            y0 = Math.Clamp(fy + fh / 2 - side / 2 - fh * 0.05, 0, h - side);
            lx = (fx + 0.30 * fw - x0) / side; rx = (fx + 0.70 * fw - x0) / side;
            ly = ry = (fy + 0.38 * fh - y0) / side;
            eye = Math.Clamp(0.30 * fw / side, 0.12, 0.34);
        }
        else { side = Math.Min(w, h); x0 = (w - side) / 2; y0 = (h - side) / 2; }

        int s = Math.Max(8, (int)Math.Floor(side));
        int ix = Math.Clamp((int)Math.Floor(x0), 0, w - s), iy = Math.Clamp((int)Math.Floor(y0), 0, h - s);
        var crop = new CroppedBitmap(conv, new Int32Rect(ix, iy, s, s));
        double outK = 128.0 / s;
        var scaled = new TransformedBitmap(crop, new ScaleTransform(outK, outK));
        var enc = new PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(scaled));
        System.IO.Directory.CreateDirectory(Settings.Dir);
        using (var fs = System.IO.File.Create(PhotoHead.FilePath)) enc.Save(fs);

        return new ImportResult(face != null, Math.Clamp(lx, 0.05, 0.95), Math.Clamp(ly, 0.05, 0.95), Math.Clamp(rx, 0.05, 0.95), Math.Clamp(ry, 0.05, 0.95), eye);
    }
}
