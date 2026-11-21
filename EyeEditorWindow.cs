using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// Окно настройки персонажа из фото: перетащите кружки на глаза, подберите размер, включите пикселизацию.
public class EyeEditorWindow : Window
{
    const double Box = 300;
    readonly Settings cfg;
    readonly Action? applied;
    double lx, ly, rx, ry, eye;
    bool pix;
    int pixels;
    readonly Canvas edit = new() { Width = Box, Height = Box, Background = Brushes.Transparent, ClipToBounds = true };
    readonly Ellipse mL = new(), mR = new();
    readonly PhotoHead preview;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(33) };
    int drag = -1;

    PhotoParams Now() => new(lx, ly, rx, ry, eye, pix, pixels);
    static double Dist(Point p, double x, double y) => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y));

    public EyeEditorWindow(Settings c, Action? onApplied, string hint)
    {
        cfg = c; applied = onApplied;
        lx = c.PhotoLeftX; ly = c.PhotoLeftY; rx = c.PhotoRightX; ry = c.PhotoRightY; eye = c.PhotoEyeSize; pix = c.PhotoPixelate; pixels = c.PhotoPixels;
        Title = "Персонаж из фото"; Width = 700; Height = 470; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)FindResource("BgBrush"); Foreground = (Brush)FindResource("TextBrush"); FontFamily = (FontFamily)FindResource("UiFont"); FontSize = 13;
        var accent = (Brush)FindResource("AccentBrush");
        var dim = (Brush)FindResource("DimBrush");

        var bi = new BitmapImage();
        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache; bi.UriSource = new Uri(PhotoHead.FilePath); bi.EndInit(); bi.Freeze();
        edit.Children.Add(new System.Windows.Controls.Image { Source = bi, Width = Box, Height = Box, Stretch = Stretch.Fill, IsHitTestVisible = false });
        foreach (var m in new[] { mL, mR })
        {
            m.Stroke = accent; m.StrokeThickness = 2; m.Fill = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)); m.IsHitTestVisible = false;
            edit.Children.Add(m);
        }
        edit.MouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(edit);
            drag = Dist(p, lx * Box, ly * Box) <= Dist(p, rx * Box, ry * Box) ? 0 : 1;
            edit.CaptureMouse(); Move(p);
        };
        edit.MouseMove += (_, e) => { if (drag >= 0 && e.LeftButton == MouseButtonState.Pressed) Move(e.GetPosition(edit)); };
        edit.MouseLeftButtonUp += (_, _) => { drag = -1; edit.ReleaseMouseCapture(); };

        preview = new PhotoHead(160, Now());

        var sEye = new Slider { Minimum = 0.08, Maximum = 0.42, Value = eye, Margin = new Thickness(0, 0, 0, 8) };
        sEye.ValueChanged += (_, e) => { eye = e.NewValue; Sync(); };
        var sPix = new Slider { Minimum = 8, Maximum = 32, Value = pixels, TickFrequency = 1, IsSnapToTickEnabled = true, IsEnabled = pix, Margin = new Thickness(0, 0, 0, 8) };
        sPix.ValueChanged += (_, e) => { pixels = (int)e.NewValue; Sync(); };
        var cPix = new CheckBox { Content = "Пикселизация (как в Майнкрафте)", IsChecked = pix, Margin = new Thickness(0, 4, 0, 4) };
        cPix.Checked += (_, _) => { pix = true; sPix.IsEnabled = true; Sync(); };
        cPix.Unchecked += (_, _) => { pix = false; sPix.IsEnabled = false; Sync(); };

        var save = new Button { Content = "Сохранить", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) =>
        {
            cfg.PhotoLeftX = lx; cfg.PhotoLeftY = ly; cfg.PhotoRightX = rx; cfg.PhotoRightY = ry; cfg.PhotoEyeSize = eye;
            cfg.PhotoPixelate = pix; cfg.PhotoPixels = pixels; cfg.Character = "Photo"; cfg.Save();
            applied?.Invoke(); Close();
        };
        var cancel = new Button { Content = "Отмена" };
        cancel.Click += (_, _) => Close();

        var right = new StackPanel { Margin = new Thickness(18, 0, 0, 0), Width = 320 };
        right.Children.Add(new Border { Width = 176, Height = 176, CornerRadius = new CornerRadius(14), Background = (Brush)FindResource("CardBrush"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8), Child = preview });
        right.Children.Add(new TextBlock { Text = hint.Length > 0 ? hint : "Перетащите кружки на глаза: при клике ближайший кружок прыгает в это место.", TextWrapping = TextWrapping.Wrap, Foreground = dim, Margin = new Thickness(0, 10, 0, 10) });
        right.Children.Add(new TextBlock { Text = "Размер глаз", Foreground = dim });
        right.Children.Add(sEye);
        right.Children.Add(cPix);
        right.Children.Add(new TextBlock { Text = "Пикселей по стороне", Foreground = dim });
        right.Children.Add(sPix);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        btns.Children.Add(save); btns.Children.Add(cancel);
        right.Children.Add(btns);

        var root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18) };
        root.Children.Add(new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = edit, VerticalAlignment = VerticalAlignment.Top, Width = Box, Height = Box });
        root.Children.Add(right);
        Content = root;

        Sync();
        tick.Tick += (_, _) => preview.Tick(Mood.Normal, false, Forms.Cursor.Position);
        tick.Start();
        Closed += (_, _) => tick.Stop();
    }

    void Move(Point p)
    {
        double nx = Math.Clamp(p.X / Box, 0, 1), ny = Math.Clamp(p.Y / Box, 0, 1);
        if (drag == 0) { lx = nx; ly = ny; } else if (drag == 1) { rx = nx; ry = ny; }
        Sync();
    }

    void Sync()
    {
        double d = eye * Box;
        foreach (var (m, x, y) in new[] { (mL, lx, ly), (mR, rx, ry) })
        {
            m.Width = m.Height = d; Canvas.SetLeft(m, x * Box - d / 2); Canvas.SetTop(m, y * Box - d / 2);
        }
        preview.Apply(Now());
    }
}
