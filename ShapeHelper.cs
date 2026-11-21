using System;
using System.Windows;
using System.Windows.Media;

namespace DynamicIsland;

/// Форма «острова», вросшего в верхний край экрана: скруглённый низ и вогнутые «ушки» сверху.
public static class ShapeHelper
{
    public static double F = 14;        // ширина «ушка»
    public static double MaxR = 26;     // скругление низа

    /// Есть ли место для «ушек» при такой высоте.
    static bool Ears(double h) => h >= F + 3;

    public static double R(double h) =>
        Ears(h) ? Math.Min(Math.Min(MaxR, h / 2), h - F)
                : Math.Min(MaxR, Math.Max(1.5, h / 2));

    static ArcSegment Arc(double x, double y, double r, SweepDirection d) => new(new Point(x, y), new Size(r, r), 0, false, d, true);
    static LineSegment Line(double x, double y) => new(new Point(x, y), true);

    public static Geometry Outer(double w, double h) => Outer(w, h, 0, 0);

    /// amp — насколько низ «дышит» под звук (только вниз), phase — бег волны.
    public static Geometry Outer(double w, double h, double amp, double phase)
    {
        double r = R(h);
        bool ears = Ears(h) && w > 4 * F + 2 * r;
        double left = ears ? F : 0, right = ears ? w - F : w;
        bool wave = amp >= 0.3 && right - r > left + r;

        var f = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true };
        f.Segments.Add(Line(w, 0));
        if (ears) f.Segments.Add(Arc(right, F, F, SweepDirection.Counterclockwise));
        f.Segments.Add(Line(right, h - r));
        f.Segments.Add(Arc(right - r, h, r, SweepDirection.Clockwise));

        if (wave)
        {
            // Частые капли с острыми стыками: каждая «капля» — полуволна, своя высота у каждой,
            // поэтому низ не просто качается целиком, а приплясывает по звуку.
            double xr = right - r, xl = left + r, span = xr - xl;
            int bumps = Math.Max(4, (int)Math.Round(span / 26.0));
            const int per = 7;
            var pts = new PointCollection(bumps * per);
            for (int i = 0; i < bumps; i++)
            {
                double hi = amp * (0.55 + 0.45 * Math.Sin(phase * 2.0 + i * 1.7));
                hi *= 0.35 + 0.65 * Math.Sin(Math.PI * (i + 0.5) / bumps);   // у краёв капли мельче
                for (int j = 1; j <= per; j++)
                {
                    double t = (i + (double)j / per) / bumps;
                    pts.Add(new Point(xr - span * t, h + hi * Math.Sin(Math.PI * j / per)));
                }
            }
            f.Segments.Add(new PolyLineSegment(pts, true));
        }
        else f.Segments.Add(Line(left + r, h));

        f.Segments.Add(Arc(left, h - r, r, SweepDirection.Clockwise));
        if (ears)
        {
            f.Segments.Add(Line(F, F));
            f.Segments.Add(Arc(0, 0, F, SweepDirection.Counterclockwise));
        }
        return new PathGeometry(new[] { f });
    }

    /// Область содержимого (внутри «ушек»), нижние углы скруглены.
    public static Geometry Inner(double w, double h)
    {
        double wi = Math.Max(1, w - 2 * F), r = Math.Min(R(h), wi / 2);
        var f = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true };
        f.Segments.Add(Line(wi, 0)); f.Segments.Add(Line(wi, h - r)); f.Segments.Add(Arc(wi - r, h, r, SweepDirection.Clockwise));
        f.Segments.Add(Line(r, h)); f.Segments.Add(Arc(0, h - r, r, SweepDirection.Clockwise));
        return new PathGeometry(new[] { f });
    }
}
