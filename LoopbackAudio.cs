using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DynamicIsland;

/// Берёт звук компьютера напрямую у звуковой карты (WASAPI loopback) и микрофон,
/// смешивает и отдаёт ровным потоком PCM. «Стерео микшер» в Windows для этого не нужен.
public class LoopbackAudio : IDisposable
{
    public const int Rate = 48000, Channels = 2;

    WasapiLoopbackCapture? sys;
    WasapiCapture? mic;
    MixingSampleProvider? mixer;
    BufferedWaveProvider? sysBuf, micBuf;
    Thread? pump;
    volatile bool run;
    Stream? outStream;

    public string SysName { get; private set; } = "";
    /// На сколько мс вся дорожка представляет более раннее время (из-за подстройки микрофона).
    public int ShiftMs { get; private set; }
    public string MicName { get; private set; } = "";

    static ISampleProvider Normalize(BufferedWaveProvider buf, double gain)
    {
        ISampleProvider sp = buf.ToSampleProvider();
        if (sp.WaveFormat.Channels == 1) sp = new MonoToStereoSampleProvider(sp);
        else if (sp.WaveFormat.Channels > 2) sp = new MultiplexingSampleProvider(new[] { sp }, 2);
        if (sp.WaveFormat.SampleRate != Rate) sp = new WdlResamplingSampleProvider(sp, Rate);
        if (Math.Abs(gain - 1) > 0.01) sp = new VolumeSampleProvider(sp) { Volume = (float)Math.Clamp(gain, 0.1, 4.0) };
        return sp;
    }

    static BufferedWaveProvider Attach(IWaveIn capture)
    {
        var buf = new BufferedWaveProvider(capture.WaveFormat)
        { BufferDuration = TimeSpan.FromSeconds(3), DiscardOnBufferOverflow = true, ReadFully = true };
        capture.DataAvailable += (_, e) => { try { buf.AddSamples(e.Buffer, 0, e.BytesRecorded); } catch { } };
        return buf;
    }

    /// true, если удалось начать хотя бы один источник. note — что получилось.
    public bool Start(bool wantSys, bool wantMic, double sysGain, double micGain, string micWanted, int micLeadMs, Stream target, out string note)
    {
        outStream = target;
        mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(Rate, Channels)) { ReadFully = true };
        var parts = new System.Collections.Generic.List<string>();
        var problems = new System.Collections.Generic.List<string>();

