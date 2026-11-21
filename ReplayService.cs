using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// Закрывает дочерние процессы (ffmpeg), если программа была закрыта аварийно.
static class ChildJob
{
    [StructLayout(LayoutKind.Sequential)] struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit;
        public UIntPtr Affinity; public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)] struct IO_COUNTERS { public ulong A, B, C, D, E, F; }
    [StructLayout(LayoutKind.Sequential)] struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION Basic; public IO_COUNTERS Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, IntPtr info, uint len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    static IntPtr job;

    public static void Add(Process p)
    {
        try
        {
            if (job == IntPtr.Zero)
            {
                job = CreateJobObject(IntPtr.Zero, null);
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                var ptr = Marshal.AllocHGlobal(size);
                try { Marshal.StructureToPtr(info, ptr, false); SetInformationJobObject(job, 9, ptr, (uint)size); }
                finally { Marshal.FreeHGlobal(ptr); }
            }
            AssignProcessToJobObject(job, p.Handle);
        }
        catch { }
    }
}

/// «Откат»: ffmpeg непрерывно пишет экран короткими кусками во временную папку; хранятся только последние N минут.
/// По горячей клавише последние минуты склеиваются в mp4 без перекодирования.
public class ReplayService
{
    readonly Settings cfg;
    Process? proc, aproc;
    LoopbackAudio? loop;
    double audioShift;      // сек: звук в файлах представляет время на столько раньше
    bool stopping;
    readonly StringBuilder err = new();
    System.Threading.Timer? cleaner;

    public event Action? Died;
    public bool NeedsFfmpeg { get; private set; }
    /// Что получилось со звуком: пишем ли его и с какого устройства.
    public string AudioStatus { get; private set; } = "";
    /// Каким способом реально идёт захват: быстрый (ddagrab) или совместимый (gdigrab).
    public string VideoStatus { get; private set; } = "";
    public bool SlowCapture { get; private set; }
    public bool GpuScaleSkipped { get; private set; }
    string avail = "";          // список фильтров текущей сборки ffmpeg
    bool HasFilter(string n) => avail.Contains(" " + n + " ");
    public string CurrentSignature { get; private set; } = "";
    public bool Running { get { try { return proc != null && !proc.HasExited; } catch { return false; } } }

