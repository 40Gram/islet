using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace DynamicIsland;

/// «Залипание» клавиш: первое нажатие горячей клавиши зажимает клавишу, второе отпускает.
public class KeyHoldService
{
    readonly Settings cfg;
    readonly HashSet<string> held = new();

    public KeyHoldService(Settings c) { cfg = c; }

    public bool IsHeld(string key) => held.Contains(key);
    public string Status => string.Join(", ", held);

    static bool Vk(string name, out int vk)
    {
        vk = 0;
        if (!Enum.TryParse<Key>(name, true, out var k)) return false;
        vk = KeyInterop.VirtualKeyFromKey(k);
        return vk != 0;
    }

    public void Press(string key)
    {
        if (key.Length == 0 || held.Contains(key) || !Vk(key, out var vk)) return;
        InputSim.Key(vk, true);
        held.Add(key);
    }

    public void Release(string key)
    {
        if (!held.Remove(key)) return;
        if (Vk(key, out var vk)) InputSim.Key(vk, false);
    }

    public void Toggle(string key) { if (held.Contains(key)) Release(key); else Press(key); }

    public void ToggleAll()
    {
        if (held.Count > 0) ReleaseAll();
        else foreach (var k in cfg.HoldKeys) Press(k.Key);
    }

    public void ReleaseAll() { foreach (var k in held.ToList()) Release(k); }

    /// После изменения настроек отпускает зажатые клавиши, которых больше нет в списке.
    public void Sync()
    {
        var keep = cfg.HoldKeys.Select(h => h.Key).ToHashSet();
        foreach (var k in held.ToList()) if (!keep.Contains(k)) Release(k);
    }
}
