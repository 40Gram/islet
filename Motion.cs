using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Animation;

namespace DynamicIsland;

/// Плавность анимаций.
public static class Motion
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string? device, int mode, ref DEVMODE dm);

    /// WPF по умолчанию крутит анимации на 60 кадрах, даже если монитор 144 или 165 Гц —
    /// на таком мониторе это и есть «не плавно». Подстраиваемся под частоту экрана (до 240).
    public static void UseMonitorFrameRate()
    {
        int hz = 60;
        try
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(null, -1, ref dm) && dm.dmDisplayFrequency > 1) hz = dm.dmDisplayFrequency;
        }
        catch { }
        hz = Math.Clamp(hz, 60, 240);
        try
        {
            Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline),
                new FrameworkPropertyMetadata { DefaultValue = (int?)hz });
        }
        catch { }   // уже задано — не страшно
    }
}

/// Пружина, как у настоящего Dynamic Island: быстро разгоняется, мягко доезжает
/// и чуть-чуть (на 2–3 %) перелетает. В отличие от BackEase нет «рывка» в конце.
public sealed class SpringEase : IEasingFunction
{
    readonly double zeta, omega, norm;

    public SpringEase(double damping = 0.78, double stiffness = 11)
    {
        zeta = damping; omega = stiffness;
        norm = Raw(1);
    }

    double Raw(double t)
    {
        if (zeta >= 1) return 1 - Math.Exp(-omega * t) * (1 + omega * t);
        double wd = omega * Math.Sqrt(1 - zeta * zeta);
        return 1 - Math.Exp(-zeta * omega * t) * (Math.Cos(wd * t) + zeta * omega / wd * Math.Sin(wd * t));
    }

    public double Ease(double t) => t <= 0 ? 0 : t >= 1 ? 1 : Raw(t) / norm;
}
