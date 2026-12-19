using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace DynamicIsland;

/// «Найти курсор»: быстро поводили мышью туда-сюда — сам системный курсор плавно увеличивается
/// на пару секунд и так же плавно возвращается к обычному размеру (как на Mac).
/// Движения приходят из уже установленного перехватчика мыши острова, поэтому ничего не нужно включать отдельно.
sealed class ShakeCursor
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr inst, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr cur, uint id);
    [DllImport("user32.dll")] static extern IntPtr CopyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr h);
    // загруженные из файла курсоры по размерам — чтобы каждый кадр не читать файл заново
    readonly Dictionary<(uint, int), IntPtr> cache = new();
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint p, IntPtr pv, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);

    // обычная стрелка, текстовый курсор, «рука» над ссылками — и их имена в схеме курсоров Windows
    static readonly (uint id, string reg, string def)[] Kinds =
    {
        (32512, "Arrow", "aero_arrow.cur"), (32513, "IBeam", "beam_r.cur"), (32649, "Hand", "aero_link.cur")
    };
    (uint id, string file)[]? files;
    const double MaxScale = 3.2;
    const int HoldMs = 1800;          // столько держится большим после того, как перестали трясти

    readonly List<long> turns = new();
    const double GrowMs = 260, ShrinkMs = 420;   // за сколько вырастает и уменьшается
    int lastX, dir, segStart;
    long strongAt, lastFrame;
    double p;                          // 0 — обычный размер, 1 — максимальный (по времени, не по шагам)
    int lastPx;
    bool changed, running;

    /// Возвращает true, когда увеличивать курсор нельзя (игра, полноэкранное окно, курсор спрятан или зажат в окне).
    public Func<bool>? Blocked;

    // текущий отрезок движения в одну сторону: откуда начался, когда, и как сильно гулял по вертикали
    int segMinY, segMaxY;
    long segT;

    /// Вызывается на каждое движение мыши (из перехватчика, поток интерфейса). Работает быстро.
    /// Срабатывает только на тряску ВЛЕВО-ВПРАВО: 8 разворотов подряд за ~1,6 с. Круги, движения
    /// вверх-вниз и наискосок цепочку сбрасывают — так курсор не вырастет случайно.
    public void Feed(int x, int y)
    {
        long now = Environment.TickCount64;
        int d = Math.Sign(x - lastX);
        if (d != 0 && d != dir)
        {
            if (dir != 0)
            {
                int dx = Math.Abs(lastX - segStart);
                int dy = segMaxY - segMinY;
                long dt = now - segT;
                bool horizontal = dx >= 35 && dy <= dx * 0.4;      // почти ровно по горизонтали, можно и коротко
                bool quick = dt <= 400;                              // и именно быстро туда-обратно
                if (horizontal && quick) turns.Add(now);
                else if (dx >= 15) turns.Clear();                    // круг, наклон, медленно — начинаем считать заново
            }
            dir = d; segStart = lastX; segT = now;
            segMinY = segMaxY = y;
        }
        if (y < segMinY) segMinY = y;
        if (y > segMaxY) segMaxY = y;
        lastX = x;
        turns.RemoveAll(t => now - t > 1600);
        if (turns.Count >= 8)
        {
            if (!running && Blocked != null && Blocked()) { turns.Clear(); return; }   // в игре — не трогаем курсор
            strongAt = now;
            if (!running) { running = true; lastFrame = now; CompositionTarget.Rendering += OnFrame; }
        }
    }

    void OnFrame(object? sender, EventArgs e)
    {
        long now = Environment.TickCount64;
        double dt = Math.Clamp(now - lastFrame, 0, 50);
        lastFrame = now;
        bool grow = now - strongAt < HoldMs;
        p = Math.Clamp(p + (grow ? dt / GrowMs : -dt / ShrinkMs), 0, 1);
        if (p <= 0 && !grow)
        {
            CompositionTarget.Rendering -= OnFrame; running = false;
            Restore();
            return;
        }
        // мягкий разгон и торможение (smoothstep), каждый кадр — чуть больше или чуть меньше
        double e2 = p * p * (3 - 2 * p);
        double scale = 1 + (MaxScale - 1) * e2;
        int basePx = Math.Max(32, GetSystemMetrics(13 /* SM_CXCURSOR */));
        int px = (int)Math.Round(basePx * scale);
        if (px == lastPx) return;
        lastPx = px;
        files ??= SchemeFiles();
        foreach (var (id, file) in files)
        {
            // берём из файла курсора картинку нужного размера (в .cur их несколько), а не растягиваем маленькую
            if (!cache.TryGetValue((id, px), out var h))
                cache[(id, px)] = h = LoadImage(IntPtr.Zero, file, 2 /* IMAGE_CURSOR */, px, px, 0x10 /* LR_LOADFROMFILE */);
            if (h == IntPtr.Zero) continue;
            var copy = CopyIcon(h);                       // SetSystemCursor забирает курсор себе — отдаём копию
            if (copy != IntPtr.Zero && SetSystemCursor(copy, id)) changed = true;
        }
    }

    /// Файлы курсоров из текущей схемы (Панель управления → Мышь → Указатели); пусто — стандартные Windows.
    static (uint, string)[] SchemeFiles()
    {
        var res = new List<(uint, string)>();
        var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Cursors");
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors");
        foreach (var (id, reg, def) in Kinds)
        {
            var f = Environment.ExpandEnvironmentVariables(key?.GetValue(reg) as string ?? "");
            if (f.Length == 0 || !System.IO.File.Exists(f)) f = System.IO.Path.Combine(dir, def);
            if (System.IO.File.Exists(f)) res.Add((id, f));
        }
        return res.ToArray();
    }

    /// Вернуть курсоры из текущей схемы Windows (как они были).
    void Restore()
    {
        lastPx = 0; p = 0; files = null;
        foreach (var h in cache.Values) if (h != IntPtr.Zero) DestroyCursor(h);
        cache.Clear();
        if (!changed) return;
        changed = false;
        SystemParametersInfo(0x57 /* SPI_SETCURSORS */, 0, IntPtr.Zero, 0);
    }

    public void Dispose()
    {
        if (running) { CompositionTarget.Rendering -= OnFrame; running = false; }
        Restore();
    }
}
