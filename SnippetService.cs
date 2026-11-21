using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DynamicIsland;

/// Автозамена текста: печатаешь сокращение — оно само меняется на длинную фразу.
/// Клавиши не перехватываются (нажатие всегда идёт дальше), буфер держится только в памяти
/// и ограничен длиной самого длинного сокращения. Никуда не отправляется и на диск не пишется.
public class SnippetService : IDisposable
{
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyExW(uint code, uint mapType, IntPtr layout);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buf, int size, uint flags, IntPtr layout);

    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    const uint LLKHF_INJECTED = 0x10, MAPVK_VK_TO_CHAR = 2;

    IntPtr hook;
    HookProc? proc;
    readonly StringBuilder buf = new();
    readonly List<KeyValuePair<string, string>> map = new();
    int maxLen;
    volatile bool busy;

    /// Строки «сокращение = замена». Пустой текст — служба молчит.
    public static List<KeyValuePair<string, string>> Parse(string text)
    {
        var list = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0 || eq == line.Length - 1) continue;
            string key = line[..eq].Trim(), val = line[(eq + 1)..].Trim();
            if (key.Length < 2 || val.Length == 0) continue;     // слишком короткое сокращение сработает случайно
            val = val.Replace("\\n", "\n");
            if (list.Any(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(new(key, val));
        }
        // длинные сокращения проверяем первыми, иначе короткое перебьёт
        return list.OrderByDescending(x => x.Key.Length).ToList();
    }

    public void Apply(Settings cfg)
    {
        Stop();
        map.Clear();
        if (!cfg.SnippetsEnabled) return;
        map.AddRange(Parse(cfg.SnippetsText));
        if (map.Count == 0) return;
        maxLen = map.Max(x => x.Key.Length);
        lock (buf) buf.Clear();
        proc = Hook;
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) proc = null;
    }

    void Stop()
    {
        if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        proc = null;
        lock (buf) buf.Clear();
    }

    /// Символ по виртуальной клавише в раскладке активного окна.
    /// ToUnicodeEx с флагом 0x04 не трогает состояние «мёртвых» клавиш — иначе он сломал бы
    /// набор символов с диакритикой в других программах.
    char Translate(int vk, uint scan)
    {
        try
        {
            uint thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            var layout = GetKeyboardLayout(thread);

            var state = new byte[256];
            if ((GetAsyncKeyState(0x10) & 0x8000) != 0) state[0x10] = 0x80;   // Shift
            if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 1;                // Caps Lock
            var sb = new StringBuilder(8);
            int n = ToUnicodeEx((uint)vk, scan, state, sb, sb.Capacity, 0x04, layout);
            if (n == 1)
            {
                char u = sb[0];
                return char.IsControl(u) ? '\0' : char.ToLowerInvariant(u);
            }
            if (n != 0) return '\0';                                          // мёртвая клавиша

            uint ch = MapVirtualKeyExW((uint)vk, MAPVK_VK_TO_CHAR, layout) & 0x7FFF;
            if (ch == 0) return '\0';
            char c = (char)ch;
            return char.IsControl(c) ? '\0' : char.ToLowerInvariant(c);
        }
        catch { return '\0'; }
    }

    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        try
        {
            if (code >= 0 && (w == WM_KEYDOWN || w == WM_SYSKEYDOWN) && !busy)
            {
                uint flags = (uint)Marshal.ReadInt32(l, 8);
                if ((flags & LLKHF_INJECTED) == 0)       // свои же нажатия не слушаем
                {
                    int vk = Marshal.ReadInt32(l);
                    uint scan = (uint)Marshal.ReadInt32(l, 4);
                    Handle(vk, scan);
                }
            }
        }
        catch { }
        return CallNextHookEx(hook, code, w, l);         // клавиша всегда идёт дальше
    }

    void Handle(int vk, uint scan)
    {
        // Ctrl или Alt — это сочетание клавиш, а не набор текста
        if ((GetAsyncKeyState(0x11) & 0x8000) != 0 || (GetAsyncKeyState(0x12) & 0x8000) != 0)
        {
            lock (buf) buf.Clear();
            return;
        }
        if (vk == 0x08)                                   // Backspace
        {
            lock (buf) if (buf.Length > 0) buf.Length--;
            return;
        }
        // Enter, Tab, Esc, стрелки, Home/End, Del, мышиные клавиши — начинаем слово заново
        if (vk is 0x0D or 0x09 or 0x1B or 0x2E or (>= 0x21 and <= 0x28) or 0x5B or 0x5C)
        {
            lock (buf) buf.Clear();
            return;
        }
        char c = Translate(vk, scan);
        if (c == '\0' || c == ' ')
        {
            lock (buf) buf.Clear();
            return;
        }

        string tail;
        lock (buf)
        {
            buf.Append(c);
            if (buf.Length > maxLen) buf.Remove(0, buf.Length - maxLen);
            tail = buf.ToString();
        }

        foreach (var kv in map)
        {
            if (!tail.EndsWith(kv.Key, StringComparison.OrdinalIgnoreCase)) continue;
            lock (buf) buf.Clear();
            Expand(kv.Key.Length, kv.Value);
            return;
        }
    }

    /// Замена идёт в отдельном потоке: хук обязан вернуться мгновенно.
    void Expand(int back, string text)
    {
        busy = true;
        Task.Run(() =>
        {
            try
            {
                Thread.Sleep(30);                         // даём системе дописать последнюю букву
                for (int i = 0; i < back; i++)
                {
                    InputSim.Key(0x08, true); InputSim.Key(0x08, false);
                    Thread.Sleep(4);
                }
                InputSim.Text(text);
            }
            catch { }
            finally { Thread.Sleep(30); busy = false; }
        });
    }

    public void Dispose() => Stop();
}
