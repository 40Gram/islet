using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// Прицел по центру выбранного монитора. Окно прозрачно для кликов, всегда сверху и не забирает фокус.
public class CrosshairWindow : Window
{
    const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    static readonly IntPtr HWND_TOPMOST = new(-1);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);

    readonly Canvas canvas = new();
    readonly DispatcherTimer keepTop = new() { Interval = TimeSpan.FromSeconds(2) };
    IntPtr hwnd;
    Settings? cfg;

    public CrosshairWindow()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false; Focusable = false; SnapsToDevicePixels = true; UseLayoutRounding = true;
        Content = canvas;
        keepTop.Tick += (_, _) => { if (hwnd != IntPtr.Zero && IsVisible) SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        Place(); keepTop.Start();
    }

    protected override void OnDpiChanged(DpiScale o, DpiScale n) { base.OnDpiChanged(o, n); Place(); }

    public void Apply(Settings c)
    {
        cfg = c;
        if (!c.CrosshairEnabled) { if (IsVisible) Hide(); return; }
        Build(c);
        if (!IsVisible) Show();
        Place();
    }

    void Build(Settings c)
    {
        canvas.Children.Clear();
        Color col;
        try { col = (Color)ColorConverter.ConvertFromString(c.CrosshairColor); } catch { col = Color.FromRgb(0, 255, 102); }
        double arm = Math.Clamp(c.CrosshairSize, 2, 200), th = Math.Clamp(c.CrosshairThickness, 1, 10), gap = Math.Clamp(c.CrosshairGap, 0, 100);
        bool cross = c.CrosshairStyle is "Cross" or "CrossDot", dot = c.CrosshairStyle is "Dot" or "CrossDot", circle = c.CrosshairStyle == "Circle";
        double half = (cross ? gap + arm : circle ? arm : th * 2) + th + 4;
        double size = Math.Ceiling(half * 2);
        Width = Height = size; canvas.Width = canvas.Height = size;
        double cx = size / 2, cy = size / 2;
        var fill = new SolidColorBrush(col); var outline = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0));

        var segs = new List<(double x1, double y1, double x2, double y2)>();
        if (cross)
        {
            segs.Add((cx - gap - arm, cy, cx - gap, cy)); segs.Add((cx + gap, cy, cx + gap + arm, cy));
            segs.Add((cx, cy - gap - arm, cx, cy - gap)); segs.Add((cx, cy + gap, cx, cy + gap + arm));
        }
        double dotD = Math.Max(3, th * 2);
        void Ring(Brush stroke, double t) => canvas.Children.Add(PlaceEl(new Ellipse { Width = arm * 2, Height = arm * 2, Stroke = stroke, StrokeThickness = t }, cx - arm, cy - arm));
        void Dot(Brush f, double d) => canvas.Children.Add(PlaceEl(new Ellipse { Width = d, Height = d, Fill = f }, cx - d / 2, cy - d / 2));

        foreach (var s in segs) canvas.Children.Add(new Line { X1 = s.x1, Y1 = s.y1, X2 = s.x2, Y2 = s.y2, Stroke = outline, StrokeThickness = th + 2, StrokeStartLineCap = PenLineCap.Flat, StrokeEndLineCap = PenLineCap.Flat });
        if (circle) Ring(outline, th + 2);
        if (dot) Dot(outline, dotD + 2);
        foreach (var s in segs) canvas.Children.Add(new Line { X1 = s.x1, Y1 = s.y1, X2 = s.x2, Y2 = s.y2, Stroke = fill, StrokeThickness = th, StrokeStartLineCap = PenLineCap.Flat, StrokeEndLineCap = PenLineCap.Flat });
        if (circle) Ring(fill, th);
        if (dot) Dot(fill, dotD);
        canvas.Opacity = Math.Clamp(c.CrosshairOpacity, 0.1, 1);
    }

    static UIElement PlaceEl(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }

    void Place()
    {
        if (hwnd == IntPtr.Zero || cfg == null) return;
        var all = Forms.Screen.AllScreens;
        var s = all[Math.Clamp(cfg.CrosshairMonitor, 0, all.Length - 1)];
        for (int pass = 0; pass < 2; pass++)
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int w = (int)Math.Round(Width * dpi), h = (int)Math.Round(Height * dpi);
            SetWindowPos(hwnd, HWND_TOPMOST, s.Bounds.Left + (s.Bounds.Width - w) / 2, s.Bounds.Top + (s.Bounds.Height - h) / 2, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }
}
