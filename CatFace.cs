using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DynamicIsland;

public interface ICharacter { void Tick(Mood mood, bool reduce, System.Drawing.Point cur); }

public class CatFace : Canvas, ICharacter
{
    readonly Ellipse[] eye = new Ellipse[2], pup = new Ellipse[2];
    readonly Random rnd = new();
    DateTime nextBlink = DateTime.Now.AddSeconds(4), blinkEnd = DateTime.MinValue;

    public CatFace()
    {
        Width = 34; Height = 22;
        var fur = new SolidColorBrush(Color.FromRgb(201, 201, 214));
        foreach (var pts in new[] { "3,9 5,1 12,5", "31,9 29,1 22,5" })
            Children.Add(new Polygon { Points = PointCollection.Parse(pts), Fill = fur });
        var head = new Ellipse { Width = 30, Height = 20, Fill = fur };
        SetLeft(head, 2); SetTop(head, 2); Children.Add(head);
        Children.Add(new Polygon { Points = PointCollection.Parse("15,15 19,15 17,17.5"), Fill = new SolidColorBrush(Color.FromRgb(235, 140, 160)) });
        for (int i = 0; i < 2; i++)
        {
            eye[i] = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(143, 224, 160)) };
            pup[i] = new Ellipse { Width = 3, Height = 6, Fill = Brushes.Black };
            SetLeft(eye[i], 7 + i * 12); SetTop(eye[i], 7);
            Children.Add(eye[i]); Children.Add(pup[i]);
        }
    }

    public void Tick(Mood mood, bool reduce, System.Drawing.Point cur)
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        if (!reduce && mood != Mood.Sleep && now > nextBlink) { blinkEnd = now.AddMilliseconds(130); nextBlink = now.AddMilliseconds(rnd.Next(3000, 7000)); }
        bool happy = mood == Mood.Happy;
        bool sleep = mood == Mood.Sleep, blink = now < blinkEnd || happy;
        double size = mood == Mood.Music ? 9 : 8;
        for (int i = 0; i < 2; i++)
        {
            double h = sleep ? 1.5 : happy ? 3 : blink ? 1.5 : size;
            eye[i].Width = size; eye[i].Height = h; SetTop(eye[i], 7 + (8 - h) / 2);
            pup[i].Visibility = sleep || blink ? Visibility.Collapsed : Visibility.Visible;
            if (sleep || blink) continue;
            double dx = 0, dy = 0;
            if (!reduce)
            {
                var c = eye[i].PointToScreen(new Point(size / 2, size / 2));
                double vx = cur.X - c.X, vy = cur.Y - c.Y, len = Math.Sqrt(vx * vx + vy * vy);
                if (len > 0.5) { double k = Math.Min(1.8, len / 40) / len; dx = vx * k; dy = vy * k * 0.6; }
            }
            if (mood == Mood.Thinking) { dx = 1.5; dy = -1.5; }
            SetLeft(pup[i], GetLeft(eye[i]) + size / 2 - 1.5 + dx);
            SetTop(pup[i], 7 + size / 2 - 3 + dy);
        }
    }
}
