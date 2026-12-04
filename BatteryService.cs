using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace DynamicIsland;

/// Заряд беспроводных мышей, клавиатур, геймпадов и наушников. Источники:
///  • Xbox-геймпады — через XInput;
///  • любые Bluetooth-устройства, про которые Windows сама знает заряд (то же число, что в «Параметрах»);
///  • любые USB/радио-устройства со стандартным полем заряда HID (многие клавиатуры и мыши с донглом);
///  • DualSense / DualShock 4 — из их HID-отчёта (по проводу и по Bluetooth);
///  • мыши Logitech (Lightspeed, Unifying, Bolt и по Bluetooth) — по протоколу HID++ 2.0.
/// Всё читается в фоне раз в минуту; ничего не пишет в устройства, кроме стандартных запросов HID++.
sealed class BatteryService : IDisposable
{
    public enum Kind { Mouse, Keyboard, Pad, Headset }
    public sealed record Item(Kind Kind, string Name, int Percent, bool Charging, string Src = "");

    public event Action<IReadOnlyList<Item>>? Updated;
    public IReadOnlyList<Item> Items { get; private set; } = Array.Empty<Item>();

    readonly Timer timer, fast;
    int busySlow, busyFast, fastAgain;
    DateTime lastRun = DateTime.MinValue;
    // Logitech опрашивается медленно (по протоколу HID++ это несколько запросов с ожиданием),
    // всё остальное — быстро и часто, поэтому отключённые устройства исчезают за пару секунд
    List<Item> logi = new();

