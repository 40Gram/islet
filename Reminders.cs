using System;
using System.Text.RegularExpressions;

namespace DynamicIsland;

/// Разбор фраз вроде «позвонить маме завтра в 9», «через 20 минут выключить плиту», «18:30 созвон».
/// По-английски тоже: «call mom tomorrow at 9pm», «in 20 min turn off the stove», «18:30 meeting».
public static class ReminderParser
{
    const RegexOptions Ro = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    public static (DateTime due, string title)? Parse(string text, DateTime? nowOpt = null)
    {
        var now = nowOpt ?? DateTime.Now;
        var t = Regex.Replace(text.Trim(), @"^(напомни(ть)?\s*(мне)?|remind(\s+me)?(\s+to)?)\s*", "", Ro).Trim();
        if (t.Length == 0) return null;

        var rel = Regex.Match(t, @"(?:через|in)\s+(\d+)\s*(сек\w*|с|мин\w*|м|час\w*|ч|дн\w*|sec\w*|s|min\w*|m|hours?|hrs?|h|days?|d)(?!\w)", Ro);
        if (rel.Success)
        {
            int n = int.Parse(rel.Groups[1].Value); var u = rel.Groups[2].Value.ToLowerInvariant();
            var span = u.StartsWith("сек") || u == "с" || u.StartsWith("sec") || u == "s" ? TimeSpan.FromSeconds(n)
                     : u.StartsWith("мин") || u == "м" || u.StartsWith("min") || u == "m" ? TimeSpan.FromMinutes(n)
                     : u.StartsWith("час") || u == "ч" || u.StartsWith("h") ? TimeSpan.FromHours(n) : TimeSpan.FromDays(n);
            return (now + span, Clean(t.Remove(rel.Index, rel.Length)));
        }

        var day = Regex.Match(t, @"(?<!\w)(сегодня|завтра|послезавтра|today|tomorrow|day after tomorrow)(?!\w)", Ro);
        int h = -1, mi = 0;
        var hm = Regex.Match(t, @"(?<!\d)(?:at\s+)?(\d{1,2}):(\d{2})(?!\d)", Ro);
        string rest = t;
        if (hm.Success) { h = int.Parse(hm.Groups[1].Value); mi = int.Parse(hm.Groups[2].Value); rest = rest.Remove(hm.Index, hm.Length); }
        else
        {
            var hh = Regex.Match(t, @"(?<!\w)(?:в|at)\s+(\d{1,2})(?!\d)", Ro);
            if (!hh.Success) hh = Regex.Match(t, @"(?<!\w)(\d{1,2})(?=\s*(?:am|pm)\b)", Ro);
            if (hh.Success) { h = int.Parse(hh.Groups[1].Value); rest = rest.Remove(hh.Index, hh.Length); }
        }
        var part = Regex.Match(rest, @"(?<!\w)(утра|дня|вечера|ночи|am|pm|in the morning|in the afternoon|in the evening|at night)(?!\w)", Ro);
        if (part.Success)
        {
            var p = part.Groups[1].Value.ToLowerInvariant();
            if ((p == "дня" || p == "вечера" || p == "pm" || p.Contains("afternoon") || p.Contains("evening")) && h >= 0 && h < 12) h += 12;
            if ((p == "ночи" || p == "am" || p == "at night") && h == 12) h = 0;
            rest = rest.Remove(part.Index, part.Length);
        }
        if (day.Success) rest = Regex.Replace(rest, @"(?<!\w)(сегодня|завтра|послезавтра|today|tomorrow|day after tomorrow)(?!\w)", "", Ro);
        if (h < 0 && !day.Success) return null;
        if (h < 0) { h = 9; mi = 0; }
        if (h > 23 || mi > 59) return null;

        var due = now.Date.AddHours(h).AddMinutes(mi);
        if (day.Success)
        {
            var d = day.Groups[1].Value.ToLowerInvariant();
            due = due.AddDays(d is "завтра" or "tomorrow" ? 1 : d is "послезавтра" or "day after tomorrow" ? 2 : 0);
        }
        else if (due <= now) due = due.AddDays(1);
        return (due, Clean(rest));
    }

    static string Clean(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', ',', '.', '-', ':');
        s = Regex.Replace(s, @"\s+(at|on|to)$", "", Ro);
        return s.Length == 0 ? L.T("Напоминание") : char.ToUpper(s[0]) + s[1..];
    }

    public static string DueText(DateTime due)
    {
        var d = due.Date == DateTime.Today ? (L.En ? "today" : "сегодня") : due.Date == DateTime.Today.AddDays(1) ? (L.En ? "tomorrow" : "завтра") : due.ToString("dd.MM");
        return $"{d} {due:H:mm}";
    }
}
