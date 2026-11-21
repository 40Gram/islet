using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// Окно для проверки записи: гарантированно меняет картинку каждый кадр экрана,
/// чтобы измерялась скорость захвата, а не неподвижный рабочий стол.
public class MotionWindow : Window
{
    readonly Canvas canvas = new();
    readonly Rectangle bar = new() { Width = 90, Height = 180, Fill = Brushes.White };
    readonly TextBlock num = new() { FontSize = 64, FontWeight = FontWeights.Bold, Foreground = Brushes.Lime, FontFamily = new FontFamily("Consolas") };
    int n;
    double x;
    readonly double w = 900, h = 300;

    public MotionWindow(int monitorIndex)
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true;
        ShowInTaskbar = false; Background = Brushes.Black; Width = w; Height = h;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var all = Forms.Screen.AllScreens;
        var s = all[Math.Clamp(monitorIndex, 0, all.Length - 1)].Bounds;
        var dpi = 1.0;
        Left = s.Left + (s.Width / dpi - w) / 2; Top = s.Top + (s.Height / dpi - h) / 2;
        Canvas.SetTop(bar, 60); Canvas.SetLeft(num, 20); Canvas.SetTop(num, 210);
        canvas.Children.Add(bar); canvas.Children.Add(num);
        canvas.Children.Add(new TextBlock { Text = "Идёт проверка записи — не закрывайте это окно", Foreground = Brushes.Gray, FontSize = 18, Margin = new Thickness(20, 10, 0, 0) });
        Content = canvas;
        CompositionTarget.Rendering += Frame;
        Closed += (_, _) => CompositionTarget.Rendering -= Frame;
    }

    void Frame(object? s, EventArgs e)
    {
        n++;
        x += 14; if (x > w - bar.Width) x = 0;
        Canvas.SetLeft(bar, x);
        bar.Fill = new SolidColorBrush(Color.FromRgb((byte)(n * 7), (byte)(255 - n * 5), (byte)(n * 13)));
        num.Text = "кадр " + n;
    }
}
