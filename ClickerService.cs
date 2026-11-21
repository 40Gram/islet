using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DynamicIsland;

/// Автокликер: отдельный поток кликает с заданным интервалом, пока его не остановят.
public class ClickerService
{
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    readonly Settings cfg;
    volatile bool run;
    int gen;                       // поколение потока: старый поток не выключает новый

    public bool Running => run;
    /// Вызывается, только если автокликер остановился сам (набрано заданное число кликов).
    public event Action? Finished;

    public ClickerService(Settings c) { cfg = c; }

    public void Start()
    {
        if (run) return;
        run = true;
        int my = Interlocked.Increment(ref gen);
        new Thread(() => Loop(my)) { IsBackground = true, Name = "Clicker" }.Start();
    }

    public void Stop() { Interlocked.Increment(ref gen); run = false; }

    void Pulse()
    {
        InputSim.Mouse(cfg.ClickerButton, true);
        Thread.Sleep(Math.Min(8, Math.Max(1, cfg.ClickerIntervalMs / 3)));
        InputSim.Mouse(cfg.ClickerButton, false);
    }

    void Loop(int my)
    {
        bool byLimit = false;
        timeBeginPeriod(1);
        try
        {
            var rnd = new Random(); var sw = Stopwatch.StartNew();
            double next = 0; int count = 0;
            while (run && my == gen)
            {
                if (cfg.ClickerMode == "Point") InputSim.SetCursorPos(cfg.ClickerX, cfg.ClickerY);
                Pulse();
                if (cfg.ClickerDouble) { Thread.Sleep(25); Pulse(); }
                count++;
                if (cfg.ClickerMaxClicks > 0 && count >= cfg.ClickerMaxClicks) { byLimit = true; break; }
                double iv = Math.Clamp(cfg.ClickerIntervalMs, 5, 60000);
                if (cfg.ClickerJitter > 0) iv *= 1 + (rnd.NextDouble() * 2 - 1) * Math.Min(cfg.ClickerJitter, 90) / 100.0;
                next += iv;
                if (sw.Elapsed.TotalMilliseconds - next > 250) next = sw.Elapsed.TotalMilliseconds; // отстали: очередь кликов не копим
                while (run && my == gen)
                {
                    double left = next - sw.Elapsed.TotalMilliseconds;
                    if (left <= 0) break;
                    Thread.Sleep((int)Math.Clamp(left, 1, 20));
                }
            }
        }
        finally { timeEndPeriod(1); if (my == gen) run = false; if (byLimit) Finished?.Invoke(); }
    }
}
