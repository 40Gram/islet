using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace DynamicIsland;

public class UserCommand { public string Name { get; set; } = ""; public string Path { get; set; } = ""; public string? Args { get; set; } public List<string> Aliases { get; set; } = new(); public string? Process { get; set; } public string? WindowTitle { get; set; } public bool Hidden { get; set; } public string? Icon { get; set; } }

/// Клавиша, которую можно «залипить» (зажать) горячей клавишей: первое нажатие зажимает, второе отпускает.
public class HoldKey { public string Key { get; set; } = ""; public string Hotkey { get; set; } = ""; }

/// Клавиша, запускающая программу (или любую команду/путь, как в действиях протокола).
public class AppHotkey { public string Name { get; set; } = ""; public string Command { get; set; } = ""; public string Hotkey { get; set; } = ""; public string CloseCommand { get; set; } = ""; public bool Toggle { get; set; } = true; }

/// Именованный сценарий: список команд, выполняемых по очереди. Вызывается по имени или фразе: «протокол Работа».
public class Protocol { public string Name { get; set; } = ""; public List<string> Phrases { get; set; } = new(); public List<string> Actions { get; set; } = new(); public List<string> CloseActions { get; set; } = new(); public string Hotkey { get; set; } = ""; }

public class CmdItem { public string Icon { get; set; } = ""; public string Title { get; set; } = ""; public string Hint { get; set; } = ""; public Func<string?> Run { get; set; } = () => null; }

/// Выполняет только известные команды и запуск программ, добавленных самим пользователем. Произвольный код не выполняется.
public class CommandService
{
    readonly Settings cfg; readonly TimerService timers; readonly VolumeService vol;
    readonly Action screenshot; readonly Action<bool> setHidden; readonly Action refresh;
    public Func<string, (bool handled, string? err)>? Extra { get; set; }
    const RegexOptions Ro = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    public CommandService(Settings c, TimerService t, VolumeService v, Action shot, Action<bool> hide, Action refreshUi)
    { cfg = c; timers = t; vol = v; screenshot = shot; setHidden = hide; refresh = refreshUi; }

