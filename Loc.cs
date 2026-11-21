using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DynamicIsland;

/// Перевод интерфейса. Исходные тексты в коде — русские; английский берётся из словаря LocData.
/// Точные фразы ищутся напрямую, фразы с подстановками ({0}) — по шаблону.
public static class L
{
    public static bool En { get; private set; }

    static Dictionary<string, string>? exact;
    static List<(Regex re, string en)>? templates;
    static readonly Dictionary<string, string> cache = new();
    static readonly Regex Cyr = new("[А-Яа-яЁё]", RegexOptions.Compiled);

    public static void Init(string lang)
    {
        En = lang == "en";
        var ci = CultureInfo.GetCultureInfo(En ? "en-US" : "ru-RU");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = ci;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = ci;
    }

    static void Build()
    {
        exact = new Dictionary<string, string>(StringComparer.Ordinal);
        var tpl = new List<(string ru, string en)>();
        var d = LocData.Pairs;
        for (int i = 0; i + 1 < d.Length; i += 2)
        {
            string ru = d[i], en = d[i + 1];
            if (ru.Contains("{0}")) { tpl.Add((ru, en)); continue; }
            exact[ru] = en;
            // кусочки вида «Готово: » + путь — превращаем в шаблоны
            if (ru.EndsWith(" ") && !ru.StartsWith(" ")) tpl.Add((ru + "{0}", en + "{0}"));
            else if (ru.StartsWith(" ") && !ru.EndsWith(" ")) tpl.Add(("{0}" + ru, "{0}" + en));
        }
        templates = tpl
            .OrderByDescending(t => Regex.Replace(t.ru, @"\{\d+\}", "").Length)
            .Select(t => (new Regex("^" + Regex.Replace(Regex.Escape(t.ru), @"\\\{(\d+)}", "(?<g$1>.*?)") + "$", RegexOptions.Singleline), t.en))
            .ToList();
    }

    /// Перевести строку (если включён английский). Незнакомое возвращается как есть.
    public static string T(string? s) => T(s, 0);

    static string T(string? s, int depth)
    {
        if (!En || string.IsNullOrEmpty(s) || !Cyr.IsMatch(s)) return s ?? "";
        lock (cache)
        {
            if (cache.TryGetValue(s, out var hit)) return hit;
            if (exact == null) Build();
            var r = Translate(s, depth);
            if (cache.Count > 4000) cache.Clear();
            cache[s] = r;
            return r;
        }
    }

    static string Translate(string s, int depth)
    {
        if (exact!.TryGetValue(s, out var e)) return e;
        var t = s.Trim();
        if (t.Length != s.Length && exact.TryGetValue(t, out e)) return s.Replace(t, e);
        foreach (var (re, en) in templates!)
        {
            var m = re.Match(s);
            if (!m.Success) continue;
            return Regex.Replace(en, @"\{(\d+)\}", g =>
            {
                var v = m.Groups["g" + g.Groups[1].Value].Value;
                return depth < 2 ? T(v, depth + 1) : v;
            });
        }
        if (s.Contains('\n'))
        {
            var lines = s.Split('\n');
            if (lines.Length > 1) return string.Join("\n", lines.Select(x => T(x, depth + 1)));
        }
        return s;
    }
}

/// Проходит по окнам и переводит видимый текст: TextBlock, кнопки, флажки, пункты списков,
/// подсказки и заголовки. Текст, который вводит или копирует пользователь, не трогается.
public static class Localizer
{
    static DispatcherTimer? timer;
    // исходный русский текст элемента — чтобы вернуть его при переключении обратно на русский
    static readonly ConditionalWeakTable<object, Dictionary<string, (string ru, string en)>> orig = new();
    static readonly HashSet<string> SkipNames = new() { "MTitle", "MArtist", "WCity", "SpecLine", "MiniHello", "NoteBox", "Search", "RemInput" };

    /// Перейти на язык: английский — переводим и следим за новыми текстами; русский — один раз
    /// возвращаем исходные тексты и перестаём следить.
    public static void Apply()
    {
        if (L.En) { Start(); return; }
        timer?.Stop();
        Tick(null, EventArgs.Empty);
    }

    public static void Start()
    {
        timer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick -= Tick; timer.Tick += Tick;
        timer.Start();
        Tick(null, EventArgs.Empty);
    }

    static void Tick(object? s, EventArgs e)
    {
        foreach (Window w in Application.Current.Windows)
            if (w.IsVisible) Walk(w, new HashSet<DependencyObject>());
    }

    static void Walk(DependencyObject d, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(d)) return;
        if (d is FrameworkElement fe)
        {
            if (fe.Tag as string == "noloc" || SkipNames.Contains(fe.Name)) return;
            if (fe is TextBox || fe is PasswordBox) return;
            if (fe.ToolTip is string tip) Set(fe, "tip", tip, v => fe.ToolTip = v);
        }
        switch (d)
        {
            case Window w: Set(w, "title", w.Title, v => w.Title = v); break;
            case TextBlock tb when tb.Inlines.Count <= 1 && !System.Windows.Data.BindingOperations.IsDataBound(tb, TextBlock.TextProperty):
                Set(tb, "text", tb.Text, v => tb.Text = v); break;
            case HeaderedContentControl hc when hc.Header is string h: Set(hc, "head", h, v => hc.Header = v); break;
        }
        if (d is ContentControl cc && cc.Content is string c && !System.Windows.Data.BindingOperations.IsDataBound(cc, ContentControl.ContentProperty))
            Set(cc, "content", c, v => cc.Content = v);

        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject dc) Walk(dc, seen);
        if (d is Visual || d is System.Windows.Media.Media3D.Visual3D)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i), seen);
        }
    }

    static void Set(object owner, string slot, string? cur, Action<string> apply)
    {
        if (string.IsNullOrEmpty(cur)) return;
        var map = orig.GetOrCreateValue(owner);
        if (L.En)
        {
            // уже наш перевод — ничего не делаем; иначе текст новый (код поменял) — переводим
            if (map.TryGetValue(slot, out var p) && p.en == cur) return;
            var en = L.T(cur);
            if (en == cur) { map.Remove(slot); return; }
            map[slot] = (cur, en);
            apply(en);
        }
        else if (map.TryGetValue(slot, out var p))
        {
            map.Remove(slot);
            if (p.en == cur) apply(p.ru);         // вернуть русский, если текст не меняли
        }
    }
}

/// MessageBox с переводом текста.
public static class Msg
{
    public static MessageBoxResult Show(string text, string caption = "", MessageBoxButton buttons = MessageBoxButton.OK)
        => MessageBox.Show(L.T(text), L.T(caption), buttons);
}
