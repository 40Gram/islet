using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DynamicIsland;

/// Характеристики компьютера: процессор, видеокарта, память, система.
/// Читается один раз из реестра и системных вызовов — ничего не устанавливается и никуда не уходит.
public static class SysInfo
{
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);

    static string? cpu, gpu, os;
    static double ramGb = -1, vramGb = -1;

    public static string Cpu => cpu ??= ReadCpu();
    public static string Gpu => gpu ??= ReadGpu();
    public static string Os => os ??= ReadOs();

    public static double RamGb
    {
        get
        {
            if (ramGb < 0)
            {
                try
                {
                    var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                    ramGb = GlobalMemoryStatusEx(ref m) ? m.ullTotalPhys / 1073741824.0 : 0;
                }
                catch { ramGb = 0; }
            }
            return ramGb;
        }
    }

    public static double VramGb { get { _ = Gpu; return vramGb; } }

    static string ReadCpu()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = k?.GetValue("ProcessorNameString") as string;
            if (!string.IsNullOrWhiteSpace(name)) return Tidy(name);
        }
        catch { }
        return "процессор неизвестен";
    }

    /// Имя видеокарты из записей драйверов. Программный адаптер пропускаем, из нескольких берём самую крупную по памяти.
    static string ReadGpu()
    {
        vramGb = 0;
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (root == null) return "видеокарта неизвестна";
            var found = new List<(string name, double vram)>();
            foreach (var sub in root.GetSubKeyNames())
            {
                if (sub.Length != 4 || !int.TryParse(sub, out _)) continue;   // интересуют только 0000, 0001…
                using var k = root.OpenSubKey(sub);
                var name = k?.GetValue("DriverDesc") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)
                 || name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase)) continue;
                found.Add((Tidy(name), Bytes(k?.GetValue("HardwareInformation.qwMemorySize")) / 1073741824.0));
            }
            if (found.Count == 0) return "видеокарта неизвестна";
            var best = found.OrderByDescending(x => x.vram).First();
            vramGb = best.vram;
            return best.name;
        }
        catch { return "видеокарта неизвестна"; }
    }

    static double Bytes(object? v) => v switch
    {
        long l => l,
        int i => (uint)i,
        byte[] b when b.Length >= 8 => BitConverter.ToUInt64(b, 0),
        byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
        _ => 0
    };

    static string ReadOs()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var name = k?.GetValue("ProductName") as string ?? "Windows";
            var disp = k?.GetValue("DisplayVersion") as string;
            var build = k?.GetValue("CurrentBuild") as string;
            // в реестре у Windows 11 до сих пор написано «Windows 10» — поправляем по номеру сборки
            if (int.TryParse(build, out var b) && b >= 22000 && name.Contains("Windows 10"))
                name = name.Replace("Windows 10", "Windows 11");
            return name + (string.IsNullOrEmpty(disp) ? "" : " " + disp) + (string.IsNullOrEmpty(build) ? "" : $" (сборка {build})");
        }
        catch { return "Windows"; }
    }

    static string Tidy(string s)
    {
        s = s.Replace("(R)", "").Replace("(TM)", "").Replace("(C)", "").Replace("®", "").Replace("™", "");
        s = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Trim();
    }

    /// Одна строка для панели: «Ryzen 5 5600X · RTX 3060 · 16 ГБ».
    public static string Line()
    {
        var c = Cpu; int cut = c.IndexOf(" with ", StringComparison.OrdinalIgnoreCase);
        if (cut > 0) c = c[..cut];                                   // «… with Radeon Graphics» не нужно
        return string.Join("  ·  ", new[] { c, Gpu, $"{RamGb.ToString("0.#", CultureInfo.CurrentCulture)} ГБ ОЗУ" });
    }

    /// Подробности для подсказки и для справки.
    public static string Details() => string.Join("\n", new[]
    {
        "Процессор: " + Cpu + $" ({Environment.ProcessorCount} потоков)",
        "Видеокарта: " + Gpu + (VramGb >= 0.5 ? $" ({VramGb.ToString("0.#", CultureInfo.CurrentCulture)} ГБ)" : ""),
        $"Память: {RamGb.ToString("0.#", CultureInfo.CurrentCulture)} ГБ",
        "Система: " + Os
    });
}