    public IEnumerable<string> Suggest(string q)
    {
        q = q.Trim();
        var res = cfg.Commands.Where(c => q.Length == 0 || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).ToList();
        res.AddRange(cfg.Protocols.Where(p => q.Length == 0 || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(p => "протокол " + p.Name));
        foreach (var b in new[] { "таймер 5 минут", "таймер 25 минут", "напомни 18:00 ", "будильник 07:30", "скриншот", "громкость 50", "сброс таймеров", "скрыть панель", "добавить ", "удалить ", "задача ", "задачи", "рабочий режим", "игровой режим", "экран основной", "экран второй", "экран дубль", "экран расширить", "wifi", "bluetooth", "блокировка", "сон", "закрой ", "прицел", "откат", "сохранить откат", "автокликер", "залипание", "настройки", "ии старт", "ии готово", "g hub", "уведомления" })
            if (q.Length > 0 && b.StartsWith(q, StringComparison.OrdinalIgnoreCase) && !res.Contains(b)) res.Add(b);
        return res.Take(7);
    }

    /// Имя процесса, по которому видно, что программа уже запущена (или null, если определить нельзя).
    public string? ProcessNameOf(string command)
    {
        var pl = ParsePathLine(command);
        if (pl != null)
            return System.IO.Path.GetExtension(pl.Value.exe).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.GetFileNameWithoutExtension(pl.Value.exe) : null;
        var c = cfg.Commands.FirstOrDefault(x => x.Name.Equals(command.Trim(), StringComparison.OrdinalIgnoreCase) || x.Aliases.Any(a => a.Equals(command.Trim(), StringComparison.OrdinalIgnoreCase)));
        if (c == null) return null;
        if (!string.IsNullOrWhiteSpace(c.Process)) return c.Process;
        return c.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.GetFileNameWithoutExtension(c.Path) : null;
    }

    bool Matches(UserCommand c, string q) => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Aliases.Any(a => a.Contains(q, StringComparison.OrdinalIgnoreCase));

    string? OpenSearch(string q)
    {
        try { Process.Start(new ProcessStartInfo(cfg.SearchUrl + Uri.EscapeDataString(q)) { UseShellExecute = true }); return null; }
        catch (Exception e) { return e.Message; }
    }

    /// Строки результатов для строки команд (как в палитре команд).
    public List<CmdItem> Items(string q)
    {
        q = q.Trim();
        var res = new List<CmdItem>();
        if (q.Length == 0)
        {
            foreach (var (ic, t, c) in new[] { ("⛶", "Скриншот области", "скриншот"), ("🖥", "Скриншот экрана", "скриншот экрана"), ("🔠", "Текст с экрана", "текст с экрана"), ("💧", "Пипетка", "пипетка"), ("🧹", "Чистый текст", "чистый текст") })
            { var cc = c; res.Add(new CmdItem { Icon = ic, Title = t, Run = () => Execute(cc) }); }
            foreach (var p in cfg.Commands.Take(2)) { var pp = p; res.Add(new CmdItem { Icon = "▶", Title = p.Name, Hint = "Запустить", Run = () => Launch(pp) }); }
            return res;
        }
        bool remind = false;
        if (q.StartsWith("напомни", StringComparison.OrdinalIgnoreCase))
        {
            var r = ReminderParser.Parse(q);
            if (r != null) { remind = true; res.Add(new CmdItem { Icon = "🔔", Title = $"Напомнить: «{r.Value.title}»", Hint = $"{ReminderParser.DueText(r.Value.due)} · Enter — добавить", Run = () => Execute(q) }); }
        }
        if (Regex.IsMatch(q, @"^[\d\s.,+\-*/()%]+$") && Regex.IsMatch(q, @"[+\-*/%]") && Regex.IsMatch(q, @"\d"))
        {
            try
            {
                var v = Convert.ToDouble(new System.Data.DataTable().Compute(q.Replace(',', '.'), null), CultureInfo.InvariantCulture);
                var s = v.ToString("0.########", CultureInfo.CurrentCulture);
                res.Add(new CmdItem { Icon = "=", Title = s, Hint = "Enter — копировать", Run = () => { try { System.Windows.Clipboard.SetText(s); } catch { } return null; } });
            }
            catch { }
        }
        foreach (var c in cfg.Commands.Where(c => Matches(c, q))) { var cc = c; res.Add(new CmdItem { Icon = "▶", Title = c.Name, Hint = "Запустить", Run = () => Launch(cc) }); }
        foreach (var p in cfg.Protocols.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase))) { var pp = p; res.Add(new CmdItem { Icon = "⚙", Title = $"Протокол «{p.Name}»", Hint = "Выполнить", Run = () => Execute("протокол " + pp.Name) }); }
        if (!remind) res.Add(new CmdItem { Icon = "⏎", Title = $"Выполнить: «{q}»", Hint = "команда", Run = () => Execute(q) });
        res.Add(new CmdItem { Icon = "🌐", Title = $"Искать в браузере: «{q}»", Hint = cfg.SearchName, Run = () => OpenSearch(q) });
        return res.Take(7).ToList();
    }

    /// Строка-путь как есть: "C:\Папка\app.exe" --ключи   или   C:\Папка\app.exe --ключи   (можно с «открой»/«запусти» впереди).
    static (string exe, string args)? ParsePathLine(string line)
    {
        var t = Regex.Replace(line.Trim(), @"^(открой|запусти)\s+(?=[""A-Za-z%\\])", "", Ro);
        if (!Regex.IsMatch(t, @"^(""|[A-Za-z]:\\|\\\\|%[A-Za-z]+%)")) return null;
        string exe, args;
        if (t.StartsWith("\""))
        {
            int end = t.IndexOf('"', 1);
            if (end < 0) return null;
            exe = t.Substring(1, end - 1); args = t[(end + 1)..].Trim();
        }
        else
        {
            var m = Regex.Match(t, @"\.(exe|lnk|bat|cmd|msi|url)(?=\s|$)", Ro);
            if (m.Success) { exe = t[..(m.Index + m.Length)]; args = t[(m.Index + m.Length)..].Trim(); }
            else { exe = t; args = ""; }
        }
        return (Environment.ExpandEnvironmentVariables(exe), args);
    }

    /// Папка Fusion 360 (webdeploy\production\<хэш>) меняется при обновлении: если файла нет, берём такой же из самой свежей папки.
    static string ResolveWebdeploy(string path)
    {
        try
        {
            if (System.IO.File.Exists(path) || !path.Contains(@"\webdeploy\production\", StringComparison.OrdinalIgnoreCase)) return path;
            var file = System.IO.Path.GetFileName(path);
            int idx = path.IndexOf(@"\production\", StringComparison.OrdinalIgnoreCase);
            var root = path[..(idx + @"\production".Length)];
            if (!System.IO.Directory.Exists(root)) return path;
            return System.IO.Directory.EnumerateDirectories(root).Select(d => System.IO.Path.Combine(d, file)).Where(System.IO.File.Exists)
                .OrderByDescending(System.IO.File.GetLastWriteTime).FirstOrDefault() ?? path;
        }
        catch { return path; }
    }

    public static string? Launch(UserCommand c)
    {
        if (string.IsNullOrWhiteSpace(c.Path)) return $"Не указан путь к «{c.Name}». Укажите его: Настройки → Программы.";
        try
        {
            var path = ResolveWebdeploy(c.Path);
            var psi = new ProcessStartInfo(path) { UseShellExecute = true, Arguments = c.Args ?? "" };
            if (System.IO.File.Exists(path)) psi.WorkingDirectory = System.IO.Path.GetDirectoryName(path) ?? "";
            Process.Start(psi);
            return null;
        }
        catch (Exception e) { return $"Не удалось запустить «{c.Name}»: {e.Message}"; }
    }

    /// null = успех, иначе текст ошибки для показа.
    public string? Execute(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        if (Extra != null) { var (h, e) = Extra(text); if (h) return e; }
        var pl = ParsePathLine(text);
        if (pl != null) return Launch(new UserCommand { Name = System.IO.Path.GetFileNameWithoutExtension(pl.Value.exe), Path = pl.Value.exe, Args = pl.Value.args });
        var uc = cfg.Commands.FirstOrDefault(c => c.Name.Equals(text, StringComparison.OrdinalIgnoreCase) || c.Aliases.Any(a => a.Equals(text, StringComparison.OrdinalIgnoreCase)));
        if (uc != null) return Launch(uc);
        if (text.StartsWith("напомни", StringComparison.OrdinalIgnoreCase))
        {
            var rem = ReminderParser.Parse(text);
            if (rem == null) return "Не понял время. Пример: напомни позвонить маме завтра в 9";
            timers.AddAt(rem.Value.due, rem.Value.title);
            return null;
        }

        Match m;
        if ((m = Regex.Match(text, @"^таймер\s+(\d+)\s*(с|м|ч)?\S*\s*(.*)$", Ro)).Success)
        {
            int n = int.Parse(m.Groups[1].Value);
            var span = m.Groups[2].Value.ToLowerInvariant() switch { "с" => TimeSpan.FromSeconds(n), "ч" => TimeSpan.FromHours(n), _ => TimeSpan.FromMinutes(n) };
            timers.AddAt(DateTime.Now + span, m.Groups[3].Value);
            return null;
        }
        if ((m = Regex.Match(text, @"^напомни\s+(\d{1,2}):(\d{2})\s*(.*)$", Ro)).Success)
        {
            int h = int.Parse(m.Groups[1].Value), mi = int.Parse(m.Groups[2].Value);
            if (h > 23 || mi > 59) return "Неверное время. Пример: напомни 18:30 позвонить";
            var due = DateTime.Today.AddHours(h).AddMinutes(mi);
            if (due <= DateTime.Now) due = due.AddDays(1);
            timers.AddAt(due, m.Groups[3].Value);
            return null;
        }
        if ((m = Regex.Match(text, @"^громкость\s+(\d{1,3})$", Ro)).Success)
            return vol.Set(Math.Min(100, int.Parse(m.Groups[1].Value)) / 100f) ? null : "Не удалось изменить громкость.";
        if (text.Equals("скриншот", StringComparison.OrdinalIgnoreCase)) { screenshot(); return null; }
        if (text.Equals("сброс таймеров", StringComparison.OrdinalIgnoreCase)) { timers.Clear(); return null; }
        if (text.Equals("скрыть панель", StringComparison.OrdinalIgnoreCase)) { setHidden(true); return null; }
        if ((m = Regex.Match(text, @"^добавить\s+(.+)$", Ro)).Success)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Выберите программу или файл", Filter = "Программы и ярлыки|*.exe;*.lnk|Все файлы|*.*" };
            if (dlg.ShowDialog() != true) return "Добавление отменено.";
            cfg.Commands.RemoveAll(c => c.Name.Equals(m.Groups[1].Value.Trim(), StringComparison.OrdinalIgnoreCase));
            cfg.Commands.Add(new UserCommand { Name = m.Groups[1].Value.Trim(), Path = dlg.FileName });
            cfg.Save(); refresh(); return null;
        }
        if ((m = Regex.Match(text, @"^удалить\s+(.+)$", Ro)).Success)
        {
            int n = cfg.Commands.RemoveAll(c => c.Name.Equals(m.Groups[1].Value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (n == 0) return "Такой команды нет.";
            cfg.Save(); refresh(); return null;
        }
        var part = cfg.Commands.Where(c => c.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (part.Count == 1) return Launch(part[0]);
        return $"Неизвестная команда «{text}». Доступно: таймер 10, напомни 18:30 текст, громкость 50, скриншот, добавить <имя>, удалить <имя>.";
    }
}
