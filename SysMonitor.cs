using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace DynamicIsland;

public record SysStats(double Cpu, double Gpu, double RamPercent, double RamUsedGb, double RamTotalGb, double NetDown, double NetUp);

/// Загрузка процессора, памяти, сети и видеокарты. Всё через системные счётчики Windows, без сторонних библиотек.
public class SysMonitor : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct FT { public uint Lo, Hi; public ulong V => ((ulong)Hi << 32) | Lo; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FT idle, out FT kernel, out FT user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);

    [DllImport("pdh.dll")] static extern uint PdhOpenQuery(string? src, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint fmt, ref uint size, out uint count, IntPtr buf);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);

    [StructLayout(LayoutKind.Sequential)] struct CounterValueDouble { public uint CStatus; public double Value; }
    [StructLayout(LayoutKind.Sequential)] struct CounterItemDouble { public IntPtr Name; public CounterValueDouble Fmt; }

    const uint PDH_FMT_DOUBLE = 0x00000200, PDH_MORE_DATA = 0x800007D2;

    ulong lastIdle, lastKernel, lastUser, lastRx, lastTx;
    DateTime lastNet = DateTime.MinValue;
    IntPtr query, gpuCounter;
    bool pdhReady, pdhTried;

    void OpenPdh()
    {
        pdhTried = true;
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
            // «3D» — то, что грузят игры; остальные движки (кодирование, копирование) не считаем
            if (PdhAddEnglishCounterW(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out gpuCounter) != 0) return;
            PdhCollectQueryData(query);
            pdhReady = true;
        }
        catch { pdhReady = false; }
    }

    double Gpu()
    {
        if (!pdhTried) OpenPdh();
        if (!pdhReady) return -1;
        try
        {
            if (PdhCollectQueryData(query) != 0) return -1;
            uint size = 0, count = 0;
            if (PdhGetFormattedCounterArrayW(gpuCounter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero) != PDH_MORE_DATA || size == 0) return -1;
            var buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(gpuCounter, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return -1;
                double sum = 0;
                int step = Marshal.SizeOf<CounterItemDouble>();
                for (int i = 0; i < count; i++)
                {
                    var it = Marshal.PtrToStructure<CounterItemDouble>(buf + i * step);
                    if (it.Fmt.CStatus == 0) sum += it.Fmt.Value;
                }
                return Math.Clamp(sum, 0, 100);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch { return -1; }
    }

    double Cpu()
    {
        try
        {
            if (!GetSystemTimes(out var i, out var k, out var u)) return -1;
            ulong idle = i.V, kern = k.V, usr = u.V;
            if (lastKernel == 0) { lastIdle = idle; lastKernel = kern; lastUser = usr; return -1; }
            double dIdle = idle - lastIdle, dTotal = (kern - lastKernel) + (usr - lastUser);
            lastIdle = idle; lastKernel = kern; lastUser = usr;
            if (dTotal <= 0) return -1;
            return Math.Clamp(100.0 * (1 - dIdle / dTotal), 0, 100);
        }
        catch { return -1; }
    }

    (double net_down, double net_up) Net()
    {
        try
        {
            ulong rx = 0, tx = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.OperationalStatus != OperationalStatus.Up) continue;
                var st = n.GetIPStatistics();
                rx += (ulong)Math.Max(0, st.BytesReceived); tx += (ulong)Math.Max(0, st.BytesSent);
            }
            var now = DateTime.Now;
            if (lastNet == DateTime.MinValue) { lastNet = now; lastRx = rx; lastTx = tx; return (0, 0); }
            double secs = (now - lastNet).TotalSeconds;
            if (secs < 0.2) return (0, 0);
            if (rx < lastRx || tx < lastTx) { lastNet = now; lastRx = rx; lastTx = tx; return (0, 0); }
            double d = (rx - lastRx) / secs, u = (tx - lastTx) / secs;
            lastNet = now; lastRx = rx; lastTx = tx;
            return (Math.Max(0, d), Math.Max(0, u));
        }
        catch { return (0, 0); }
    }

    public SysStats Sample()
    {
        double cpu = Cpu(), gpu = Gpu();
        double ramP = -1, used = 0, total = 0;
        try
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref m))
            {
                total = m.ullTotalPhys / 1073741824.0;
                used = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                ramP = m.dwMemoryLoad;
            }
        }
        catch { }
        var (down, up) = Net();
        return new SysStats(cpu, gpu, ramP, used, total, down, up);
    }

    public static string Speed(double bytesPerSec) =>
        bytesPerSec >= 1048576 ? $"{bytesPerSec / 1048576.0:0.0} МБ/с"
      : bytesPerSec >= 1024 ? $"{bytesPerSec / 1024.0:0} КБ/с" : "0 КБ/с";

    public void Dispose()
    {
        try { if (query != IntPtr.Zero) PdhCloseQuery(query); } catch { }
        query = gpuCounter = IntPtr.Zero; pdhReady = false;
    }
}
