using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DynamicIsland;

public enum Mood { Normal, Sleep, Music, Thinking, Happy, Listening }

public class CharacterEyes : Canvas, ICharacter
{
    readonly Ellipse[] eye = new Ellipse[2], pup = new Ellipse[2];
    readonly Random rnd = new();
    DateTime nextBlink = DateTime.Now.AddSeconds(3), blinkEnd = DateTime.MinValue;

    public CharacterEyes()
    {
        Width = 40; Height = 18;
        for (int i = 0; i < 2; i++)
        {
            eye[i] = new Ellipse { Width = 16, Height = 16, Fill = Brushes.White };
            pup[i] = new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(17, 17, 17)) };
            SetLeft(eye[i], i * 24); SetTop(eye[i], 1);
            Children.Add(eye[i]); Children.Add(pup[i]);
        }
    }

    // Положение курсора используется только локально для анимации, никуда не отправляется.
    public void Tick(Mood mood, bool reduce, System.Drawing.Point cur)
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        if (!reduce && mood != Mood.Sleep && now > nextBlink) { blinkEnd = now.AddMilliseconds(130); nextBlink = now.AddMilliseconds(rnd.Next(3000, 7000)); }
        bool happy = mood == Mood.Happy;
        bool sleep = mood == Mood.Sleep, blink = now < blinkEnd || happy;
        double ps = mood == Mood.Music ? 9 : 7;
        for (int i = 0; i < 2; i++)
        {
            double h = sleep ? 3 : happy ? 6 : blink ? 2 : 16;
            eye[i].Height = h; SetTop(eye[i], 1 + (16 - h) / 2);
            pup[i].Visibility = sleep || blink ? Visibility.Collapsed : Visibility.Visible;
            if (sleep || blink) continue;
            pup[i].Width = pup[i].Height = ps;
            double dx = 0, dy = 0;
            if (!reduce)
            {
                var c = eye[i].PointToScreen(new Point(8, 8));
                double vx = cur.X - c.X, vy = cur.Y - c.Y, len = Math.Sqrt(vx * vx + vy * vy);
                if (len > 0.5) { double k = Math.Min(3.5, len / 30) / len; dx = vx * k; dy = vy * k; }
            }
            if (mood == Mood.Thinking) { dx = 3; dy = -3; }
            SetLeft(pup[i], GetLeft(eye[i]) + 8 - ps / 2 + dx);
            SetTop(pup[i], 9 - ps / 2 + dy);
        }
    }
}