        if (wantSys)
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                SysName = dev.FriendlyName;
                sys = new WasapiLoopbackCapture(dev);
                sysBuf = Attach(sys);
                ISampleProvider sp = Normalize(sysBuf, sysGain);
                // Голос с микрофона приходит на lead мс позже, чем прозвучал. Звук компьютера
                // придерживаем на столько же, а при сохранении всю дорожку сдвигаем раньше.
                if (wantMic && micLeadMs > 0)
                    sp = new OffsetSampleProvider(sp) { DelayBy = TimeSpan.FromMilliseconds(micLeadMs) };
                mixer.AddMixerInput(sp);
                sys.StartRecording();
                parts.Add("звук компьютера (" + SysName + ")");
            }
            catch (Exception e) { sys = null; problems.Add("звук компьютера не вышло взять напрямую: " + e.Message); }
        }

        if (wantMic)
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                var all = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
                var dev = (micWanted.Trim().Length > 0
                        ? all.FirstOrDefault(d => d.FriendlyName.Contains(micWanted.Trim(), StringComparison.OrdinalIgnoreCase))
                        : null)
                    ?? (all.Count > 0 ? en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications) : null);
                if (dev == null) problems.Add("микрофон не найден");
                else
                {
                    MicName = dev.FriendlyName;
                    // короткий буфер захвата: по умолчанию 100 мс, это уже заметная задержка
                    mic = new WasapiCapture(dev, false, 30);
                    micBuf = Attach(mic);
                    mixer.AddMixerInput(Normalize(micBuf, micGain));
                    mic.StartRecording();
                    parts.Add("микрофон (" + MicName + ")");
                }
            }
            catch (Exception e) { mic = null; problems.Add("микрофон не заработал: " + e.Message); }
        }

        if (parts.Count == 0)
        {
            note = "без звука: " + string.Join("; ", problems);
            Dispose();
            return false;
        }

        ShiftMs = wantMic && micLeadMs > 0 ? Math.Clamp(micLeadMs, 0, 1000) : 0;
        run = true;
        pump = new Thread(Pump) { IsBackground = true, Name = "ReplayAudioPump", Priority = ThreadPriority.AboveNormal };
        pump.Start();
        note = "со звуком: " + string.Join(" + ", parts) + (problems.Count > 0 ? "; " + string.Join("; ", problems) : "");
        return true;
    }

    // Сколько звука может копиться в очереди источника, прежде чем лишнее выбрасывается.
    const int MaxQueueMs = 150, KeepQueueMs = 40;
    readonly byte[] scratch = new byte[64 * 1024];

    /// Часы микрофона (особенно USB и Bluetooth) идут чуть быстрее часов компьютера: он отдаёт
    /// немного больше звука, чем мы успеваем забирать, и очередь растёт. Раньше она росла до 3 секунд
    /// и голос в откате отставал всё сильнее. Теперь лишнее сразу выбрасывается — отставания нет.
    void Trim(BufferedWaveProvider? b)
    {
        if (b == null) return;
        var f = b.WaveFormat;
        int bytesPerMs = f.AverageBytesPerSecond / 1000;
        if (bytesPerMs <= 0 || b.BufferedBytes <= bytesPerMs * MaxQueueMs) return;
        int drop = b.BufferedBytes - bytesPerMs * KeepQueueMs;
        drop -= drop % f.BlockAlign;
        while (drop > 0)
        {
            int n = b.Read(scratch, 0, Math.Min(drop - drop % f.BlockAlign, scratch.Length - scratch.Length % f.BlockAlign));
            if (n <= 0) break;
            drop -= n;
        }
    }

    /// Ровно по часам отдаёт ffmpeg 16-битный PCM: тишину тоже, иначе дорожка «съедет» при паузах.
    void Pump()
    {
        // всё, что накопилось, пока запускались устройства, — сразу в сторону, иначе это готовая задержка
        try { sysBuf?.ClearBuffer(); micBuf?.ClearBuffer(); } catch { }
        var sw = Stopwatch.StartNew();
        long written = 0;                       // кадров (пар отсчётов) уже отдано
        var fbuf = new float[Rate * Channels / 10];
        var bbuf = new byte[fbuf.Length * 2];
        try
        {
            while (run)
            {
                long want = (long)(sw.Elapsed.TotalSeconds * Rate) - written;
                if (want <= 0) { Thread.Sleep(5); continue; }
                Trim(sysBuf); Trim(micBuf);
                int frames = (int)Math.Min(want, fbuf.Length / Channels);
                int n = mixer!.Read(fbuf, 0, frames * Channels);
                if (n <= 0) { Thread.Sleep(5); continue; }
                for (int i = 0, j = 0; i < n; i++, j += 2)
                {
                    int v = (int)(Math.Clamp(fbuf[i], -1f, 1f) * 32767);
                    bbuf[j] = (byte)v; bbuf[j + 1] = (byte)(v >> 8);
                }
                outStream!.Write(bbuf, 0, n * 2);
                outStream.Flush();
                written += n / Channels;
            }
        }
        catch { }                                // ffmpeg закрылся — просто выходим
    }

    public void Dispose()
    {
        run = false;
        try { pump?.Join(500); } catch { }
        foreach (var c in new IWaveIn?[] { sys, mic })
        {
            try { c?.StopRecording(); } catch { }
            try { c?.Dispose(); } catch { }
        }
        sys = null; mic = null; mixer = null; pump = null; sysBuf = null; micBuf = null;
    }
}
