using System;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace DynamicIsland;

/// Освобождает неиспользуемую память: сборка мусора и «сброс» рабочего набора процесса (как делают облегчённые утилиты).
/// Вызывается, когда островок свёрнут, поэтому на скорость интерфейса не влияет.
public static class MemoryTrim
{
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    public static void Run()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            using var p = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch { }
    }
}
