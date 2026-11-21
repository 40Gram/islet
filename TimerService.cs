using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DynamicIsland;

public class TimerItem { public string Title { get; set; } = "Таймер"; public DateTime Due { get; set; } [JsonIgnore] public string DueText => ReminderParser.DueText(Due); }

/// Таймеры и напоминания хранятся в timers.json и переживают перезапуск. Просроченные срабатывают при старте.
public class TimerService
{
    public List<TimerItem> Items { get; } = new();
    public event Action<TimerItem>? Fired;
    static string FilePath => Path.Combine(Settings.Dir, "timers.json");

    public TimerService()
    {
        try { if (File.Exists(FilePath)) Items.AddRange(JsonSerializer.Deserialize<TimerItem[]>(File.ReadAllText(FilePath)) ?? Array.Empty<TimerItem>()); } catch { }
    }
    void Save() { try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(Items.ToArray())); } catch { } }
    public void AddAt(DateTime due, string title) { Items.Add(new TimerItem { Due = due, Title = string.IsNullOrWhiteSpace(title) ? "Таймер" : title.Trim() }); Save(); }
    public void Remove(TimerItem t) { Items.Remove(t); Save(); }
    public void Clear() { Items.Clear(); Save(); }
    public void Check()
    {
        var now = DateTime.Now;
        var due = Items.Where(i => i.Due <= now).ToList();
        foreach (var i in due) { Items.Remove(i); Fired?.Invoke(i); }
        if (due.Count > 0) Save();
    }
}

public class TaskItem { public string Text { get; set; } = ""; public bool Done { get; set; } }

public class TaskStore
{
    public List<TaskItem> Items { get; } = new();
    static string FilePath => Path.Combine(Settings.Dir, "tasks.json");
    public TaskStore()
    {
        try { if (File.Exists(FilePath)) Items.AddRange(JsonSerializer.Deserialize<TaskItem[]>(File.ReadAllText(FilePath)) ?? Array.Empty<TaskItem>()); } catch { }
    }
    void Save() { try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(Items.ToArray())); } catch { } }
    public void Add(string text) { Items.Add(new TaskItem { Text = text.Trim() }); Save(); }
    public bool MarkDone(int n) { if (n < 1 || n > Items.Count) return false; Items[n - 1].Done = true; Save(); return true; }
    public bool Remove(int n) { if (n < 1 || n > Items.Count) return false; Items.RemoveAt(n - 1); Save(); return true; }
    public string Summary() => Items.Count == 0 ? "Задач нет." : string.Join("\n", Items.Select((t, i) => $"{i + 1}. {(t.Done ? "✔ " : "")}{t.Text}"));
}
