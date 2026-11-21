using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DynamicIsland;

/// Текущая громкость того, что играет. Основной источник — реальный захват звука карты
/// (WASAPI loopback): он работает с любым плеером, браузером и игрой, «Стерео микшер» не нужен.
/// Если захват недоступен, берём счётчик пиков у самого устройства.
public class AudioLevel : IDisposable
{
    WasapiLoopbackCapture? cap;
    MMDevice? meterDev;
    string capId = "";
    volatile float raw;                 // пик последнего блока, пишется из потока захвата
    DateTime nextTry = DateTime.MinValue, nextDevCheck = DateTime.MinValue;
    float smooth;

    public string Source { get; private set; } = "не запущен";

    static string DefaultId()
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            using var d = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return d.ID;
        }
        catch { return ""; }
    }

    static float BlockPeak(byte[] buf, int count, WaveFormat f)
    {
        // Формат карты обычно 32-битный float, но приходит как Extensible — по Encoding его не отличить.
        // Поэтому считаем как float и, если числа вышли за разумные пределы, пересчитываем как целые.
        bool asFloat = f.BitsPerSample == 32 &&
                       (f.Encoding == WaveFormatEncoding.IeeeFloat || f.Encoding == WaveFormatEncoding.Extensible);
        float max = 0;
        if (asFloat)
        {
            for (int i = 0; i + 3 < count; i += 4)
            {
                float v = BitConverter.ToSingle(buf, i);
                if (float.IsNaN(v) || float.IsInfinity(v)) { max = 99; break; }
                v = Math.Abs(v); if (v > max) max = v;
            }
            if (max <= 1.5f) return max;
            max = 0;                                  // это были не float, а целые 32 бита
            for (int i = 0; i + 3 < count; i += 4)
            {
                float v = Math.Abs(BitConverter.ToInt32(buf, i) / 2147483648f);
                if (v > max) max = v;
            }
        }
        else if (f.BitsPerSample == 16)
        {
            for (int i = 0; i + 1 < count; i += 2)
            {
                float v = Math.Abs(BitConverter.ToInt16(buf, i) / 32768f);
                if (v > max) max = v;
            }
        }
        else if (f.BitsPerSample == 24)
        {
            for (int i = 0; i + 2 < count; i += 3)
            {
                int raw24 = (buf[i + 2] << 16) | (buf[i + 1] << 8) | buf[i];
                if ((raw24 & 0x800000) != 0) raw24 |= unchecked((int)0xFF000000);
                float v = Math.Abs(raw24 / 8388608f);
                if (v > max) max = v;
            }
        }
        return max > 1 ? 1 : max;
    }

    void Stop()
    {
        try { cap?.StopRecording(); } catch { }
        try { cap?.Dispose(); } catch { }
        cap = null; capId = "";
    }

    void Start()
    {
        if (DateTime.Now < nextTry) return;
        nextTry = DateTime.Now.AddSeconds(3);
        Stop();
        try
        {
            var c = new WasapiLoopbackCapture();
            var fmt = c.WaveFormat;
            c.DataAvailable += (_, e) =>
            {
                if (e.BytesRecorded <= 0) return;
                float p = BlockPeak(e.Buffer, e.BytesRecorded, fmt);
                if (p > raw) raw = p;       // между кадрами копим максимум, чтобы не пропустить удар
            };
            c.StartRecording();
            cap = c; capId = DefaultId();
            Source = "захват звука карты";
        }
        catch (Exception ex) { Stop(); Source = "счётчик устройства (" + ex.GetType().Name + ")"; }
    }

    /// 0..1. Вызывается из потока интерфейса каждый кадр.
    public float Peak()
    {
        var now = DateTime.Now;
        if (cap == null) Start();
        else if (now >= nextDevCheck)
        {
            nextDevCheck = now.AddSeconds(3);
            var id = DefaultId();                       // устройство вывода переключили — перезапустить захват
            if (id.Length > 0 && id != capId) { nextTry = DateTime.MinValue; Start(); }
        }

        float p;
        if (cap != null) { p = raw; raw = 0; }
        else p = MeterPeak();

        smooth = p > smooth ? p : smooth * 0.84f + p * 0.16f;   // вверх резко, вниз плавно
        return smooth;
    }

    float MeterPeak()
    {
        try
        {
            if (meterDev == null)
            {
                if (DateTime.Now < nextTry) return 0f;
                meterDev = new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            return meterDev.AudioMeterInformation.MasterPeakValue;
        }
        catch { try { meterDev?.Dispose(); } catch { } meterDev = null; return 0f; }
    }

    /// Остановить захват, когда эффект выключен совсем: не держать устройство и память зря.
    public void Sleep()
    {
        if (cap == null) return;
        Stop(); nextTry = DateTime.MinValue; Source = "выключен";
    }

    public void Dispose() { Stop(); try { meterDev?.Dispose(); } catch { } meterDev = null; }
}

public class VolumeService
{
    // Один общий перечислитель устройств; каждое устройство освобождается сразу после использования (раньше они копились в памяти).
    static readonly Lazy<MMDeviceEnumerator> en = new(() => new MMDeviceEnumerator());
    static MMDevice? Dev() { try { return en.Value.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); } catch { return null; } }

    public bool Available { get { using var d = Dev(); return d != null; } }
    public string DeviceName { get { try { using var d = Dev(); return d?.FriendlyName ?? "нет устройства"; } catch { return "нет устройства"; } } }
    public float Get() { try { using var d = Dev(); return d?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0f; } catch { return 0f; } }
    public bool Set(float v) { try { using var d = Dev(); if (d == null) return false; d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0f, 1f); return true; } catch { return false; } }
}
