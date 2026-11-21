using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DynamicIsland;

/// Набор «кусочков» в виде строки: "char,!cover,clock" — порядок важен, «!» значит «выключен».
public static class Puzzle
{
    // Кусочки по умолчанию для профиля «Свой» — как в «Минимализме».
    public const string MiniDefault = "char,clock,date,weather,music,!cover";
    public const string TabsDefault = "home,clip,notes,control,!text,!weather";
    public const string HomeDefault = "clock,music,volume,!quick,!tools";
    public const string TilesDefault = "wifi,bt,theme,vpn,cross,replay,click,hold";
    public const string PowerDefault = "lock,sleep,restart,shutdown";

    public static readonly Dictionary<string, (string glyph, string label, bool emoji)> TileInfo = new()
    {
        ["wifi"] = ("\uE701", "Wi‑Fi", false), ["bt"] = ("\uE702", "Bluetooth", false), ["theme"] = ("\uE706", "Тёмная тема", false),
        ["vpn"] = ("🛡", "VPN", true), ["cross"] = ("✛", "Прицел", true), ["replay"] = ("🎬", "Откат", true),
        ["click"] = ("🖱", "Автокликер", true), ["hold"] = ("⌨", "Залипание", true)
    };
    public static readonly Dictionary<string, (string glyph, string label)> PowerInfo = new()
    {
        ["lock"] = ("\uE72E", "Блокировка"), ["sleep"] = ("\uE708", "Сон"), ["restart"] = ("\uE72C", "Перезагрузка"), ["shutdown"] = ("\uE7E8", "Выключение")
    };

    public static readonly Dictionary<string, string> MiniLabels = new()
    {
        ["char"] = "Персонаж", ["clock"] = "Время", ["date"] = "Дата", ["weather"] = "Погода",
        ["music"] = "Полоски музыки", ["cover"] = "Обложка трека"
    };
    public static readonly Dictionary<string, string> TabLabels = new()
    {
        ["home"] = "Главная", ["clip"] = "Буфер", ["text"] = "Текст", ["notes"] = "Заметки",
        ["weather"] = "Погода", ["control"] = "Управление"
    };
    public static readonly Dictionary<string, string> HomeLabels = new()
    {
        ["clock"] = "Время и дата", ["music"] = "Музыка", ["volume"] = "Громкость",
        ["quick"] = "Ярлыки программ", ["tools"] = "Инструменты (колонка справа)"
    };

    /// Разбирает строку; незнакомое выкидывает, недостающее добавляет в конец как в умолчаниях.
    public static List<(string key, bool on)> Parse(string? s, string defaults)
    {
        var def = Split(defaults);
        var res = new List<(string key, bool on)>();
        foreach (var (k, on) in Split(s ?? ""))
            if (def.Any(d => d.key == k) && res.All(r => r.key != k)) res.Add((k, on));
        foreach (var d in def) if (res.All(r => r.key != d.key)) res.Add(d);
        return res;
    }

    static IEnumerable<(string key, bool on)> Split(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
         .Select(t => t.StartsWith("!") ? (t[1..], false) : (t, true));

    public static string Join(IEnumerable<(string key, bool on)> items) =>
        string.Join(",", items.Select(i => (i.on ? "" : "!") + i.key));
}

/// Конструктор «как будет на самом деле»: сверху макет (капсула, полоска вкладок или колонка главной),
/// в нём кусочки выглядят так же, как на панели; снизу «запас» — то, что спрятано.
/// Тащите кусочек внутри макета — меняется порядок; из макета в запас — спрятать; обратно — показать.
/// Клик по кусочку тоже переносит его между макетом и запасом.
public class PuzzleBoard : StackPanel
{
    public enum Kind { Mini, Tabs, Home, Tiles, Power }
    const string Fmt = "DynamicIsland.Puzzle";

    readonly Kind kind;
    readonly List<(string key, bool on)> items;
    readonly int minOn;
    readonly Panel onZone, offZone;
    readonly Border frame;
    Point downAt; string? downKey; bool dragged;

    public string Value => Puzzle.Join(items);

