using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DynamicIsland;

/// Пиксельная голова 8×8 («блочный» персонаж): глаза водят за курсором, моргает.
public class BlockHead : Canvas, ICharacter
{
    const double C = 3;
    static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    readonly Brush skin = B("#C89B6D"), hair = B("#161616"), brow = B("#9A7550"), white = B("#E6E6E6"), pupil = B("#161616"), must = B("#3A2A1C"), lidBrush = B("#5A4026");
    readonly Rectangle[][] slot = new Rectangle[2][];
    readonly Rectangle[] lid = new Rectangle[2];
    readonly Random rnd = new();
    DateTime nextBlink = DateTime.Now.AddSeconds(3), blinkEnd = DateTime.MinValue;

    Rectangle Rect(double x, double y, double w, double h, Brush fill)
    {
        var r = new Rectangle { Width = w, Height = h, Fill = fill, SnapsToDevicePixels = true };
        SetLeft(r, x); SetTop(r, y); Children.Add(r); return r;
    }

    public BlockHead()
    {
        Width = 8 * C; Height = 8 * C; SnapsToDevicePixels = true;
        Rect(0, 0, 8 * C, 8 * C, skin);
        Rect(0, 0, 8 * C, C, hair);                 // верхний ряд волос
        Rect(4 * C, C, 4 * C, C, hair);             // волосы справа
        Rect(6 * C, 2 * C, 2 * C, C, hair);
        Rect(1 * C, 2 * C, 2 * C, C, brow);         // брови
        Rect(5 * C, 2 * C, C, C, brow);
        for (int e = 0; e < 2; e++)
        {
            int c0 = e == 0 ? 1 : 5;
            slot[e] = new[] { Rect(c0 * C, 3 * C, C, C, white), Rect((c0 + 1) * C, 3 * C, C, C, white) };
            lid[e] = Rect(c0 * C, 3 * C + 1.2, 2 * C, 1.5, lidBrush);
            lid[e].Visibility = Visibility.Collapsed;
        }
        Rect(3 * C, 5 * C, 2 * C, C, Brushes.Black);   // рот
        Rect(3 * C, 6 * C, 2 * C, C, brow);            // нижняя губа
    }

    // Положение курсора используется только локально для анимации и никуда не отправляется.
    public void Tick(Mood mood, bool reduce, System.Drawing.Point cur)
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        if (!reduce && mood != Mood.Sleep && now > nextBlink) { blinkEnd = now.AddMilliseconds(130); nextBlink = now.AddMilliseconds(rnd.Next(3000, 7000)); }
        bool closed = mood == Mood.Sleep || mood == Mood.Happy || now < blinkEnd;

        for (int e = 0; e < 2; e++)
        {
            lid[e].Visibility = closed ? Visibility.Visible : Visibility.Collapsed;
            if (closed) { slot[e][0].Fill = slot[e][1].Fill = skin; continue; }
            int p = e == 0 ? 1 : 0;                                 // по умолчанию зрачки смотрят к носу, как на исходной картинке
            if (mood == Mood.Thinking) p = 1;                       // «думает»: взгляд вправо
            else if (!reduce)
            {
                var c = slot[e][0].PointToScreen(new Point(C, C / 2));
                double dx = cur.X - c.X;
                if (Math.Abs(dx) > 4) p = dx < 0 ? 0 : 1;
            }
            slot[e][0].Fill = p == 0 ? pupil : white;
            slot[e][1].Fill = p == 1 ? pupil : white;
        }

    }
}