    public static string BufferDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "replay-buffer");
    public static string Sig(Settings c) => string.Join("|", c.ReplayFps, c.ReplayBitrate, c.ReplayScale, c.ReplayEncoder, c.ReplayMonitor, c.ReplayKeepMinutes, c.FfmpegPath, c.ReplayAudio, c.ReplayAudioDevice, c.ReplayMicDevice, c.ReplaySystemVolume, c.ReplayMicVolume, c.ReplayCapture, c.ReplayAudioMode, c.ReplayUseLoopback);

    public ReplayService(Settings c) { cfg = c; }

    public static string? FindFfmpeg(Settings c)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var cands = new List<string>();
        if (!string.IsNullOrWhiteSpace(c.FfmpegPath)) cands.Add(c.FfmpegPath);
        var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        for (int i = 0; i < 3 && !string.IsNullOrEmpty(dir); i++) { cands.Add(Path.Combine(dir, "ffmpeg.exe")); dir = Path.GetDirectoryName(dir) ?? ""; }
        cands.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", "ffmpeg.exe"));
        try
        {
            var pk = Path.Combine(local, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(pk))
                foreach (var d in Directory.EnumerateDirectories(pk, "*FFmpeg*"))
                {
                    var f = Directory.EnumerateFiles(d, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
                    if (f != null) cands.Add(f);
                }
        }
        catch { }
        cands.Add(@"C:\ffmpeg\bin\ffmpeg.exe");
        cands.Add(@"C:\Program Files\ffmpeg\bin\ffmpeg.exe");
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            try { cands.Add(Path.Combine(d.Trim('"'), "ffmpeg.exe")); } catch { }
        return cands.FirstOrDefault(File.Exists);
    }

    static async Task<string> ListAsync(string ff, string arg)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(ff, "-hide_banner " + arg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            if (p == null) return "";
            var t = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            await Task.WhenAny(t, Task.Delay(8000));
            return t.IsCompleted ? t.Result : "";
        }
        catch { return ""; }
    }

    /// Список устройств ffmpeg печатает в поток ошибок и выходит с кодом 1 — читаем именно его.
    static async Task<string> ListDevicesAsync(string ff)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(ff, "-hide_banner -list_devices true -f dshow -i dummy")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            if (p == null) return "";
            var t = p.StandardError.ReadToEndAsync();
            _ = p.StandardOutput.ReadToEndAsync();
            await Task.WhenAny(t, Task.Delay(10000));
            return t.IsCompleted ? t.Result : "";
        }
        catch { return ""; }
    }

    static List<string> ParseAudioDevices(string text)
    {
        var res = new List<string>();
        bool audioSection = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Contains("DirectShow audio devices", StringComparison.OrdinalIgnoreCase)) { audioSection = true; continue; }
            if (line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase)) { audioSection = false; continue; }
            if (line.Contains("Alternative name", StringComparison.OrdinalIgnoreCase)) continue;
            int a = line.IndexOf('"'); if (a < 0) continue;
            int b = line.IndexOf('"', a + 1); if (b <= a) continue;
            var name = line[(a + 1)..b];
            bool marked = line.Contains("(audio)", StringComparison.OrdinalIgnoreCase);
            bool markedVideo = line.Contains("(video)", StringComparison.OrdinalIgnoreCase);
            if ((marked || (audioSection && !markedVideo)) && name.Length > 0 && !res.Contains(name)) res.Add(name);
        }
        return res;
    }

    /// Ищем устройство, которое слышит сам компьютер (а не микрофон).
    static int SystemScore(string n)
    {
        var l = n.ToLowerInvariant();
        if (l.Contains("virtual-audio-capturer")) return 100;
        if (l.Contains("stereo mix") || l.Contains("стерео микшер") || l.Contains("стереомикшер")) return 90;
        if (l.Contains("what u hear") || l.Contains("wave out mix") || l.Contains("loopback")) return 85;
        if (l.Contains("cable output")) return 80;
        if (l.Contains("voicemeeter out")) return 75;
        return 0;
    }

    static bool IsMic(string n)
    {
        var l = n.ToLowerInvariant();
        return l.Contains("микрофон") || l.Contains("microphone") || l.Contains("mic ") || l.EndsWith(" mic") || l.Contains("headset");
    }

    static string? Find(List<string> devices, string want)
    {
        want = want.Trim();
        if (want.Length == 0) return null;
        return devices.FirstOrDefault(d => d.Equals(want, StringComparison.OrdinalIgnoreCase))
            ?? devices.FirstOrDefault(d => d.Contains(want, StringComparison.OrdinalIgnoreCase));
    }

    const string NoMixHint = "нет «Стерео микшера». Включите его: Настройки → Игры → «Устройства записи Windows» → вкладка «Запись» → правая кнопка → «Показать отключённые устройства» → включить «Стерео микшер»";

    /// Какие устройства писать: звук компьютера, микрофон или оба. Порядок важен: сначала ПК, потом микрофон.
    (List<(string dev, double gain)> devs, string note) PickAudio(List<string> devices)
    {
        var devs = new List<(string, double)>();
        if (cfg.ReplayAudio == "Off") return (devs, "без звука (выключено в настройках)");
        if (devices.Count == 0) return (devs, "без звука: Windows не показала ни одного устройства записи");

        bool wantSys = cfg.ReplayAudio is "Both" or "System";
        bool wantMic = cfg.ReplayAudio is "Both" or "Mic";
        string? sys = null, mic = null;
        var problems = new List<string>();

        if (wantSys)
        {
            sys = Find(devices, cfg.ReplayAudioDevice);
            if (sys == null && cfg.ReplayAudioDevice.Trim().Length > 0) problems.Add($"устройство «{cfg.ReplayAudioDevice.Trim()}» не найдено");
            else if (sys == null)
            {
                var best = devices.OrderByDescending(SystemScore).First();
                if (SystemScore(best) > 0) sys = best; else problems.Add(NoMixHint);
            }
        }
        if (wantMic)
        {
            mic = Find(devices, cfg.ReplayMicDevice);
            if (mic == null && cfg.ReplayMicDevice.Trim().Length > 0) problems.Add($"микрофон «{cfg.ReplayMicDevice.Trim()}» не найден");
            else if (mic == null)
                mic = devices.FirstOrDefault(d => IsMic(d) && d != sys) ?? devices.FirstOrDefault(d => SystemScore(d) == 0 && d != sys);
            if (mic == null && !problems.Any(x => x.StartsWith("микрофон"))) problems.Add("микрофон не найден");
            if (mic != null && mic == sys) mic = null;
        }

        if (sys != null) devs.Add((sys, cfg.ReplaySystemVolume));
        if (mic != null) devs.Add((mic, cfg.ReplayMicVolume));

        if (devs.Count == 0) return (devs, "без звука: " + string.Join("; ", problems));
        var parts = new List<string>();
        if (sys != null) parts.Add("звук компьютера (" + sys + ")");
        if (mic != null) parts.Add("микрофон (" + mic + ")");
        var note = "со звуком: " + string.Join(" + ", parts);
        if (problems.Count > 0) note += "; " + string.Join("; ", problems);
        return (devs, note);
    }

    string Args(string enc, bool dda, List<(string dev, double gain)> audioDevs)
    {
        int fps = cfg.ReplayFps == 60 ? 60 : 30, br = Math.Clamp(cfg.ReplayBitrate, 2, 80);
        if (!dda) fps = Math.Min(fps, 30);   // совместимый захват столько не успевает
        var screens = Forms.Screen.AllScreens;
        int mi = Math.Clamp(cfg.ReplayMonitor, 0, screens.Length - 1);
        var s = screens[mi].Bounds;
        bool scale = cfg.ReplayScale == "1080p" && s.Width > 1920;
        string pix = enc == "cpu" ? "yuv420p" : "nv12";
        var sb = new StringBuilder("-hide_banner -loglevel warning -y ");
        string vf;
        if (dda)
        {
            sb.Append($"-f lavfi -i ddagrab=output_idx={mi}:framerate={fps}:draw_mouse=1 ");
            // ddagrab отдаёт кадры в видеопамяти (D3D11). Каждому кодировщику нужен свой мостик,
            // иначе ffmpeg не стартует и приходится падать на медленный gdigrab.
            // Кадр 2560×1440 BGRA весит 14,7 МБ. Выгружать его в оперативную память 60 раз в секунду
            // нельзя — это ~885 МБ/с по шине и ~9 кадров в секунду на деле. Уменьшаем прямо на видеокарте.
            int tw = 1920, th = (int)Math.Round(1920.0 * s.Height / s.Width); th -= th % 2;
            string size = $"w={tw}:h={th}:";
            switch (enc)
            {
                case "nvenc":
                    vf = "hwmap=derive_device=cuda,format=cuda,scale_cuda=" + (scale && HasFilter("scale_cuda") ? size : "") + "format=nv12";
                    if (!HasFilter("scale_cuda")) vf = "hwmap=derive_device=cuda,format=cuda";
                    break;
                case "amf":
                    vf = scale && HasFilter("scale_d3d11") ? $"scale_d3d11={tw}:{th}"
                       : scale && HasFilter("scale_amf") ? $"scale_amf={tw}:{th}" : "";
                    break;
                case "qsv":
                    vf = "hwmap=derive_device=qsv,format=qsv";
                    if (scale && HasFilter("scale_qsv")) vf += $",scale_qsv=w={tw}:h={th}:format=nv12";
                    break;
                default:    // на процессоре кадр всё равно нужен в оперативной памяти
                    vf = "hwdownload,format=bgra" + (scale ? $",scale={tw}:{th}:flags=fast_bilinear" : "") + ",format=yuv420p";
                    break;
            }
            GpuScaleSkipped = scale && enc != "cpu" && !vf.Contains("scale_");
        }
        else
        {
            sb.Append($"-f gdigrab -framerate {fps} -draw_mouse 1 -offset_x {s.X} -offset_y {s.Y} -video_size {s.Width}x{s.Height} -i desktop ");
            vf = scale ? $"scale=1920:-2:flags=fast_bilinear,format={pix}" : $"format={pix}";
        }
        foreach (var d in audioDevs)
            sb.Append("-thread_queue_size 1024 -rtbufsize 256M -f dshow -i audio=\"" + d.dev.Replace("\"", "") + "\" ");
        bool complex = audioDevs.Count > 1;
        if (!complex && vf.Length > 0) sb.Append($"-vf \"{vf}\" ");
        string rate = $"-b:v {br}M -maxrate {br * 3 / 2}M -bufsize {br * 2}M ";
        sb.Append(enc switch
        {
            "nvenc" => "-c:v h264_nvenc -preset p4 -rc vbr " + rate,
            "amf" => "-c:v h264_amf -quality speed -rc vbr_peak " + rate,
            "qsv" => "-c:v h264_qsv " + rate,
            _ => "-c:v libx264 -preset ultrafast " + rate
        });
        if (audioDevs.Count == 0) sb.Append("-an -map 0:v:0 ");
        else if (audioDevs.Count == 1)
            sb.Append($"-af \"aresample=async=1{Gain(audioDevs[0].gain)}\" -c:a aac -b:a 160k -ac 2 -map 0:v:0 -map 1:a:0 ");
        else
        {
            // Несколько источников сводим в одну дорожку: звук компьютера + микрофон.
            var graph = new StringBuilder();
            string vmap = "0:v:0";
            if (vf.Length > 0) { graph.Append($"[0:v]{vf}[vout];"); vmap = "[vout]"; }
            for (int i = 0; i < audioDevs.Count; i++)
                graph.Append($"[{i + 1}:a]aresample=async=1{Gain(audioDevs[i].gain)}[a{i}];");
            for (int i = 0; i < audioDevs.Count; i++) graph.Append($"[a{i}]");
            graph.Append($"amix=inputs={audioDevs.Count}:duration=longest:dropout_transition=0:normalize=0[aout]");
            sb.Append($"-filter_complex \"{graph}\" -c:a aac -b:a 192k -ac 2 -map \"{vmap}\" -map \"[aout]\" ");
        }
        sb.Append($"-g {fps * 2} -bf 0 -f segment -segment_time 10 -segment_format mpegts -reset_timestamps 1 -strftime 1 \"{BufferDir}\\buffer_%Y%m%d_%H%M%S.ts\"");
        return sb.ToString();
    }

    static string Gain(double v)
    {
        v = Math.Clamp(v, 0.1, 4.0);
        return Math.Abs(v - 1.0) < 0.01 ? "" : ",volume=" + v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }

    List<(string name, string args, int audio)> BuildAttempts(string encoders, string filters, List<(string dev, double gain)> audioDevs)
    {
        bool ddaOk = filters.Contains(" ddagrab ") && cfg.ReplayCapture != "gdi";
        var order = (cfg.ReplayEncoder is "nvenc" or "amf" or "qsv" or "cpu") ? new[] { cfg.ReplayEncoder, "cpu" } : new[] { "nvenc", "amf", "qsv", "cpu" };
        var list = new List<(string, string, int)>();
        // по убыванию: оба источника → только первый → без звука, чтобы запись началась в любом случае
        var sets = new List<List<(string dev, double gain)>>();
        if (audioDevs.Count > 0) sets.Add(audioDevs);
        if (audioDevs.Count > 1) sets.Add(new List<(string, double)> { audioDevs[0] });
        sets.Add(new List<(string, double)>());
        // Сначала все кодировщики с быстрым захватом: способ захвата важнее кодировщика.
        var grabs = new List<bool>();
        if (ddaOk) grabs.Add(true);
        if (cfg.ReplayCapture != "dda") grabs.Add(false);
        if (grabs.Count == 0) grabs.Add(false);
        foreach (var withDda in grabs)
            foreach (var enc in order.Distinct())
            {
                string codec = enc switch { "nvenc" => " h264_nvenc ", "amf" => " h264_amf ", "qsv" => " h264_qsv ", _ => " libx264 " };
                if (!encoders.Contains(codec)) continue;
                var tag = enc + (withDda ? "+ddagrab" : "+gdigrab");
                foreach (var set in sets)
                {
                    var args = Args(enc, withDda, set);
                    list.Add(($"{tag}+audio{set.Count}", args, set.Count));
                    // у части сборок nvenc требует явной догрузки после привязки — пробуем и такой вид
                    if (withDda && enc == "nvenc" && args.Contains("format=cuda"))
                        list.Add(($"{tag}+hwupload+audio{set.Count}", args.Replace("format=cuda,", "format=cuda,hwupload,").Replace("format=cuda\"", "format=cuda,hwupload\""), set.Count));
                }
            }
        return list;
    }

    /// Звук пишем отдельным процессом ffmpeg: внутри одного процесса звуковой вход тормозит захват экрана
    /// (замерено: 19 кадров в секунду со звуком против 60 без него).
    string AudioArgs(List<(string dev, double gain)> devs)
    {
        var sb = new StringBuilder("-hide_banner -loglevel warning -y ");
        foreach (var d in devs)
            sb.Append("-thread_queue_size 4096 -rtbufsize 256M -audio_buffer_size 80 -f dshow -i audio=\"" + d.dev.Replace("\"", "") + "\" ");
        if (devs.Count == 1)
            sb.Append($"-af \"aresample=async=1{Gain(devs[0].gain)}\" ");
        else
        {
            var graph = new StringBuilder();
            for (int i = 0; i < devs.Count; i++) graph.Append($"[{i}:a]aresample=async=1{Gain(devs[i].gain)}[a{i}];");
            for (int i = 0; i < devs.Count; i++) graph.Append($"[a{i}]");
            graph.Append($"amix=inputs={devs.Count}:duration=longest:dropout_transition=0:normalize=0[aout]");
            sb.Append($"-filter_complex \"{graph}\" -map \"[aout]\" ");
        }
        sb.Append($"-c:a aac -b:a 192k -ac 2 -f segment -segment_time 10 -segment_format adts -reset_timestamps 1 -strftime 1 \"{BufferDir}\\audio_%Y%m%d_%H%M%S.aac\"");
        return sb.ToString();
    }

    string LoopbackArgs() =>
        $"-hide_banner -loglevel warning -y -thread_queue_size 4096 -f s16le -ar {LoopbackAudio.Rate} -ac {LoopbackAudio.Channels} -i pipe:0 " +
        $"-c:a aac -b:a 192k -ac 2 -f segment -segment_time 10 -segment_format adts -reset_timestamps 1 -strftime 1 \"{BufferDir}\\audio_%Y%m%d_%H%M%S.aac\"";

    /// Звук компьютера напрямую у звуковой карты: «Стерео микшер» в Windows не нужен.
    async Task<(bool ok, string note)> TryLoopbackAsync(string ff)
    {
        try { foreach (var f in Directory.GetFiles(BufferDir, "audio_*.aac")) File.Delete(f); } catch { }
        var p = Launch(ff, LoopbackArgs(), audio: true);
        if (p == null) return (false, "");
        var l = new LoopbackAudio();
        bool wantSys = cfg.ReplayAudio is "Both" or "System", wantMic = cfg.ReplayAudio is "Both" or "Mic";
        if (!l.Start(wantSys, wantMic, cfg.ReplaySystemVolume, cfg.ReplayMicVolume, cfg.ReplayMicDevice, Math.Clamp(cfg.ReplayMicLeadMs, 0, 1000), p.StandardInput.BaseStream, out var note))
        {
            try { if (!p.HasExited) p.Kill(true); p.Dispose(); } catch { }
            return (false, note);
        }
        bool wrote = false;
        for (int i = 0; i < 30 && !p.HasExited && !wrote; i++)
        {
            await Task.Delay(100);
            try { wrote = Directory.GetFiles(BufferDir, "audio_*.aac").Length > 0; } catch { }
        }
        if (p.HasExited || !wrote)
        {
            l.Dispose();
            try { if (!p.HasExited) p.Kill(true); p.Dispose(); } catch { }
            return (false, "без звука: ffmpeg не принял поток");
        }
        loop = l; aproc = p; audioShift = l.ShiftMs / 1000.0;
        return (true, note);
    }

    /// Пробует записывать звук: сначала все источники, потом только первый. Видео при неудаче не трогаем.
    async Task<string> StartAudioAsync(string ff, List<(string dev, double gain)> devs, string note)
    {
        if (cfg.ReplayUseLoopback)
        {
            var (ok, lnote) = await TryLoopbackAsync(ff);
            if (ok) return lnote;
            if (devs.Count == 0) return lnote.Length > 0 ? lnote : note;
        }
        for (int take = devs.Count; take >= 1; take--)
        {
            var set = devs.Take(take).ToList();
            try { foreach (var f in Directory.GetFiles(BufferDir, "audio_*.aac")) File.Delete(f); } catch { }
            var p = Launch(ff, AudioArgs(set), audio: true);
            if (p == null) continue;
            bool wrote = false;
            for (int i = 0; i < 25 && !p.HasExited && !wrote; i++)
            {
                await Task.Delay(100);
                try { wrote = Directory.GetFiles(BufferDir, "audio_*.aac").Length > 0; } catch { }
            }
            if (!p.HasExited)
            {
                aproc = p;
                return take == devs.Count ? note : note + $"; второй источник не заработал, пишу только «{set[0].dev}»";
            }
            try { p.Dispose(); } catch { }
        }
        return "без звука: устройства записи не заработали";
    }

    Process? Launch(string ff, string args, bool audio = false)
    {
        try
        {
            if (!audio) lock (err) err.Clear();
            var psi = new ProcessStartInfo(ff, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true };
            var p = Process.Start(psi);
            if (p == null) return null;
            p.EnableRaisingEvents = true;
            p.ErrorDataReceived += (_, e) => { if (e.Data != null && !audio) lock (err) { if (err.Length < 6000) err.AppendLine(e.Data); } };
            if (!audio) p.Exited += (_, _) => { if (!stopping && ReferenceEquals(proc, p)) Died?.Invoke(); };
            p.BeginErrorReadLine();
            ChildJob.Add(p);
            return p;
        }
        catch (Exception e) { lock (err) err.AppendLine(e.Message); return null; }
    }

    /// null = записывается; иначе текст ошибки (NeedsFfmpeg = true, если не найден ffmpeg).
    public async Task<string?> StartAsync()
    {
        Stop();
        stopping = false; NeedsFfmpeg = false;
        var ff = FindFfmpeg(cfg);
        if (ff == null) { NeedsFfmpeg = true; return "ffmpeg не найден."; }
        try
        {
            Directory.CreateDirectory(BufferDir);
            foreach (var f in Directory.GetFiles(BufferDir)) { try { File.Delete(f); } catch { } }
        }
        catch (Exception e) { return "Не удалось подготовить папку буфера: " + e.Message; }

        var encoders = await ListAsync(ff, "-encoders");
        var filters = await ListAsync(ff, "-filters");
        var audioDevs = new List<(string dev, double gain)>(); string audioNote = "без звука (выключено в настройках)";
        if (cfg.ReplayAudio != "Off")
        {
            var devices = ParseAudioDevices(await ListDevicesAsync(ff));
            (audioDevs, audioNote) = PickAudio(devices);
        }
        bool anyAudio = cfg.ReplayAudio != "Off" && (audioDevs.Count > 0 || cfg.ReplayUseLoopback);
        AudioStatus = audioNote;
        avail = filters;
        bool separate = cfg.ReplayAudioMode != "single";
        var attempts = BuildAttempts(encoders, filters, separate ? new List<(string dev, double gain)>() : audioDevs);
        if (attempts.Count == 0) return "В этой сборке ffmpeg нет нужных кодировщиков видео.";

        var log = new StringBuilder();
        foreach (var a in attempts)
        {
            try { foreach (var f in Directory.GetFiles(BufferDir, "*.ts")) File.Delete(f); } catch { }
            var p = Launch(ff, a.args);
            if (p == null) { log.AppendLine(a.name + ": не запустился"); continue; }
            // успех виден сразу, как только появился первый отрезок, а не через фиксированные 3 секунды
            bool wrote = false;
            for (int i = 0; i < 40 && !p.HasExited && !wrote; i++)
            {
                await Task.Delay(100);
                try { wrote = Directory.GetFiles(BufferDir, "buffer_*.ts").Length > 0; } catch { }
            }
            log.AppendLine(a.name + ": " + (p.HasExited ? "не пошёл" : "работает"));
            log.AppendLine("  " + a.args);
            if (p.HasExited) { string e0; lock (err) e0 = err.ToString().Trim(); log.AppendLine("  " + e0.Replace("\n", "\n  ")); }
            if (!p.HasExited)
            {
                proc = p; CurrentSignature = Sig(cfg); StartCleaner();
                WriteLog(log);
                SlowCapture = a.name.Contains("gdigrab");
                VideoStatus = SlowCapture
                    ? "захват совместимый (gdigrab): возможны рывки, поставьте 30 к/с и «Не больше 1080p»"
                    : "захват быстрый (ddagrab)" + (GpuScaleSkipped ? ", пишу в полном разрешении (видеокарта не умеет уменьшать на лету)" : "");
                if (separate && anyAudio) AudioStatus = await StartAudioAsync(ff, audioDevs, audioNote);
                else if (!separate && a.audio < audioDevs.Count)
                    AudioStatus = a.audio == 0
                        ? "без звука: устройства записи не заработали"
                        : $"только звук компьютера: микрофон «{audioDevs[1].dev}» не заработал";
                return null;
            }
        }
        WriteLog(log);
        return "Не удалось начать запись экрана. Подробности: %AppData%\\DynamicIsland\\replay.log";
    }

    static void WriteLog(StringBuilder log)
    {
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(Path.Combine(Settings.Dir, "replay.log"), log.ToString()); } catch { }
    }

    /// Одна проба: запускает запись, ждёт, считает НАСТОЯЩИЕ (не повторяющиеся) кадры в секунду.
    async Task<(double fps, string info)> MeasureAsync(string ff, int seconds)
    {
        var err = await StartAsync();
        if (err != null) return (-1, "не началась: " + err);
        var info = VideoStatus + "; " + AudioStatus;
        await Task.Delay(seconds * 1000);

        var tmp = Path.Combine(Path.GetTempPath(), "di-diag");
        try { Directory.CreateDirectory(tmp); foreach (var f in Directory.GetFiles(tmp)) File.Delete(f); } catch { }
        var copied = new List<string>();
        try
        {
            foreach (var f in Directory.GetFiles(BufferDir, "buffer_*.ts").OrderBy(x => x, StringComparer.Ordinal))
            {
                var dst = Path.Combine(tmp, Path.GetFileName(f));
                using (var a2 = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var b2 = File.Create(dst)) a2.CopyTo(b2);
                copied.Add(dst);
            }
        }
        catch (Exception ex) { return (-1, info + "; не удалось скопировать буфер: " + ex.Message); }
        Stop();
        if (copied.Count == 0) return (-1, info + "; в буфере не появилось ни одного отрезка");

        var list = Path.Combine(tmp, "list.txt");
        File.WriteAllLines(list, copied.Select(f => "file '" + f.Replace('\\', '/').Replace("'", "'\\''") + "'"));
        var probe = await RunCapture(ff, $"-hide_banner -f concat -safe 0 -i \"{list}\" -map 0:v:0 -f null -");
        var deci = await RunCapture(ff, $"-hide_banner -f concat -safe 0 -i \"{list}\" -map 0:v:0 -vf mpdecimate -f null -");
        int total = LastFrames(probe), uniq = LastFrames(deci);
        double secs = LastSeconds(probe);
        if (secs < 0.5) return (-1, info + "; запись слишком короткая");
        return (uniq / secs, info + $"; кадров {total}, настоящих {uniq}, {secs:0.0} с");
    }

    /// Проверка записи: три пробы подряд, чтобы стало видно, что именно тормозит.
    public async Task<string> DiagnoseAsync()
    {
        var r = new StringBuilder();
        r.AppendLine("Диагностика записи экрана — " + DateTime.Now);
        var ff = FindFfmpeg(cfg);
        r.AppendLine("ffmpeg: " + (ff ?? "НЕ НАЙДЕН"));
        if (ff == null) return Save(r);
        var ver = await ListAsync(ff, "-version");
        r.AppendLine("версия: " + (ver.Split('\n').FirstOrDefault() ?? "").Trim());

        var filters = await ListAsync(ff, "-filters");
        var encoders = await ListAsync(ff, "-encoders");
        r.AppendLine("быстрый захват ddagrab: " + (filters.Contains(" ddagrab ") ? "есть" : "НЕТ — нужна свежая сборка ffmpeg"));
        foreach (var (name, codec) in new[] { ("NVIDIA h264_nvenc", " h264_nvenc "), ("AMD h264_amf", " h264_amf "), ("Intel h264_qsv", " h264_qsv "), ("процессор libx264", " libx264 ") })
            r.AppendLine("  кодировщик " + name + ": " + (encoders.Contains(codec) ? "есть" : "нет"));
        foreach (var fl in new[] { "scale_cuda", "scale_qsv", "scale_d3d11", "scale_amf", "hwmap" })
            r.AppendLine("  " + fl + ": " + (filters.Contains(" " + fl + " ") ? "есть" : "нет"));
        var screens = Forms.Screen.AllScreens;
        var b = screens[Math.Clamp(cfg.ReplayMonitor, 0, screens.Length - 1)].Bounds;
        r.AppendLine($"экран записи: №{cfg.ReplayMonitor + 1} из {screens.Length}, {b.Width}×{b.Height}");
        r.AppendLine($"настройки: {cfg.ReplayFps} к/с, {cfg.ReplayBitrate} Мбит/с, {cfg.ReplayScale}, кодировщик {cfg.ReplayEncoder}, захват {cfg.ReplayCapture}");
        r.AppendLine();

        bool was = Running;
        // Своё окно с движением: иначе измеряли бы неподвижный рабочий стол, а не скорость захвата.
        var motion = new MotionWindow(cfg.ReplayMonitor);
        motion.Show();
        var save = (cfg.ReplayAudio, cfg.ReplayScale, cfg.ReplayFps, cfg.ReplayBitrate, cfg.ReplayAudioMode);
        var results = new List<(string name, double fps)>();
        try
        {
            foreach (var (label, apply) in new (string, Action)[]
            {
                ("1) как настроено (звук отдельным процессом)", () => { }),
                ("2) без звука", () => cfg.ReplayAudio = "Off"),
                ("3) звук внутри одного процесса (старый способ)", () => cfg.ReplayAudioMode = "single"),
                ("4) без уменьшения, 30 к/с, 20 Мбит/с", () => { cfg.ReplayScale = "Native"; cfg.ReplayFps = 30; cfg.ReplayBitrate = 20; }),
            })
            {
                (cfg.ReplayAudio, cfg.ReplayScale, cfg.ReplayFps, cfg.ReplayBitrate, cfg.ReplayAudioMode) = save;
                apply();
                var (fps, info) = await MeasureAsync(ff, 6);
                results.Add((label, fps));
                r.AppendLine(label + ": " + (fps < 0 ? info : $"{fps:0.0} настоящих кадров в секунду  [{info}]"));
            }
        }
        finally
        {
            (cfg.ReplayAudio, cfg.ReplayScale, cfg.ReplayFps, cfg.ReplayBitrate, cfg.ReplayAudioMode) = save;
            cfg.Save();
            motion.Close();
            if (was) { var e2 = await StartAsync(); if (e2 != null) r.AppendLine("обратно включить запись не удалось: " + e2); }
        }

        r.AppendLine();
        double best = results.Count == 0 ? -1 : results.Max(x => x.fps);
        if (best >= 45) r.AppendLine("ВЫВОД: запись плавная хотя бы в одном режиме — смотрите, какой из них, и поставьте такие настройки.");
        else if (best >= 25) r.AppendLine("ВЫВОД: терпимо, но не 60. Лучший режим указан выше.");
        else r.AppendLine("ВЫВОД: захват не успевает во всех режимах. Пришлите этот отчёт и файл replay.log из той же папки.");
        r.AppendLine("Подсказка: проба 3 — это старый способ, где звук тормозил видео. Если проба 1 близка к пробе 2 — разделение процессов помогло.");
        return Save(r);
    }

    static string Save(StringBuilder r)
    {
        var path = Path.Combine(Settings.Dir, "replay-diagnostics.txt");
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(path, r.ToString()); } catch { }
        return path;
    }

    static async Task<string> RunCapture(string ff, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(ff, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var t = p.StandardError.ReadToEndAsync();
            _ = p.StandardOutput.ReadToEndAsync();
            await Task.WhenAny(t, Task.Delay(120000));
            return t.IsCompleted ? t.Result : "";
        }
        catch (Exception e) { return e.Message; }
    }

    static int LastFrames(string text)
    {
        var ms = System.Text.RegularExpressions.Regex.Matches(text, @"frame=\s*(\d+)");
        return ms.Count == 0 ? 0 : int.Parse(ms[^1].Groups[1].Value);
    }

    static double LastSeconds(string text)
    {
        var ms = System.Text.RegularExpressions.Regex.Matches(text, @"time=(\d+):(\d+):(\d+(?:\.\d+)?)");
        if (ms.Count == 0) return 0;
        var g = ms[^1].Groups;
        return int.Parse(g[1].Value) * 3600 + int.Parse(g[2].Value) * 60 + double.Parse(g[3].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    void StartCleaner()
    {
        cleaner?.Dispose();
        cleaner = new System.Threading.Timer(_ => Clean(), null, 20000, 20000);
    }

    void Clean()
    {
        try
        {
            var cut = DateTime.Now.AddMinutes(-(Math.Clamp(cfg.ReplayKeepMinutes, 1, 30) + 1));
            foreach (var f in Directory.GetFiles(BufferDir, "buffer_*.ts")) if (File.GetLastWriteTime(f) < cut) File.Delete(f);
            foreach (var f in Directory.GetFiles(BufferDir, "audio_*.aac")) if (File.GetLastWriteTime(f) < cut) File.Delete(f);
        }
        catch { }
    }

    public void Stop()
    {
        stopping = true;
        cleaner?.Dispose(); cleaner = null;
        var lp = loop; loop = null; audioShift = 0;
        try { lp?.Dispose(); } catch { }
        var ap = aproc; aproc = null;
        if (ap != null)
        {
            try
            {
                if (!ap.HasExited)
                {
                    // поток PCM закрываем, для dshow достаточно «q»
                    try { if (lp != null) ap.StandardInput.BaseStream.Close(); else { ap.StandardInput.Write("q"); ap.StandardInput.Flush(); } } catch { }
                    if (!ap.WaitForExit(2500)) ap.Kill(true);
                }
            }
            catch { }
            try { ap.Dispose(); } catch { }
        }
        var p = proc; proc = null;
        if (p != null)
        {
            try
            {
                if (!p.HasExited)
                {
                    try { p.StandardInput.Write("q"); p.StandardInput.Flush(); } catch { }
                    if (!p.WaitForExit(3000)) p.Kill(true);
                }
            }
            catch { }
            try { p.Dispose(); } catch { }
            // запись экрана не оставляем на диске
            try { foreach (var f in Directory.GetFiles(BufferDir)) File.Delete(f); } catch { }
        }
    }

    /// Склеивает последние минуты из буфера в mp4 (без перекодирования). Возвращает (путь, ошибка).
    static double DurationOf(string ff, string file)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(ff, $"-hide_banner -i \"{file}\" -c copy -f null -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })!;
            var t = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(30000)) { try { p.Kill(true); } catch { } return 0; }
            return LastSeconds(t);
        }
        catch { return 0; }
    }

    /// Копия отрезка, который ffmpeg ещё пишет: иначе в конце клипа ломаются кадры.
    static string CopyTail(string file, string name)
    {
        try
        {
            var tail = Path.Combine(BufferDir, name);
            using (var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = File.Create(tail)) src.CopyTo(dst);
            return tail;
        }
        catch { return file; }
    }

    static void WriteList(string path, List<string> files) =>
        File.WriteAllLines(path, files.Select(f => "file '" + f.Replace('\\', '/').Replace("'", "'\\''") + "'"));

    /// Склеивает последние минуты из буфера в mp4 (без перекодирования). Возвращает (путь, ошибка).
    public async Task<(string? path, string? error)> SaveClipAsync()
    {
        if (!Running) return (null, "Откат не запущен.");
        var ff = FindFfmpeg(cfg);
        if (ff == null) return (null, "ffmpeg не найден.");
        return await Task.Run<(string?, string?)>(() =>
        {
            try
            {
                int clip = Math.Min(Math.Clamp(cfg.ReplayClipMinutes, 1, 30), Math.Clamp(cfg.ReplayKeepMinutes, 1, 30));
                var cut = DateTime.Now.AddMinutes(-clip).AddSeconds(-12);
                List<string> Pick(string mask) => Directory.GetFiles(BufferDir, mask)
                    .OrderBy(f => f, StringComparer.Ordinal).Where(f => File.GetLastWriteTime(f) >= cut).ToList();

                var vids = Pick("buffer_*.ts");
                if (vids.Count == 0) return (null, "В буфере пока нет записи (подождите около 10 секунд после включения).");
                var auds = Pick("audio_*.aac");

                // Начало каждой дорожки: время закрытия первого отрезка минус его длительность.
                // По разнице выравниваем звук с картинкой — процессы запускались не одновременно.
                double offset = 0;
                if (auds.Count > 0)
                {
                    var startV = File.GetLastWriteTime(vids[0]).AddSeconds(-DurationOf(ff, vids[0]));
                    var startA = File.GetLastWriteTime(auds[0]).AddSeconds(-DurationOf(ff, auds[0]));
                    offset = (startA - startV).TotalSeconds;
                    if (Math.Abs(offset) > 30) offset = 0;      // что-то не так — лучше без сдвига
                    offset -= audioShift;                       // подстройка задержки микрофона
                }

                vids[^1] = CopyTail(vids[^1], "_tail.ts");
                if (auds.Count > 0) auds[^1] = CopyTail(auds[^1], "_tail.aac");

                var folder = string.IsNullOrWhiteSpace(cfg.ReplayFolder) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "DynamicIsland") : cfg.ReplayFolder;
                Directory.CreateDirectory(folder);
                var vlist = Path.Combine(BufferDir, "vlist.txt"); WriteList(vlist, vids);
                var outFile = Path.Combine(folder, $"Replay_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.mp4");

                string Num2(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                var args = new StringBuilder("-hide_banner -loglevel error -y ");
                args.Append($"-f concat -safe 0 -i \"{vlist}\" ");
                if (auds.Count > 0)
                {
                    var alist = Path.Combine(BufferDir, "alist.txt"); WriteList(alist, auds);
                    // Звук начался позже — сдвигаем его вперёд; начался раньше — отрезаем лишнее начало.
                    if (offset > 0.02) args.Append($"-itsoffset {Num2(offset)} ");
                    else if (offset < -0.02) args.Append($"-ss {Num2(-offset)} ");
                    args.Append($"-f concat -safe 0 -i \"{alist}\" -map 0:v:0 -map 1:a:0 -shortest ");
                }
                else args.Append("-map 0:v:0 ");
                args.Append($"-c copy -movflags +faststart \"{outFile}\"");

                var psi = new ProcessStartInfo(ff, args.ToString()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using var p = Process.Start(psi)!;
                var text = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(180000)) { try { p.Kill(true); } catch { } return (null, "Сборка клипа заняла слишком долго."); }
                if (p.ExitCode != 0 || !File.Exists(outFile)) return (null, "ffmpeg не смог собрать клип: " + (text.Length > 200 ? text[..200] : text));
                return (outFile, null);
            }
            catch (Exception ex) { return (null, ex.Message); }
        });
    }
}
