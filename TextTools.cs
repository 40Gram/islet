using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland;

public static class TextTools
{
    const string En = "qwertyuiop[]asdfghjkl;'zxcvbnm,./QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?`~@#$^&";
    const string Ru = "йцукенгшщзхъфывапролджэячсмитьбюЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,ёЁ\"№;:?";
    static readonly Dictionary<char, char> Swap = Build();

    static Dictionary<char, char> Build()
    {
        var d = new Dictionary<char, char>();
        string en = "qwertyuiop[]asdfghjkl;'zxcvbnm,./", ru = "йцукенгшщзхъфывапролджэячсмитьбю.";
        for (int i = 0; i < en.Length; i++)
        {
            d[en[i]] = ru[i]; d[ru[i]] = en[i];
            d[char.ToUpper(en[i])] = char.ToUpper(ru[i]); d[char.ToUpper(ru[i])] = char.ToUpper(en[i]);
        }
        d['`'] = 'ё'; d['ё'] = '`'; d['~'] = 'Ё'; d['Ё'] = '~';
        return d;
    }

    static readonly Dictionary<char, string> Tr = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo", ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y",
        ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f",
        ['х'] = "kh", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya"
    };

    public static readonly (string name, Func<string, string> fn)[] All =
    {
        ("Раскладка", s => new string(s.Select(c => Swap.TryGetValue(c, out var x) ? x : c).ToArray())),
        ("ВЕРХНИЙ", s => s.ToUpper(CultureInfo.CurrentCulture)),
        ("нижний", s => s.ToLower(CultureInfo.CurrentCulture)),
        ("Каждое Слово", s => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLower(CultureInfo.CurrentCulture))),
        ("Предложение", s => Regex.Replace(s.ToLower(CultureInfo.CurrentCulture), @"(^|[.!?]\s+)(\p{L})", m => m.Groups[1].Value + m.Groups[2].Value.ToUpper(CultureInfo.CurrentCulture))),
        ("Транслит", s => string.Concat(s.Select(c =>
        {
            var l = char.ToLowerInvariant(c);
            if (!Tr.TryGetValue(l, out var t)) return c.ToString();
            return char.IsUpper(c) && t.Length > 0 ? char.ToUpper(t[0]) + t[1..] : t;
        }))),
        ("Убрать переносы", s => Regex.Replace(s, @"\s*[\r\n]+\s*", " ").Trim()),
        ("Лишние пробелы", s => string.Join("\n", s.Split('\n').Select(l => Regex.Replace(l, @"[ \t]+", " ").Trim()))),
        ("JSON красиво", s => { using var d = JsonDocument.Parse(s); return JsonSerializer.Serialize(d.RootElement, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }); }),
        ("JSON в строку", s => { using var d = JsonDocument.Parse(s); return JsonSerializer.Serialize(d.RootElement, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }); }),
        ("→ Base64", s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))),
        ("Base64 →", s => Encoding.UTF8.GetString(Convert.FromBase64String(s.Trim()))),
    };
}