    static readonly Brush Ink = Brushes.White;
    static Brush Dim => new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255));
    static Brush Card => new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x23));
    Brush Accent => TryFindResource("AccentBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x8F, 0xA8, 0xFF));
    static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public PuzzleBoard(Kind kind, List<(string key, bool on)> start, int minOn = 0)
    {
        this.kind = kind; items = start.ToList(); this.minOn = minOn;
        Margin = new Thickness(0, 4, 0, 4);

        onZone = kind == Kind.Home ? new StackPanel()
               : kind is Kind.Tiles or Kind.Power ? new WrapPanel { MaxWidth = 4 * 122 }
               : new StackPanel { Orientation = Orientation.Horizontal };
        onZone.Background = Brushes.Transparent; onZone.AllowDrop = true; onZone.MinHeight = kind == Kind.Home ? 60 : 30;
        onZone.Drop += (_, e) => { if (e.Data.GetData(Fmt) is string k) { Place(k, null, true, true); e.Handled = true; } };

        // макет: свёрнутая панель — чёрная капсула; вкладки — тёмная полоса; главная — колонка
        frame = new Border
        {
            Child = onZone, Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0C)),
            CornerRadius = new CornerRadius(kind == Kind.Mini ? 20 : 16),
            Padding = kind == Kind.Mini ? new Thickness(18, 6, 18, 6) : new Thickness(10),
            HorizontalAlignment = kind == Kind.Home ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            MaxWidth = kind == Kind.Home ? 380 : double.PositiveInfinity, MinWidth = 120,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1)
        };
        Children.Add(frame);

        Children.Add(new TextBlock { Text = "Запас — перетащите сюда, чтобы спрятать:", FontSize = 12, Opacity = 0.6, Margin = new Thickness(2, 10, 0, 4) });
        // запас: скруглённая рамка с ровными отступами; фон у рамки, а не у панели внутри — иначе
        // внутри торчал прямоугольник, прилипший к верхнему левому углу
        offZone = new WrapPanel { Background = Brushes.Transparent, AllowDrop = true, MinHeight = 30, VerticalAlignment = VerticalAlignment.Center };
        var offFrame = new Border
        {
            Child = offZone, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8, 2, 0), MinHeight = 48,
            Background = new SolidColorBrush(Color.FromArgb(0x10, 255, 255, 255)), AllowDrop = true,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1)
        };
        offFrame.Drop += (_, e) => { if (e.Data.GetData(Fmt) is string k) { Place(k, null, true, false); e.Handled = true; } };
        offZone.Drop += (_, e) => { if (e.Data.GetData(Fmt) is string k) { Place(k, null, true, false); e.Handled = true; } };
        Children.Add(offFrame);
        Build();
    }

    // ---------- как выглядит каждый кусочек ----------
    FrameworkElement Visual(string key)
    {
        var now = DateTime.Now;
        var f = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat;
        switch (kind)
        {
            case Kind.Mini:
                return key switch
                {
                    "char" => Face(),
                    "clock" => new TextBlock { Text = now.ToString("HH:mm"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center },
                    "date" => new TextBlock { Text = f.GetAbbreviatedDayName(now.DayOfWeek).TrimEnd('.') + ", " + now.Day + " " + f.AbbreviatedMonthGenitiveNames[now.Month - 1].TrimEnd('.'), FontSize = 12, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center },
                    "weather" => new TextBlock { Text = "☁ 2°", FontSize = 13, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center },
                    "music" => Bars(),
                    "cover" => new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x9A, 0x3C), Color.FromRgb(0x8A, 0x4B, 0xFF), 45) },
                    _ => new TextBlock { Text = key }
                };
            case Kind.Tabs:
            {
                string glyph = key switch { "home" => "\uE80F", "clip" => "\uE77F", "text" => "\uE8D2", "notes" => "\uE70F", "weather" => "\uE753", _ => "\uE9E9" };
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 14, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = Puzzle.TabLabels[key], FontSize = 12, Foreground = Ink, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                return sp;
            }
            case Kind.Tiles:
            {
                var (gl, label, emoji) = Puzzle.TileInfo[key];
                var sp = new StackPanel { Width = 92 };
                sp.Children.Add(new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Left,
                    Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                    Child = new TextBlock { Text = gl, FontFamily = emoji ? new FontFamily("Segoe UI Emoji") : Icons, FontSize = 13, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                });
                sp.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(0, 6, 0, 0) });
                sp.Children.Add(new TextBlock { Text = "Выключен", FontSize = 10, Foreground = Dim });
                return new Border { Background = Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8, 10, 8), Child = sp };
            }
            case Kind.Power:
            {
                var (gl, label) = Puzzle.PowerInfo[key];
                var sp = new StackPanel { Width = 92 };
                sp.Children.Add(new TextBlock { Text = gl, FontFamily = Icons, FontSize = 14, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
                return new Border { Background = Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 9, 8, 9), Child = sp };
            }
            default:
                return HomeBlock(key, now, f);
        }
    }

    static FrameworkElement Face()
    {
        var g = new Grid { Width = 22, Height = 22 };
        g.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromRgb(0xE8, 0xC3, 0x9E)) });
        var eyes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) };
        eyes.Children.Add(new Border { Width = 4, Height = 5, Background = Brushes.Black, Margin = new Thickness(0, 0, 5, 0) });
        eyes.Children.Add(new Border { Width = 4, Height = 5, Background = Brushes.Black });
        g.Children.Add(eyes);
        return g;
    }

    FrameworkElement Bars()
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var h in new[] { 8.0, 14, 10 })
            sp.Children.Add(new Border { Width = 3, Height = h, CornerRadius = new CornerRadius(1.5), Background = Accent, Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Bottom });
        return sp;
    }

    FrameworkElement HomeBlock(string key, DateTime now, System.Globalization.DateTimeFormatInfo f)
    {
        Border card(UIElement child, double h) => new() { Background = Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 6, 10, 6), Height = h, Child = child };
        switch (key)
        {
            case "clock":
            {
                var g = new Grid();
                var left = new StackPanel { Orientation = Orientation.Horizontal };
                left.Children.Add(new TextBlock { Text = now.ToString("HH:mm"), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ink });
                left.Children.Add(new TextBlock { Text = f.GetDayName(now.DayOfWeek) + ", " + now.Day + " " + f.MonthGenitiveNames[now.Month - 1], FontSize = 11, Foreground = Dim, Margin = new Thickness(8, 0, 0, 3), VerticalAlignment = VerticalAlignment.Bottom });
                g.Children.Add(left);
                g.Children.Add(new TextBlock { Text = "☁ 2°", FontSize = 11, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) });
                return new Border { Padding = new Thickness(4, 2, 4, 2), Child = g };
            }
            case "music":
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(8), Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x9A, 0x3C), Color.FromRgb(0x8A, 0x4B, 0xFF), 45) });
                var t = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                t.Children.Add(new TextBlock { Text = "Название трека", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink });
                t.Children.Add(new TextBlock { Text = "Исполнитель", FontSize = 11, Foreground = Dim });
                var prog = new Grid { Height = 3, Margin = new Thickness(0, 6, 0, 4) };
                prog.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)) });
                prog.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 90 });
                t.Children.Add(prog);
                t.Children.Add(new TextBlock { Text = "\uE892     \uE768     \uE893", FontFamily = Icons, FontSize = 11, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center });
                Grid.SetColumn(t, 1); g.Children.Add(t);
                return card(g, 72);
            }
            case "volume":
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(new TextBlock { Text = "\uE767", FontFamily = Icons, FontSize = 12, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
                var bar = new Grid { Height = 3, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)) });
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 120 });
                Grid.SetColumn(bar, 1); g.Children.Add(bar);
                var v = new TextBlock { Text = "80", FontSize = 11, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(v, 2); g.Children.Add(v);
                return card(g, 30);
            }
            case "quick":
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var c in new[] { (0x5B, 0x8C, 0xFF), (0xFF, 0x4E, 0x45), (0x3D, 0xD6, 0x8C), (0xFF, 0xC2, 0x4B) })
                    sp.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb((byte)c.Item1, (byte)c.Item2, (byte)c.Item3)) });
                sp.Children.Add(new TextBlock { Text = "ярлыки", FontSize = 11, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
                return card(sp, 32);
            }
            default:   // инструменты
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var gl in new[] { "\uE7C5", "\uE8C8", "\uE721", "\uE70F" })
                    sp.Children.Add(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), Child = new TextBlock { Text = gl, FontFamily = Icons, FontSize = 10, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                sp.Children.Add(new TextBlock { Text = "инструменты — колонкой справа", FontSize = 11, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
                return card(sp, 32);
            }
        }
    }

    // ---------- раскладка и перетаскивание ----------
    void Build()
    {
        onZone.Children.Clear(); offZone.Children.Clear();
        bool firstTab = true;
        foreach (var (key, on) in items)
        {
            var v = Visual(key);
            var piece = new Border
            {
                Tag = key, Child = v, Cursor = Cursors.SizeAll, AllowDrop = true, Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(kind == Kind.Tabs ? 16 : kind is Kind.Tiles or Kind.Power ? 13 : 8),
                Padding = kind switch { Kind.Mini => new Thickness(6, 4, 6, 4), Kind.Tabs => new Thickness(12, 6, 12, 6), _ => new Thickness(0) },
                Margin = kind == Kind.Home ? new Thickness(0, 0, 0, 6)
                       : kind is Kind.Tiles or Kind.Power ? new Thickness(0, 0, 6, 6)
                       : new Thickness(0, 0, kind == Kind.Tabs ? 4 : 2, 0),
                BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent,
                ToolTip = on ? "Тащите, чтобы поставить в другое место. Вниз, в запас — спрятать. Клик — спрятать."
                             : "Спрятано. Перетащите в макет на нужное место или кликните, чтобы показать."
            };
            if (kind == Kind.Tabs && on && firstTab) { piece.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)); firstTab = false; }
            if (!on)
            {
                piece.Opacity = 0.5;
                piece.Margin = new Thickness(0, 0, 8, 8);
                piece.Background = kind == Kind.Home ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0C));
                if (kind == Kind.Home) piece.Width = 240;
            }
            piece.MouseEnter += (s, _) => ((Border)s).BorderBrush = Accent;
            piece.MouseLeave += (s, _) => ((Border)s).BorderBrush = Brushes.Transparent;
            piece.MouseLeftButtonDown += (s, e) => { downAt = e.GetPosition(this); downKey = key; dragged = false; ((UIElement)s).CaptureMouse(); e.Handled = true; };
            piece.MouseMove += (s, e) =>
            {
                if (downKey != key || e.LeftButton != MouseButtonState.Pressed) return;
                if ((e.GetPosition(this) - downAt).Length < 5) return;
                dragged = true; ((UIElement)s).ReleaseMouseCapture();
                ((UIElement)s).Opacity = 0.3;
                DragDrop.DoDragDrop((DependencyObject)s, new DataObject(Fmt, key), DragDropEffects.Move);
                downKey = null; Build();
            };
            piece.MouseLeftButtonUp += (s, e) =>
            {
                ((UIElement)s).ReleaseMouseCapture();
                if (downKey == key && !dragged) Place(key, null, true, !on);   // клик — в запас или обратно в конец макета
                downKey = null;
            };
            piece.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(Fmt) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
            piece.Drop += (s, e) =>
            {
                if (e.Data.GetData(Fmt) is not string k) return;
                var b = (Border)s;
                var pos = e.GetPosition(b);
                bool after = kind == Kind.Home ? pos.Y > b.ActualHeight / 2 : pos.X > b.ActualWidth / 2;
                Place(k, (string)b.Tag, after, on);
                e.Handled = true;
            };
            (on ? onZone : offZone).Children.Add(piece);
        }
        if (offZone.Children.Count == 0)
            offZone.Children.Add(new TextBlock { Text = "пусто — всё на панели", FontSize = 12, Opacity = 0.45, Margin = new Thickness(2, 4, 0, 10), VerticalAlignment = VerticalAlignment.Center });
        if (onZone.Children.Count == 0)
            onZone.Children.Add(new TextBlock { Text = "перетащите сюда кусочки", FontSize = 12, Opacity = 0.45, VerticalAlignment = VerticalAlignment.Center });
    }

    /// Поставить кусочек рядом с target (или в конец), показать/спрятать.
    void Place(string key, string? target, bool after, bool show)
    {
        int from = items.FindIndex(x => x.key == key);
        if (from < 0) return;
        if (!show && items[from].on && items.Count(x => x.on) <= minOn) { Build(); return; }   // хоть что-то должно остаться
        var it = (key, show);
        items.RemoveAt(from);
        int to;
        if (target != null && target != key) to = items.FindIndex(x => x.key == target) + (after ? 1 : 0);
        else if (show) { int last = items.FindLastIndex(x => x.on); to = last + 1; }
        else to = items.Count;
        items.Insert(Math.Clamp(to, 0, items.Count), it);
        Build();
    }
}
