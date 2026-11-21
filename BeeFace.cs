using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DynamicIsland;

/// Пчёлка: крылышки машут, глаза следят за курсором, иногда моргает.
public class BeeFace : Canvas, ICharacter
{
    const double W = 32, H = 24;
    readonly Ellipse[] eye = new Ellipse[2], pup = new Ellipse[2];
    readonly Ellipse[] wing = new Ellipse[2];
    readonly RotateTransform[] wingRot = { new(), new() };
    readonly Path smile;
    readonly Random rnd = new();
    DateTime nextBlink = DateTime.Now.AddSeconds(3), blinkEnd = DateTime.MinValue;

    static SolidColorBrush B(byte r, byte g, byte b, byte a = 255) => new(Color.FromArgb(a, r, g, b));

    public BeeFace()
    {
        Width = W; Height = H;
        var body = B(0xFF, 0xC2, 0x4B);
        var dark = B(0x2A, 0x20, 0x10);

        // крылья — за тельцем
        for (int i = 0; i < 2; i++)
        {
            wing[i] = new Ellipse { Width = 10.4, Height = 6.4, Fill = B(0xEA, 0xF4, 0xFF, 0x6B), Stroke = B(0xFF, 0xFF, 0xFF, 0x80), StrokeThickness = 0.5 };
            wingRot[i].CenterX = i == 0 ? 10.2 : 0.2;      // «корень» крыла у тельца
            wingRot[i].CenterY = 6.2;
            wing[i].RenderTransform = wingRot[i];
            SetLeft(wing[i], i == 0 ? 1.8 : 19.8); SetTop(wing[i], 0.8);
            Children.Add(wing[i]);
        }

        // усики
        foreach (var (x1, y1, x2, y2) in new[] { (12.5, 5.0, 8.5, 0.8), (19.5, 5.0, 23.5, 0.8) })
        {
            Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = dark, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            var dot = new Ellipse { Width = 2.8, Height = 2.8, Fill = dark };
            SetLeft(dot, x2 - 1.4); SetTop(dot, y2 - 1.4); Children.Add(dot);
        }

        var bodyGeo = new EllipseGeometry(new Point(16, 13.5), 12, 9.5);
        var belly = new Path { Data = bodyGeo, Fill = body };
        Children.Add(belly);

        // полоски — только внутри тельца
        foreach (var (top, h) in new[] { (18.2, 2.3), (21.4, 1.2) })
        {
            var s = new Rectangle { Width = W, Height = h, Fill = dark, Clip = bodyGeo };
            SetLeft(s, 0); SetTop(s, top); Children.Add(s);
        }

        for (int i = 0; i < 2; i++)
        {
            eye[i] = new Ellipse { Width = 7, Height = 7, Fill = Brushes.White, Stroke = B(0x2A, 0x20, 0x10, 0x55), StrokeThickness = 0.5 };
            pup[i] = new Ellipse { Width = 3.2, Height = 3.2, Fill = dark };
            SetLeft(eye[i], 9 + i * 7.5); SetTop(eye[i], 7.5);
            Children.Add(eye[i]); Children.Add(pup[i]);
        }

        smile = new Path { Data = Geometry.Parse("M 13.6,15.8 Q 16,17.6 18.4,15.8"), Stroke = dark, StrokeThickness = 1.1, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        Children.Add(smile);
    }

    public void Tick(Mood mood, bool reduce, System.Drawing.Point cur)
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        if (!reduce && mood != Mood.Sleep && now > nextBlink) { blinkEnd = now.AddMilliseconds(130); nextBlink = now.AddMilliseconds(rnd.Next(3000, 7000)); }
        bool sleep = mood == Mood.Sleep, happy = mood == Mood.Happy;
        bool closed = sleep || happy || now < blinkEnd;

        // крылья: спят — сложены, музыка или ожидание — машут чаще
        if (reduce || sleep) { wingRot[0].Angle = -8; wingRot[1].Angle = 8; }
        else
        {
            int period = mood is Mood.Music or Mood.Listening ? 55 : mood == Mood.Thinking ? 110 : 80;
            bool up = (now.Ticks / TimeSpan.TicksPerMillisecond / period) % 2 == 0;
            double a = up ? 20 : -14;
            wingRot[0].Angle = -a; wingRot[1].Angle = a;
        }

        double d = closed ? (sleep ? 1.2 : happy ? 2.4 : 1.2) : 7;
        for (int i = 0; i < 2; i++)
        {
            eye[i].Height = d; SetTop(eye[i], 7.5 + (7 - d) / 2);
            pup[i].Visibility = closed ? Visibility.Collapsed : Visibility.Visible;
            if (closed) continue;
            double dx = 0, dy = 0;
            if (mood == Mood.Thinking) { dx = 1.4; dy = -1.4; }
            else if (!reduce)
            {
                var c = eye[i].PointToScreen(new Point(3.5, 3.5));
                double vx = cur.X - c.X, vy = cur.Y - c.Y, len = Math.Sqrt(vx * vx + vy * vy);
                if (len > 0.5) { double k = Math.Min(1.7, len / 35) / len; dx = vx * k; dy = vy * k; }
            }
            SetLeft(pup[i], GetLeft(eye[i]) + 1.9 + dx);
            SetTop(pup[i], 9.4 + dy);
        }

        smile.Data = Geometry.Parse(sleep ? "M 13.8,16.4 L 18.2,16.4"
                                  : happy ? "M 12.9,15.2 Q 16,18.6 19.1,15.2"
                                          : "M 13.6,15.8 Q 16,17.6 18.4,15.8");
    }
}
