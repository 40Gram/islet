using System;
using System.Runtime.InteropServices;

namespace DynamicIsland;

/// Имитация мыши и клавиатуры через SendInput (для автокликера и залипания клавиш).
public static class InputSim
{
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);

    static void Send(INPUT i) => SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());

    public static void Mouse(string button, bool down)
    {
        uint f = button switch
        {
            "Right" => down ? 0x0008u : 0x0010u,
            "Middle" => down ? 0x0020u : 0x0040u,
            _ => down ? 0x0002u : 0x0004u
        };
        var i = new INPUT { type = 0 };
        i.u.mi = new MOUSEINPUT { dwFlags = f };
        Send(i);
    }

    /// Печатает текст как символы Unicode — раскладка клавиатуры не важна.
    public static void Text(string s)
    {
        foreach (char ch in s)
        {
            if (ch == '\n') { Key(0x0D, true); Key(0x0D, false); continue; }
            if (ch == '\r') continue;
            for (int down = 1; down >= 0; down--)
            {
                var i = new INPUT { type = 1 };
                i.u.ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004u | (down == 1 ? 0u : 0x0002u) };
                Send(i);
            }
        }
    }

    static readonly int[] Extended = { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x6F, 0xA3, 0xA5, 0x5B, 0x5C, 0x90 };

    /// Нажимает (down) или отпускает (!down) клавишу по сканкоду, как физическая клавиатура: так её видят и игры.
    public static void Key(int vk, bool down)
    {
        uint scan = MapVirtualKey((uint)vk, 0);
        uint flags = down ? 0u : 0x0002u;
        var ki = new KEYBDINPUT();
        if (scan != 0)
        {
            ki.wScan = (ushort)scan; flags |= 0x0008;
            if (Array.IndexOf(Extended, vk) >= 0) flags |= 0x0001;
        }
        else ki.wVk = (ushort)vk;
        ki.dwFlags = flags;
        var i = new INPUT { type = 1 };
        i.u.ki = ki;
        Send(i);
    }
}
