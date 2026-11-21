using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DynamicIsland;

public record PhotoParams(double Lx, double Ly, double Rx, double Ry, double EyeSize, bool Pixelate, int Pixels)
{
    public static PhotoParams From(Settings c) => new(c.PhotoLeftX, c.PhotoLeftY, c.PhotoRightX, c.PhotoRightY, c.PhotoEyeSize, c.PhotoPixelate, c.PhotoPixels);
}

/// Персонаж из вашей фотографии: поверх фото рисуются «живые» глаза, которые следят за курсором и моргают.
public class PhotoHead : Canvas, ICharacter
{
    public static string FilePath => System.IO.Path.Combine(Settings.Dir, "character.png");
    public static bool Exists => System.IO.File.Exists(FilePath);

    readonly double S;
    readonly System.Windows.Controls.Image img = new();
    readonly Ellipse[] white = { new(), new() }, pupil = { new(), new() };
    readonly Random rnd = new();
    BitmapSource? original;
    PhotoParams prm;
    DateTime nextBlink = DateTime.Now.AddSeconds(3), blinkEnd = DateTime.MinValue;

    public PhotoHead(double size, PhotoParams p)
    {
        S = size; Width = Height = size; prm = p;
        Clip = new RectangleGeometry(new Rect(0, 0, S, S), S * 0.22, S * 0.22);
        img.Width = img.Height = S; img.Stretch = Stretch.Fill;
        Children.Add(img);
        for (int i = 0; i < 2; i++)
        {
            white[i].Fill = Brushes.White; white[i].Stroke = new SolidColorBrush(Color.FromArgb(200, 30, 30, 30)); white[i].StrokeThickness = Math.Max(0.5, S / 70);
            pupil[i].Fill = new SolidColorBrush(Color.FromRgb(15, 15, 15));
            Children.Add(white[i]); Children.Add(pupil[i]);
        }
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache; bi.UriSource = new Uri(FilePath); bi.EndInit(); bi.Freeze();
            original = bi;
        }
        catch { original = null; }
        Apply(p);
    }

    public void Apply(PhotoParams p)
    {
        prm = p;
        if (original != null)
        {
            if (p.Pixelate) { img.Source = Pixelate(original, Math.Clamp(p.Pixels, 4, 64)); RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor); }
            else { img.Source = original; RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality); }
        }
        double d = Math.Max(3, S * p.EyeSize), pr = d * 0.48;
        var pts = new[] { (x: p.Lx * S, y: p.Ly * S), (x: p.Rx * S, y: p.Ry * S) };
        for (int i = 0; i < 2; i++)
        {
            white[i].Width = d; white[i].Height = d; SetLeft(white[i], pts[i].x - d / 2); SetTop(white[i], pts[i].y - d / 2);
            pupil[i].Width = pupil[i].Height = pr; SetLeft(pupil[i], pts[i].x - pr / 2); SetTop(pupil[i], pts[i].y - pr / 2);
        }
    }

    /// Пикселизация: усредняем цвет в блоках n×n и показываем без сглаживания (как в Майнкрафте).
    static BitmapSource Pixelate(BitmapSource src, int n)
    {
        var f = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = f.PixelWidth, h = f.PixelHeight;
        var px = new byte[w * h * 4]; f.CopyPixels(px, w * 4, 0);
        var res = new byte[n * n * 4];
        for (int by = 0; by < n; by++)
            for (int bx = 0; bx < n; bx++)
            {
                long b = 0, g = 0, r = 0, a = 0; int cnt = 0;
                int x0 = bx * w / n, x1 = Math.Max(x0 + 1, (bx + 1) * w / n), y0 = by * h / n, y1 = Math.Max(y0 + 1, (by + 1) * h / n);
                for (int y = y0; y < y1 && y < h; y++)
                    for (int x = x0; x < x1 && x < w; x++) { int i = (y * w + x) * 4; b += px[i]; g += px[i + 1]; r += px[i + 2]; a += px[i + 3]; cnt++; }
                if (cnt == 0) cnt = 1;
                int o = (by * n + bx) * 4;
                res[o] = (byte)(b / cnt); res[o + 1] = (byte)(g / cnt); res[o + 2] = (byte)(r / cnt); res[o + 3] = (byte)(a / cnt);
            }
        var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, res, n * 4);
        bmp.Freeze();
        return bmp;
    }

    public void Tick(Mood mood, bool reduce, System.Drawing.Point cur)
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        if (!reduce && mood != Mood.Sleep && now > nextBlink) { blinkEnd = now.AddMilliseconds(130); nextBlink = now.AddMilliseconds(rnd.Next(3000, 7000)); }
        bool closed = mood == Mood.Sleep || now < blinkEnd, happy = mood == Mood.Happy;
        double d = Math.Max(3, S * prm.EyeSize), pr = d * 0.48, maxOff = Math.Max(0, (d - pr) / 2 - 0.3);
        var pts = new[] { (x: prm.Lx * S, y: prm.Ly * S), (x: prm.Rx * S, y: prm.Ry * S) };
        for (int i = 0; i < 2; i++)
        {
            double h = closed ? Math.Max(1, d * 0.14) : happy ? d * 0.45 : d;
            white[i].Height = h; SetTop(white[i], pts[i].y - h / 2);
            pupil[i].Visibility = closed || happy ? Visibility.Collapsed : Visibility.Visible;
            if (closed || happy) continue;
            double dx = 0, dy = 0;
            if (mood == Mood.Thinking) { dx = maxOff * 0.7; dy = -maxOff * 0.7; }
            else if (!reduce)
            {
                var c = PointToScreen(new Point(pts[i].x, pts[i].y));
                double vx = cur.X - c.X, vy = cur.Y - c.Y, len = Math.Sqrt(vx * vx + vy * vy);
                if (len > 0.5) { double k = Math.Min(maxOff, len / 25) / len; dx = vx * k; dy = vy * k; }
            }
            SetLeft(pupil[i], pts[i].x + dx - pr / 2); SetTop(pupil[i], pts[i].y + dy - pr / 2);
        }
    }
}