    public BatteryService()
    {
        timer = new Timer(_ => RefreshSlow(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60));
        fast = new Timer(_ => RefreshFast(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
    }

    /// Обновить сейчас (например, при раскрытии панели), но не чаще раза в 20 секунд.
    public void RefreshSoon()
    {
        ThreadPool.QueueUserWorkItem(_ => RefreshFast());
        if ((DateTime.Now - lastRun).TotalSeconds > 20) ThreadPool.QueueUserWorkItem(_ => RefreshSlow());
    }

    /// Что-то подключили или отключили (кабель зарядки, донгл, геймпад) — переснять список устройств
    /// и перечитать заряд сразу и ещё несколько раз, пока устройства переподключаются.
    public void DeviceChanged()
    {
        Hid.ResetCache();
        foreach (var ms in new[] { 300, 1500, 4000, 8000 })
            _ = Task.Delay(ms).ContinueWith(_ => RefreshFast());
        _ = Task.Delay(2500).ContinueWith(_ => RefreshSlow());
    }

    void RefreshSlow()
    {
        if (Interlocked.Exchange(ref busySlow, 1) == 1) return;
        try
        {
            lastRun = DateTime.Now;
            List<Item> l;
            try { l = Logitech.Read().Select(i => i with { Src = "logi" }).ToList(); } catch { l = new(); }
            logi = l;
            Publish(null);
        }
        catch { }
        finally { Volatile.Write(ref busySlow, 0); }
    }

    List<Item> quick = new();

    void RefreshFast()
    {
        // уже идёт опрос — попросим повторить сразу после него, чтобы не потерять отключение
        if (Interlocked.Exchange(ref busyFast, 1) == 1) { Volatile.Write(ref fastAgain, 1); return; }
        try
        {
            do
            {
                Volatile.Write(ref fastAgain, 0);
                var list = new List<Item>();
                void Add(IEnumerable<Item> src)
                {
                    foreach (var it in src)
                        if (!list.Any(x => x.Kind == it.Kind && Same(x.Name, it.Name))) list.Add(it);
                }
                try { Add(Sony.Read()); } catch { }
                try { Add(Mchose.Read()); } catch { }
                try { Add(Bluetooth.Read()); } catch { }
                try { Add(StandardHid.Read()); } catch { }
                // Xbox-геймпад по Bluetooth уже найден под своим именем — XInput его не дублирует
                try { if (!list.Any(x => x.Kind == Kind.Pad && x.Name.Contains("xbox", StringComparison.OrdinalIgnoreCase))) Add(XInput.Read()); } catch { }
                quick = list;
                Publish(null);
            } while (Volatile.Read(ref fastAgain) == 1);
        }
        catch { }
        finally { Volatile.Write(ref busyFast, 0); }
    }

    readonly object pubLock = new();
    void Publish(object? _)
    {
        lock (pubLock)
        {
            var list = logi.ToList();
            foreach (var it in quick)
                if (!list.Any(x => x.Kind == it.Kind && Same(x.Name, it.Name))) list.Add(it);
            if (list.SequenceEqual(Items)) return;
            Items = list;
        }
        try { Updated?.Invoke(Items); } catch { }
    }

    static bool Same(string a, string b) =>
        a.Equals(b, StringComparison.OrdinalIgnoreCase) || a.Contains(b, StringComparison.OrdinalIgnoreCase) || b.Contains(a, StringComparison.OrdinalIgnoreCase);

    public void Dispose() { timer.Dispose(); fast.Dispose(); }

    // ------------------------------------------------------------------ XInput (Xbox)
    static class XInput
    {
        [StructLayout(LayoutKind.Sequential)] struct BATT { public byte Type, Level; }
        [StructLayout(LayoutKind.Sequential)] struct STATE { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint user, out STATE s);
        [DllImport("xinput1_4.dll")] static extern uint XInputGetBatteryInformation(uint user, byte devType, out BATT b);

        public static IEnumerable<Item> Read()
        {
            var r = new List<Item>();
            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out _) != 0) continue;                       // не подключён
                if (XInputGetBatteryInformation(i, 0, out var b) != 0) continue;
                // 1 — проводной (батареи нет), 0 — отключён, 0xFF — неизвестно
                if (b.Type is 0 or 1 or 0xFF) continue;
                int pct = b.Level switch { 0 => 5, 1 => 35, 2 => 70, _ => 100 };
                r.Add(new Item(Kind.Pad, "Геймпад Xbox", pct, false));
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ Bluetooth (то, что знает Windows)
    static class Bluetooth
    {
        static readonly Guid BattKey = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5");   // DEVPKEY_Bluetooth_Battery, pid 2
        static readonly Guid CodKey = new("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A");    // DEVPKEY_Bluetooth_ClassOfDevice, pid 10

        /// Класс Bluetooth-устройства: периферия (клавиатура/мышь) или звук. null — Windows не знает.
        static Kind? FromClassOfDevice(IntPtr set, ref Native.SP_DEVINFO_DATA data)
        {
            var key = new Native.DEVPROPKEY { fmtid = CodKey, pid = 10 };
            var b = new byte[8];
            if (!Native.SetupDiGetDevicePropertyW(set, ref data, ref key, out _, b, (uint)b.Length, out uint n, 0) || n < 4) return null;
            uint cod = BitConverter.ToUInt32(b, 0);
            uint major = (cod >> 8) & 0x1F, minor = (cod >> 2) & 0x3F;
            if (major == 0x04) return Kind.Headset;                        // аудио
            if (major == 0x05)                                            // периферия
            {
                if ((minor & 0x10) != 0) return Kind.Keyboard;            // клавиатура (и клавиатура+мышь)
                if ((minor & 0x20) != 0) return Kind.Mouse;               // указатель
                if ((minor & 0x0F) is 1 or 2) return Kind.Pad;            // джойстик / геймпад
            }
            return null;
        }

        public static IEnumerable<Item> Read()
        {
            var r = new List<Item>();
            var set = Native.SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_ALLCLASSES);
            if (set == new IntPtr(-1)) return r;
            try
            {
                var data = new Native.SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<Native.SP_DEVINFO_DATA>() };
                var key = new Native.DEVPROPKEY { fmtid = BattKey, pid = 2 };
                var buf = new byte[512];
                for (uint i = 0; Native.SetupDiEnumDeviceInfo(set, i, ref data); i++)
                {
                    if (!Native.SetupDiGetDevicePropertyW(set, ref data, ref key, out _, buf, (uint)buf.Length, out uint n, 0) || n < 1) continue;
                    int pct = buf[0];
                    if (pct > 100) continue;
                    var name = Native.FriendlyName(set, ref data);
                    if (name.Length == 0) continue;
                    // сначала по названию, потом по классу Bluetooth-устройства; остальное с батареей — почти всегда наушники
                    var kind = Classify(name) ?? FromClassOfDevice(set, ref data) ?? (NotHeadset(name) ? null : Kind.Headset);
                    if (kind == null) continue;
                    // у наушников Windows часто заводит несколько узлов («Stereo», «Hands-Free») — убираем приписки
                    if (kind == Kind.Headset) name = CleanAudioName(name);
                    r.Add(new Item(kind.Value, name, pct, false));
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return r;
        }
    }

    static bool NotHeadset(string name)
    {
        var n = name.ToLowerInvariant();
        string[] other = { "phone", "телефон", "iphone", "galaxy s", "pixel", "watch", "часы", "pen", "перо", "remote", "пульт" };
        return other.Any(n.Contains);
    }

    static string CleanAudioName(string name)
    {
        foreach (var t in new[] { " Hands-Free AG Audio", " Hands-Free AG", " Hands-Free", " Stereo", " Avrcp Transport", " LE", " Audio" })
            if (name.EndsWith(t, StringComparison.OrdinalIgnoreCase)) name = name[..^t.Length];
        return name.Trim();
    }

    /// Мышь это или геймпад — по названию (у Bluetooth-устройств другого признака обычно нет).
    internal static Kind? Classify(string name)
    {
        var n = name.ToLowerInvariant();
        string[] pad = { "controller", "gamepad", "xbox", "dualsense", "dualshock", "joy-con", "pro controller", "геймпад", "джойстик", "8bitdo", "stadia", "wireless controller" };
        string[] mouse = { "mouse", "maus", "мышь", "mx master", "mx anywhere", "mx ergo", "g pro", "g305", "g502", "g703", "g903", "superlight",
                           "viper", "deathadder", "basilisk", "orochi", "pulsefire", "rival", "aerox", "model o", "model d", "trackball", "pebble", "lift" };
        string[] head = { "headphone", "headset", "наушник", "гарнитур", "buds", "airpods", "earbuds", "soundcore", "anker", "liberty", "life q", "space one",
                          "wh-", "wf-", "jbl", "beats", "bose", "sennheiser", "momentum", "hyperx", "cloud", "arctis", "nova", "freebuds", "redmi buds", "nothing ear" };
        string[] kb = { "keyboard", "клавиатур", "keys", "mx mechanical", "craft", "k380", "k400", "k780", "k850", "g915", "g913", "g715", "magic keyboard", "blackwidow", "huntsman", "apex", "alloy", "keychron", "akko", "mchose k", "ajazz" };
        if (kb.Any(n.Contains)) return Kind.Keyboard;
        if (head.Any(n.Contains)) return Kind.Headset;
        if (pad.Any(n.Contains)) return Kind.Pad;
        if (mouse.Any(n.Contains)) return Kind.Mouse;
        return null;
    }

    // ------------------------------------------------------------------ Sony DualSense / DualShock 4
    static class Sony
    {
        public static IEnumerable<Item> Read()
        {
            var r = new List<Item>();
            foreach (var d in Hid.Devices())
            {
                if (d.Vid != 0x054C) continue;
                bool ds5 = d.Pid is 0x0CE6 or 0x0DF2;
                bool ds4 = d.Pid is 0x05C4 or 0x09CC or 0x0BA0;
                if (!ds5 && !ds4 || d.InLen < 10) continue;
                using var h = Hid.Open(d.Path, read: true);
                if (h == null) continue;
                var rep = Hid.ReadReport(h, d.InLen, 400, x => x[0] == 0x01 || x[0] == 0x31 || x[0] == 0x11);
                if (rep == null) continue;
                int? pct = null; bool chg = false;
                if (ds5)
                {
                    int off = rep[0] == 0x31 ? 54 : rep[0] == 0x01 && rep.Length > 60 ? 53 : -1;
                    if (off > 0 && off < rep.Length)
                    {
                        int lvl = rep[off] & 0x0F, status = rep[off] >> 4;
                        chg = status == 1;
                        pct = status == 2 ? 100 : Math.Min(100, lvl * 10 + 5);
                    }
                }
                else
                {
                    int off = rep[0] == 0x11 ? 32 : rep[0] == 0x01 && rep.Length > 30 ? 30 : -1;
                    if (off > 0 && off < rep.Length)
                    {
                        int lvl = rep[off] & 0x0F; chg = (rep[off] & 0x10) != 0;
                        pct = Math.Min(100, lvl * 10 + (chg ? 0 : 5));
                    }
                }
                if (pct != null) r.Add(new Item(Kind.Pad, ds5 ? "DualSense" : "DualShock 4", pct.Value, chg));
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ Наушники MCHOSE (V9 / V9 PRO / G9 PRO / S9 PRO, донгл 291D)
    // Тот же запрос, что делает MCHOSE HUB: выходной отчёт 0x55 «65 01» в коллекцию FF90,
    // ответ 55 65 <заряд %> <состояние: 2 — разряжается, 3 — заряжается, 4 — полный, 26 — наушники спят>.
    static class Mchose
    {
        public static IEnumerable<Item> Read()
        {
            var r = new List<Item>();
            // 291D — радиодонгл; 0D8C (C-Media) — сами наушники, когда воткнуты кабелем и заряжаются:
            // тогда донгл молчит, а наушники отвечают тем же отчётом (и сами шлют его раз в ~10 с)
            foreach (var d in Hid.Devices().OrderByDescending(d => d.Vid == 0x0D8C).Where(d => d.UsagePage == 0xFF90 && d.OutLen >= 3 && d.InLen >= 4 &&
                     (d.Vid == 0x291D || d.Vid == 0x0D8C && d.Product.Contains("MCHOSE", StringComparison.OrdinalIgnoreCase))))
            {
                using var h = Hid.Open(d.Path, read: true, write: true);
                if (h == null) continue;
                var req = new byte[d.OutLen];
                req[0] = 0x55; req[1] = 0x65; req[2] = 0x01;
                if (!Hid.Write(h, req)) continue;
                var rep = Hid.ReadReport(h, d.InLen, 1200, x => x[0] == 0x55 && x[1] == 0x65);
                if (rep == null) continue;
                int pct = rep[2], st = rep[3];
                if (st == 26 || pct > 100) continue;            // наушники выключены/спят — не показываем
                var name = d.Product.Length > 0 ? CleanAudioName(System.Text.RegularExpressions.Regex.Replace(d.Product, @"\s+HEADSET$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) : "Наушники MCHOSE";
                r.Add(new Item(Kind.Headset, name, st == 4 ? 100 : pct, st == 3 || d.Vid == 0x0D8C && st != 4, "mchose"));
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ Любые HID-устройства со стандартным зарядом
    // Многие беспроводные клавиатуры, мыши и их донглы сообщают заряд стандартным полем HID «Battery Strength».
    // Его же читает Windows. Модель не важна — лишь бы устройство это поле отдавало.
    static class StandardHid
    {
        public static IEnumerable<Item> Read()
        {
            var r = new List<Item>();
            // Logitech, Sony и MCHOSE читаются своими способами точнее — здесь их пропускаем
            foreach (var g in Hid.Devices().Where(d => d.Batt is { Length: > 0 } && d.Vid is not (0x046D or 0x054C or 0x291D or 0x0D8C)).GroupBy(d => (d.Vid, d.Pid, d.Product)))
            {
                int? pct = null;
                foreach (var d in g) { pct = Hid.ReadStandardBattery(d); if (pct != null) break; }
                if (pct == null) continue;
                // что это: по главной коллекции устройства (клавиатура/мышь/геймпад), потом по названию
                var all = Hid.Devices().Where(x => x.Vid == g.Key.Vid && x.Pid == g.Key.Pid).ToList();
                Kind? kind = all.Any(x => x.UsagePage == 1 && x.Usage == 6) ? Kind.Keyboard
                           : all.Any(x => x.UsagePage == 1 && x.Usage == 2) ? Kind.Mouse
                           : all.Any(x => x.UsagePage == 1 && x.Usage is 4 or 5) ? Kind.Pad
                           : Classify(g.Key.Product);
                // у донгла «мышь+клавиатура» обе коллекции — решает название
                if (kind == Kind.Keyboard && all.Any(x => x.UsagePage == 1 && x.Usage == 2) && Classify(g.Key.Product) is Kind byName) kind = byName;
                if (kind == null) continue;
                string name = g.Key.Product.Length > 0 ? g.Key.Product : kind switch { Kind.Keyboard => "Клавиатура", Kind.Mouse => "Мышь", _ => "Геймпад" };
                r.Add(new Item(kind.Value, name, pct.Value, false, "hid"));
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ Logitech HID++ 2.0
    static class Logitech
    {
        const byte SW = 0x0B;          // наш «номер программы» в запросах, чтобы не путать ответы с G Hub

        public static IEnumerable<Item> Read()
        {
            var r = new List<Item>();
            // длинная коллекция HID++: страница 0xFF00, usage 0x0002, отчёт 0x11 (20 байт)
            foreach (var d in Hid.Devices().Where(d => d.Vid == 0x046D && d.UsagePage == 0xFF00 && d.Usage == 0x0002 && d.OutLen >= 20))
            {
                using var h = Hid.Open(d.Path, read: true, write: true);
                if (h == null) continue;
                // приёмник: устройства с номерами 1..6; мышь по Bluetooth/проводу отвечает на 0xFF
                var idxs = d.Pid is 0xC52B or 0xC532 or 0xC534 or 0xC539 or 0xC53A or 0xC53F or 0xC541 or 0xC545 or 0xC547 or 0xC548 or 0xC54D
                    ? new byte[] { 1, 2, 3, 4, 5, 6 } : new byte[] { 0xFF, 1 };
                foreach (var idx in idxs)
                {
                    try
                    {
                        var it = ReadOne(h, d, idx);
                        if (it != null) { r.Add(it); if (idx == 0xFF) break; }
                    }
                    catch { }
                }
            }
            return r;
        }

        static Item? ReadOne(FileStream h, Hid.Dev d, byte idx)
        {
            byte fBatt = Feature(h, d, idx, 0x1004); int kind = 4;
            if (fBatt == 0) { fBatt = Feature(h, d, idx, 0x1000); kind = 0; }
            if (fBatt == 0) { fBatt = Feature(h, d, idx, 0x1001); kind = 1; }
            if (fBatt == 0) return null;

            int pct; bool chg;
            var p = Call(h, d, idx, fBatt, (byte)(kind == 4 ? 1 : 0));
            if (p == null) return null;
            if (kind == 4) { pct = p[0]; chg = p[2] is 1 or 2; if (p[2] == 3) pct = 100; }
            else if (kind == 0) { pct = p[0]; chg = p[2] is >= 1 and <= 4; }
            else { int mv = (p[0] << 8) | p[1]; chg = (p[2] & 0x80) != 0; pct = VoltToPct(mv); }
            if (pct is < 0 or > 100) return null;

            string name = "Мышь Logitech";
            int type = -1;
            byte fName = Feature(h, d, idx, 0x0005);
            if (fName != 0)
            {
                var cnt = Call(h, d, idx, fName, 0);
                if (cnt != null && cnt[0] is > 0 and < 64)
                {
                    var sb = new StringBuilder();
                    for (int off = 0; off < cnt[0] && sb.Length < cnt[0]; )
                    {
                        var part = Call(h, d, idx, fName, 1, (byte)off);
                        if (part == null) break;
                        int take = Math.Min(16, cnt[0] - off);
                        sb.Append(Encoding.ASCII.GetString(part, 0, take).TrimEnd('\0'));
                        off += take;
                    }
                    if (sb.Length > 0) name = sb.ToString().Trim();
                }
                var t = Call(h, d, idx, fName, 2);
                if (t != null) type = t[0];
            }
            // 0 клавиатура, 1 пульт, 2 цифровой блок, 3 мышь, 4 тачпад, 5 трекбол, 8 гарнитура, 9 руль, 10 геймпад…
            Kind k = type switch { 0 or 2 => Kind.Keyboard, 9 or 10 or 11 => Kind.Pad, 3 or 4 or 5 or -1 => Kind.Mouse, _ => (Kind)(-1) };
            if ((int)k == -1) return null;
            return new Item(k, name, pct, chg);
        }

        static int VoltToPct(int mv)
        {
            int[] v = { 4186, 4067, 3989, 3922, 3859, 3811, 3778, 3751, 3717, 3671, 3500 };
            if (mv >= v[0]) return 100;
            for (int i = 1; i < v.Length; i++)
                if (mv >= v[i]) return (int)Math.Round(100 - 10 * (i - 1) - 10.0 * (v[i - 1] - mv) / (v[i - 1] - v[i]));
            return 0;
        }

        /// Номер функции (feature index) по её коду, 0 — функции нет.
        static byte Feature(FileStream h, Hid.Dev d, byte idx, ushort id)
        {
            var p = Call(h, d, idx, 0x00, 0, (byte)(id >> 8), (byte)id);
            return p == null ? (byte)0 : p[0];
        }

        /// Запрос HID++ 2.0; возвращает 16 байт параметров ответа или null (ошибка, устройство спит, нет ответа).
        static byte[]? Call(FileStream h, Hid.Dev d, byte idx, byte feat, byte fn, params byte[] args)
        {
            var req = new byte[d.OutLen];
            req[0] = 0x11; req[1] = idx; req[2] = feat; req[3] = (byte)((fn << 4) | SW);
            Array.Copy(args, 0, req, 4, Math.Min(args.Length, 16));
            if (!Hid.Write(h, req)) return null;
            var resp = Hid.ReadReport(h, d.InLen, 600, x =>
                x.Length >= 20 && x[1] == idx &&
                ((x[0] == 0x11 && x[2] == feat && x[3] == req[3]) ||          // ответ
                 (x[0] == 0x11 && x[2] == 0xFF && x[3] == feat && x[4] == req[3]) ||   // ошибка HID++ 2.0
                 (x[0] == 0x10 && x[2] == 0x8F)));                              // ошибка HID++ 1.0 (устройство не на связи)
            if (resp == null || resp[0] != 0x11 || resp[2] != feat) return null;
            return resp.Skip(4).Take(16).ToArray();
        }
    }

    // ------------------------------------------------------------------ HID
    static class Hid
    {
        public sealed record Dev(string Path, ushort Vid, ushort Pid, ushort UsagePage, ushort Usage, int InLen, int OutLen, string Product, int FeatLen = 0, BattCap[]? Batt = null);
        /// Где в отчётах устройства лежит стандартный «уровень заряда» (страница 0x06, usage 0x20).
        public sealed record BattCap(int Type, byte ReportId, ushort Link, int Min, int Max);

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS c);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, StringBuilder b, int len);
        [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public uint Size; public ushort VendorID, ProductID, VersionNumber; }
        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort a, b, c, d, e, f, g, h, i, j;
        }
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

        [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, byte[] caps, ref ushort len, IntPtr pp);
        [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr pp, byte[] report, uint len);
        [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);
        [DllImport("hid.dll")] static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] b, int len);

        /// Ищет в описании устройства «Battery Strength» (Generic Device Controls 0x06 / 0x20) во входных и feature-отчётах.
        static BattCap[] BatteryCaps(IntPtr pp, HIDP_CAPS c)
        {
            var res = new List<BattCap>();
            foreach (var (type, count) in new[] { (0, (int)c.c), (2, (int)c.i) })   // 0 — входные, 2 — feature
            {
                if (count == 0) continue;
                var buf = new byte[72 * count];
                ushort len = (ushort)count;
                if (HidP_GetValueCaps(type, buf, ref len, pp) != 0x00110000) continue;
                for (int k = 0; k < len; k++)
                {
                    int o = 72 * k;
                    ushort page = BitConverter.ToUInt16(buf, o);
                    byte rid = buf[o + 2];
                    ushort link = BitConverter.ToUInt16(buf, o + 6);
                    bool range = buf[o + 12] != 0;
                    int min = BitConverter.ToInt32(buf, o + 40), max = BitConverter.ToInt32(buf, o + 44);
                    ushort u0 = BitConverter.ToUInt16(buf, o + 56), u1 = BitConverter.ToUInt16(buf, o + 58);
                    bool has = page == 0x06 && (range ? u0 <= 0x20 && 0x20 <= u1 : u0 == 0x20);
                    if (has) res.Add(new BattCap(type, rid, link, min, max));
                }
            }
            return res.ToArray();
        }

        /// Читает стандартный уровень заряда, если устройство его отдаёт. null — не получилось.
        public static int? ReadStandardBattery(Dev d)
        {
            if (d.Batt == null || d.Batt.Length == 0) return null;
            using var h = CreateFile(d.Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return null;
            if (!HidD_GetPreparsedData(h, out var pp)) return null;
            try
            {
                foreach (var bc in d.Batt)
                {
                    int len = bc.Type == 2 ? d.FeatLen : d.InLen;
                    if (len <= 0) continue;
                    var rep = new byte[len]; rep[0] = bc.ReportId;
                    bool ok = bc.Type == 2 ? HidD_GetFeature(h, rep, len) : HidD_GetInputReport(h, rep, len);
                    if (!ok) continue;
                    if (HidP_GetUsageValue(bc.Type, 0x06, bc.Link, 0x20, out uint v, pp, rep, (uint)len) != 0x00110000) continue;
                    int pct = bc.Max > bc.Min ? (int)Math.Round(((int)v - bc.Min) * 100.0 / (bc.Max - bc.Min)) : (int)v;
                    if (pct is >= 0 and <= 100) return pct;
                }
            }
            catch { }
            finally { HidD_FreePreparsedData(pp); }
            return null;
        }

        static List<Dev>? cache; static DateTime cacheAt;
        public static void ResetCache() => cache = null;

        public static List<Dev> Devices()
        {
            if (cache != null && (DateTime.Now - cacheAt).TotalSeconds < 50) return cache;
            var list = new List<Dev>();
            HidD_GetHidGuid(out var g);
            var set = Native.SetupDiGetClassDevs(ref g, null, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
            if (set == new IntPtr(-1)) return list;
            try
            {
                var ifd = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
                for (uint i = 0; Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref ifd); i++)
                {
                    var path = Native.InterfacePath(set, ref ifd);
                    if (path == null) continue;
                    using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);   // без доступа — только узнать, что это
                    if (h.IsInvalid) continue;
                    var a = new HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(h, ref a)) continue;
                    if (!HidD_GetPreparsedData(h, out var pp)) continue;
                    try
                    {
                        if (HidP_GetCaps(pp, out var c) != 0x00110000) continue;
                        bool vendor = a.VendorID is 0x046D or 0x054C or 0x291D or 0x0D8C;
                        var batt = BatteryCaps(pp, c);
                        if (!vendor && batt.Length == 0) continue;           // чужое устройство без стандартного заряда — не нужно
                        var sb = new StringBuilder(128);
                        string prod = HidD_GetProductString(h, sb, 256) ? sb.ToString().Trim() : "";
                        list.Add(new Dev(path, a.VendorID, a.ProductID, c.UsagePage, c.Usage, c.InputReportByteLength, c.OutputReportByteLength, prod, c.FeatureReportByteLength, batt));
                    }
                    finally { HidD_FreePreparsedData(pp); }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            cache = list; cacheAt = DateTime.Now;
            return list;
        }

        /// Открывает HID-устройство для обмена отчётами. Поток закрывает и сам дескриптор.
        public static FileStream? Open(string path, bool read, bool write = false)
        {
            uint acc = (read ? 0x80000000u : 0) | (write ? 0x40000000u : 0);
            var h = CreateFile(path, acc, 3, IntPtr.Zero, 3, 0x40000000 /* OVERLAPPED */, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); return null; }
            try { return new FileStream(h, write && read ? FileAccess.ReadWrite : write ? FileAccess.Write : FileAccess.Read, 0, true); }
            catch { h.Dispose(); return null; }
        }

        public static bool Write(FileStream fs, byte[] data)
        {
            try { return fs.WriteAsync(data, 0, data.Length).Wait(500); }
            catch { return false; }
        }

        /// Читает отчёты, пока не попадётся подходящий или не выйдет время.
        public static byte[]? ReadReport(FileStream fs, int len, int timeoutMs, Func<byte[], bool> match)
        {
            if (len <= 0) return null;
            var until = DateTime.Now.AddMilliseconds(timeoutMs);
            try
            {
                while (DateTime.Now < until)
                {
                    var buf = new byte[len];
                    using var cts = new CancellationTokenSource(until - DateTime.Now);
                    int n;
                    try { n = fs.ReadAsync(buf, 0, len, cts.Token).GetAwaiter().GetResult(); }
                    catch (OperationCanceledException) { return null; }
                    if (n > 0 && match(buf)) return buf;
                }
            }
            catch { }
            return null;
        }
    }

    // ------------------------------------------------------------------ SetupAPI
    static class Native
    {
        public const uint DIGCF_PRESENT = 0x02, DIGCF_ALLCLASSES = 0x04, DIGCF_DEVICEINTERFACE = 0x10;
        [StructLayout(LayoutKind.Sequential)] public struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] public struct SP_DEVICE_INTERFACE_DATA { public uint cbSize; public Guid InterfaceClassGuid; public uint Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] public struct DEVPROPKEY { public Guid fmtid; public uint pid; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SetupDiGetClassDevs(IntPtr cls, string? en, IntPtr wnd, uint flags);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SetupDiGetClassDevs(ref Guid cls, string? en, IntPtr wnd, uint flags);
        [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint i, ref SP_DEVINFO_DATA d);
        [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA ifd);
        [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA d, ref DEVPROPKEY key, out uint type, byte[] buf, uint size, out uint req, uint flags);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA d, uint prop, out uint type, byte[] buf, uint size, out uint req);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA ifd, IntPtr detail, uint size, out uint req, IntPtr dev);

        public static string FriendlyName(IntPtr set, ref SP_DEVINFO_DATA d)
        {
            var b = new byte[1024];
            foreach (uint prop in new uint[] { 0x0C /* FRIENDLYNAME */, 0x00 /* DEVICEDESC */ })
                if (SetupDiGetDeviceRegistryPropertyW(set, ref d, prop, out _, b, (uint)b.Length, out uint n) && n > 2)
                    return Encoding.Unicode.GetString(b, 0, (int)n).TrimEnd('\0');
            return "";
        }

        public static string? InterfacePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA ifd)
        {
            SetupDiGetDeviceInterfaceDetailW(set, ref ifd, IntPtr.Zero, 0, out uint req, IntPtr.Zero);
            if (req == 0) return null;
            var mem = Marshal.AllocHGlobal((int)req);
            try
            {
                Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);   // cbSize структуры SP_DEVICE_INTERFACE_DETAIL_DATA_W
                if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifd, mem, req, out _, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(mem + 4);
            }
            finally { Marshal.FreeHGlobal(mem); }
        }
    }
}
