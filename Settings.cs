using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DynamicIsland;

public class Settings
{
    public int MonitorIndex { get; set; } = 0;
    /// Где по горизонтали стоит панель: доля ширины экрана, 0.5 — по центру.
    public double IslandPos { get; set; } = 0.5;
    public string Character { get; set; } = "Eyes";
    [JsonIgnore] public bool CharacterEnabled => Character != "None";
    public string Theme { get; set; } = "Night";
    public string UiProfile { get; set; } = "Minimal";
    // Профиль «Свой»: цвета и форма берутся из CustomBase, а состав и порядок — из «пазлов».
    public string CustomBase { get; set; } = "Minimal";
    public string CustomMini { get; set; } = Puzzle.MiniDefault;
    public string CustomTabs { get; set; } = Puzzle.TabsDefault;
    public string CustomHome { get; set; } = Puzzle.HomeDefault;
    public string CustomTiles { get; set; } = Puzzle.TilesDefault;
    public string CustomPower { get; set; } = Puzzle.PowerDefault;
    // Внешний вид своего профиля. Пусто / 0 / -1 — как у выбранной основы.
    public string CustomAccent { get; set; } = "";
    public string CustomBg { get; set; } = "";
    public int CustomRound { get; set; } = -1;          // скругление блоков, 0–30
    public int CustomOpacity { get; set; } = 100;       // непрозрачность фона панели, 40–100 %
    public int CustomClockSize { get; set; }            // размер времени на свёрнутой панели, 12–24
    public string CustomFont { get; set; } = "";
    public bool CustomGlow { get; set; }                // цветная подсветка снизу  // Minimal | Modern | Amber | Classic
    public bool WaveBottom { get; set; } = true;        // низ островка колышется под звук
    public bool ClipToast { get; set; } = true;
    public string CommandHotkey { get; set; } = "Ctrl+Alt+Space";
    public string ScreenshotHotkey { get; set; } = "Ctrl+Alt+S";
    public List<UserCommand> Commands { get; set; } = new();
    public bool DownloadsEnabled { get; set; } = true;
    public List<string> WorkMode { get; set; } = new();
    public List<string> GameMode { get; set; } = new();
    public List<Protocol> Protocols { get; set; } = new();
    public bool ReduceMotion { get; set; } = false;
    public bool Hidden { get; set; } = false;
    public int HistoryMax { get; set; } = 200;
    public int HistoryDays { get; set; } = 30;
    public int CollapseDelayMs { get; set; } = 500;
    /// Как открывается панель: "hover" — наведением (с задержкой и защитой), "click" — только кликом.
    public string OpenMode { get; set; } = "hover";
    /// Сколько курсор должен спокойно постоять на панели, чтобы она раскрылась.
    public int HoverOpenMs { get; set; } = 200;
    public bool AlwaysVisible { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool DefaultsSeeded { get; set; }
    public bool V8Seeded { get; set; }
    public bool V9Seeded { get; set; }
    public bool V10Seeded { get; set; }
    public bool V11Seeded { get; set; }
    public bool V12Seeded { get; set; }
    public bool V13Seeded { get; set; }
    public bool V14Seeded { get; set; }
    public bool V15Seeded { get; set; }
    public bool V16Seeded { get; set; }
    public bool V17Seeded { get; set; }
    public bool V18Seeded { get; set; }
    public bool ReminderOverlay { get; set; } = true;
    public string ClickerButton { get; set; } = "Left";
    public bool ClickerDouble { get; set; }
    public int ClickerIntervalMs { get; set; } = 100;
    public int ClickerJitter { get; set; }
    public int ClickerMaxClicks { get; set; }
    public string ClickerMode { get; set; } = "Cursor";
    public int ClickerX { get; set; }
    public int ClickerY { get; set; }
    public string ClickerHotkey { get; set; } = "Ctrl+Alt+K";
    public List<HoldKey> HoldKeys { get; set; } = new();
    /// Клик в точку экрана по клавише.
    public List<PointClick> PointClicks { get; set; } = new();
    public bool ReplayEnabled { get; set; }
    public int ReplayKeepMinutes { get; set; } = 10;
    public int ReplayClipMinutes { get; set; } = 5;
    public int ReplayFps { get; set; } = 30;
    public int ReplayBitrate { get; set; } = 10;
    public string ReplayScale { get; set; } = "Native";
    public string ReplayEncoder { get; set; } = "auto";
    public string ReplayCapture { get; set; } = "auto";   // auto | dda (быстрый) | gdi (совместимый)
    public int ReplayMonitor { get; set; } = 0;
    public string ReplayFolder { get; set; } = "";
    public string FfmpegPath { get; set; } = "";
    public string ReplayHotkey { get; set; } = "Ctrl+Alt+R";
    public string ReplayAudio { get; set; } = "Both";     // Both | System | Mic | Off
    public string ReplayAudioDevice { get; set; } = "";   // звук компьютера; пусто = выбрать самому
    public string ReplayMicDevice { get; set; } = "";     // микрофон; пусто = выбрать самому
    public double ReplaySystemVolume { get; set; } = 1.0;
    public double ReplayMicVolume { get; set; } = 1.0;
    /// На сколько мс сдвинуть голос раньше: у Bluetooth и части USB-микрофонов своя задержка.
    public int ReplayMicLeadMs { get; set; }
    public string ReplayAudioMode { get; set; } = "separate";  // separate | single
    public bool ReplayUseLoopback { get; set; } = true;        // звук ПК напрямую, без «Стерео микшера»
    public bool ShowDate { get; set; } = true;
    /// Обложка играющего трека в свёрнутой полоске. По умолчанию выключена.
    public bool MiniCoverShown { get; set; }

    // Полоска нагрузки на вкладке «Управление»
    public bool StatsEnabled { get; set; } = true;

    // Автозамена текста: строки вида «сокращение = замена». По умолчанию выключена.
    public bool SnippetsEnabled { get; set; }
    public string SnippetsText { get; set; } = "";
    public bool GreetingEnabled { get; set; } = true;
    public string GreetingText { get; set; } = "Привет";
    public int GreetingSeconds { get; set; } = 6;
    public double PhotoLeftX { get; set; } = 0.33;
    public double PhotoLeftY { get; set; } = 0.42;
    public double PhotoRightX { get; set; } = 0.67;
    public double PhotoRightY { get; set; } = 0.42;
    public double PhotoEyeSize { get; set; } = 0.24;
    public bool PhotoPixelate { get; set; }
    public int PhotoPixels { get; set; } = 16;
    public List<AppHotkey> AppHotkeys { get; set; } = new();
    public bool CrosshairEnabled { get; set; }
    public string CrosshairStyle { get; set; } = "Cross";
    public string CrosshairColor { get; set; } = "#00FF66";
    public double CrosshairSize { get; set; } = 12;
    public double CrosshairThickness { get; set; } = 2;
    public double CrosshairGap { get; set; } = 4;
    public double CrosshairOpacity { get; set; } = 0.95;
    public int CrosshairMonitor { get; set; } = 0;
    public string CrosshairHotkey { get; set; } = "Ctrl+Alt+X";
    public bool BlockCharacterSet { get; set; }
    public string SearchName { get; set; } = "Яндекс";
    public string SearchUrl { get; set; } = "https://yandex.ru/search/?text=";
    public bool WeatherEnabled { get; set; } = true;
    /// Заряд беспроводной мыши и геймпада посередине шапки главной.
    public bool BatteryEnabled { get; set; } = true;
    /// Тот же заряд маленькими значками на свёрнутом острове (справа).
    public bool MiniBattery { get; set; } = true;
    /// Быстро потрясли мышью — курсор ненадолго увеличивается, чтобы его найти.
    public bool ShakeToFind { get; set; } = true;
    public string City { get; set; } = "";
    public string CityName { get; set; } = "";
    public double? Lat { get; set; }
    public double? Lon { get; set; }

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland");
    static string FilePath => Path.Combine(Dir, "settings.json");

    /// Настроек ещё не было — первая установка.
    [JsonIgnore] public bool Fresh { get; set; }
    /// Язык интерфейса: "ru" или "en".
    public string Language { get; set; } = "ru";

    public static Settings Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        // Новая установка: все разовые переносы старых версий уже «сделаны» — новому человеку
        // не добавляются ни чужие программы, ни протоколы, ни клавиши.
        var s = new Settings
        {
            Fresh = true, DefaultsSeeded = true, V8Seeded = true, V9Seeded = true, V10Seeded = true, V11Seeded = true, V12Seeded = true,
            V13Seeded = true, V14Seeded = true, V15Seeded = true, V16Seeded = true, V17Seeded = true, V18Seeded = true
        };
        if (System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ru")
        {
            s.Language = "en"; s.SearchName = "Google"; s.SearchUrl = "https://www.google.com/search?q="; s.GreetingText = "Hi";
        }
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
