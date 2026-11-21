using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;   // AudioSessionState лежит здесь, а не в CoreAudioApi

namespace DynamicIsland;

/// Одна строка микшера: приложение и его громкость.
public class MixItem
{
    public string Name = "";
    public string Key = "";
    public AudioSessionControl? Session;
    public float Volume
    {
        get { try { return Session?.SimpleAudioVolume.Volume ?? 0f; } catch { return 0f; } }
        set { try { if (Session != null) Session.SimpleAudioVolume.Volume = Math.Clamp(value, 0f, 1f); } catch { } }
    }
    public bool Mute
    {
        get { try { return Session?.SimpleAudioVolume.Mute ?? false; } catch { return false; } }
        set { try { if (Session != null) Session.SimpleAudioVolume.Mute = value; } catch { } }
    }
}

/// Громкость отдельных приложений (Windows ведёт её сама, мы только читаем и пишем).
public class AppMixer : IDisposable
{
    MMDeviceEnumerator? en;
    MMDevice? dev;
    readonly List<MixItem> items = new();

    static string NameOf(AudioSessionControl s)
    {
        try
        {
            if (s.IsSystemSoundsSession) return "Системные звуки";
            var pid = (int)s.GetProcessID;
            if (pid > 0)
            {
                using var p = Process.GetProcessById(pid);
                var t = p.MainWindowTitle;
                if (!string.IsNullOrWhiteSpace(t) && t.Length <= 28) return t;
                return p.ProcessName;
            }
        }
        catch { }
        var d = "";
        try { d = s.DisplayName; } catch { }
        return string.IsNullOrWhiteSpace(d) ? "Приложение" : d;
    }

    public List<MixItem> Refresh()
    {
        foreach (var i in items) { try { i.Session?.Dispose(); } catch { } }
        items.Clear();
        try
        {
            en ??= new MMDeviceEnumerator();
            dev?.Dispose();
            dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = dev.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                try
                {
                    if (s.State == AudioSessionState.AudioSessionStateExpired) { s.Dispose(); continue; }
                    var name = NameOf(s);
                    items.Add(new MixItem { Name = name, Key = name + "|" + s.GetProcessID, Session = s });
                }
                catch { try { s.Dispose(); } catch { } }
            }
        }
        catch { }
        return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public void Dispose()
    {
        foreach (var i in items) { try { i.Session?.Dispose(); } catch { } }
        items.Clear();
        try { dev?.Dispose(); } catch { }
        try { en?.Dispose(); } catch { }
        dev = null; en = null;
    }
}
