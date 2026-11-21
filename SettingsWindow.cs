using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public class SettingsWindow : Window
{
    readonly Settings cfg;
    StackPanel p = new();
    ComboBox? charCombo;
    Action? appliedCb;
    public Func<Task<string>>? DiagnoseRequested;
    readonly Grid pageHost = new();
    readonly StackPanel tabBar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 12, 14, 4) };
    readonly List<Action> commits = new();
    StackPanel cur = new();

    async Task LoadPhotoAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Выберите фото", Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Все файлы|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var r = await PhotoImport.ImportAsync(dlg.FileName);
            cfg.PhotoLeftX = r.Lx; cfg.PhotoLeftY = r.Ly; cfg.PhotoRightX = r.Rx; cfg.PhotoRightY = r.Ry; cfg.PhotoEyeSize = r.EyeSize; cfg.PhotoPixelate = false;
            if (charCombo != null) foreach (ComboBoxItem it in charCombo.Items) if ((string)it.Tag == "Photo") charCombo.SelectedItem = it;
            OpenEyeEditor(r.FaceFound ? "Лицо найдено, глаза расставлены автоматически. Поправьте кружки, если нужно." : "Лицо не найдено. Перетащите кружки на глаза.");
        }
        catch (Exception ex) { Msg.Show("Не удалось загрузить фото: " + ex.Message, Branding.Name); }
    }

    void OpenEyeEditor(string hint)
    {
        if (!PhotoHead.Exists) { Msg.Show("Сначала загрузите фото.", Branding.Name); return; }
        new EyeEditorWindow(cfg, appliedCb, hint) { Owner = this }.ShowDialog();
    }

    /// Открыть вкладку настроек по названию.
    public void ShowPage(string title)
    {
        foreach (var t in tabBar.Children.OfType<RadioButton>())
            if ((string)t.Content == title) { t.IsChecked = true; return; }
    }

    void NewPage(string title)
    {
        p = new StackPanel { Margin = new Thickness(14, 8, 14, 10) };
        bool first = pageHost.Children.Count == 0;
        var sv = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = first ? Visibility.Visible : Visibility.Collapsed };
        pageHost.Children.Add(sv);
        var tab = new RadioButton { Content = title, GroupName = "settingsTabs", IsChecked = first, Style = (Style)FindResource("SettingsTab") };
        tab.Checked += (_, _) => { foreach (UIElement e in pageHost.Children) e.Visibility = e == sv ? Visibility.Visible : Visibility.Collapsed; };
        tabBar.Children.Add(tab);
    }

    void Mono(string text) => cur.Children.Add(new TextBlock
    {
        Text = text, FontFamily = new FontFamily("Consolas"), FontSize = 12, Margin = new Thickness(0, 4, 0, 6),
        Foreground = (Brush)FindResource("DimBrush"), TextWrapping = TextWrapping.Wrap
    });

    public SettingsWindow(Settings c, Action applied)
    {
        cfg = c; appliedCb = applied;
        var profileBefore = cfg.UiProfile;      // чтобы заметить именно переключение НА пчелиный
        Title = Branding.Name + " — настройки"; Icon = Branding.WindowIcon; Width = 700; Height = 600; MinHeight = 420; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (Brush)FindResource("BgBrush"); Foreground = (Brush)FindResource("TextBrush"); FontFamily = (FontFamily)FindResource("UiFont"); FontSize = 13;
        var scr = Forms.Screen.AllScreens.Select((s, i) => ($"{i + 1}: {s.Bounds.Width}×{s.Bounds.Height}", i.ToString())).ToArray();

        NewPage("Основное");
        Combo("Язык / Language", new[] { ("Русский", "ru"), ("English", "en") }, () => cfg.Language, v => cfg.Language = v);
        Head("Панель");
        Chk("Всегда показывать панель", cfg.AlwaysVisible, v => cfg.AlwaysVisible = v);
        Chk("Прятать панель, когда другое приложение на весь экран", cfg.HideInFullscreen, v => cfg.HideInFullscreen = v);
        Combo("Раскрывать панель", new[] { ("Наведением (с защитой от случайного)", "hover"), ("Только кликом", "click") }, () => cfg.OpenMode, v => cfg.OpenMode = v);
        Num("Задержка наведения, мс (сколько держать курсор на панели)", cfg.HoverOpenMs, 120, 2000, v => cfg.HoverOpenMs = (int)v);
        Chk("Меньше анимации", cfg.ReduceMotion, v => cfg.ReduceMotion = v);
        Chk("Уведомление при копировании", cfg.ClipToast, v => cfg.ClipToast = v);
        Chk("Показывать дату на панели", cfg.ShowDate, v => cfg.ShowDate = v);
        Chk("Обложка играющего трека на свёрнутой панели", cfg.MiniCoverShown, v => cfg.MiniCoverShown = v);
        Chk("Здороваться при запуске (текст рядом с персонажем)", cfg.GreetingEnabled, v => cfg.GreetingEnabled = v);
        Txt("Текст приветствия", cfg.GreetingText, v => cfg.GreetingText = v.Trim());
        Num("Сколько секунд показывать", cfg.GreetingSeconds, 2, 60, v => cfg.GreetingSeconds = (int)v);
        Chk("Напоминания поверх всего, в том числе поверх игры (Enter — закрыть, Пробел — отложить на 10 мин)", cfg.ReminderOverlay, v => cfg.ReminderOverlay = v);
        Chk("Запускать вместе с Windows", App.IsAutostart(), App.SetAutostart);
        charCombo = Combo("Персонаж", new[] { ("Художник", "Block"), ("Моё фото", "Photo"), ("Глазки", "Eyes"), ("Пчёлка", "Bee"), ("Котик", "Cat"), ("Без персонажа", "None") }, () => cfg.Character, v => cfg.Character = v);
        var photoRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
        var loadPhoto = new Button { Content = "Загрузить фото…", Margin = new Thickness(0, 0, 8, 0) };
        var tunePhoto = new Button { Content = "Настроить глаза…" };
        loadPhoto.Click += async (_, _) => await LoadPhotoAsync();
        tunePhoto.Click += (_, _) => OpenEyeEditor("");
        photoRow.Children.Add(loadPhoto); photoRow.Children.Add(tunePhoto);
        cur.Children.Add(photoRow);
        Combo("Профиль оформления", new[] { ("Минимализм", "Minimal"), ("Свой (собрать в «Конструкторе»)", "Custom"), ("Новый", "Modern"), ("Пчелиный", "Bee"), ("Янтарный", "Amber"), ("Классический", "Classic") }, () => cfg.UiProfile, v => cfg.UiProfile = v);
        Note("Панель можно передвинуть вдоль верхнего края: зажмите левой кнопкой пустое место на ней и ведите. Двойной клик по пустому месту — обратно в центр.");
        Btn2("Вернуть панель в центр", () => { cfg.IslandPos = 0.5; cfg.Save(); applied(); });
        Chk("Низ островка колышется под звук", cfg.WaveBottom, v => cfg.WaveBottom = v);
        LevelMeter();
        Note("Пчелиный профиль: соты на фоне, медовые цвета, цветок вместо разделителя. Цвета у него свои, «Тема» на него не влияет. При включении программа задаст один вопрос. Янтарный: чёрные блоки на янтарном фоне, у него палитра тоже своя.");
        Combo("Тема", new[] { ("Ночь", "Night"), ("Океан", "Ocean"), ("Фиолетовая", "Violet"), ("Роза", "Rose"), ("Медовая", "Honey") }, () => cfg.Theme, v => cfg.Theme = v);
        Combo("Монитор", scr, () => cfg.MonitorIndex.ToString(), v => cfg.MonitorIndex = int.Parse(v));
        Head("Погода");
        Chk("Показывать погоду", cfg.WeatherEnabled, v => cfg.WeatherEnabled = v);
        Txt("Город", cfg.City, v => { if (v.Trim() != cfg.City) { cfg.City = v.Trim(); cfg.Lat = null; cfg.Lon = null; } });

        // ---------- Конструктор своего профиля ----------
        NewPage("Конструктор");
        Head("🧩 Свой профиль");
        Note("Соберите панель как пазл. Ниже — макеты, кусочки в них выглядят так же, как будут на панели. Тащите кусочек мышью на другое место; вниз, в «запас» — чтобы спрятать; из запаса обратно в макет — чтобы показать. Клик по кусочку тоже прячет или возвращает его. После «Сохранить» включится профиль «Свой».");
        string baseBefore = cfg.CustomBase;
        var baseCombo = Combo("Цвета и форма как у", new[] { ("Минимализм", "Minimal"), ("Новый", "Modern"), ("Пчелиный", "Bee"), ("Янтарный", "Amber"), ("Классический", "Classic") }, () => cfg.CustomBase, v => cfg.CustomBase = v);

        Head("Свёрнутая панель — слева направо");
        var miniRow = new PuzzleBoard(PuzzleBoard.Kind.Mini, Puzzle.Parse(cfg.CustomMini, Puzzle.MiniDefault));
        cur.Children.Add(miniRow);
        Note("Полоски музыки и обложка видны на панели только пока что-то играет. Приветствие появляется рядом с персонажем.");

        Head("Вкладки раскрытой панели");
        var tabsRow = new PuzzleBoard(PuzzleBoard.Kind.Tabs, Puzzle.Parse(cfg.CustomTabs, Puzzle.TabsDefault), minOn: 1);
        cur.Children.Add(tabsRow);
        Note("Подсвеченная (первая) вкладка открывается при раскрытии. Хотя бы одна должна остаться.");

        Head("Главная — сверху вниз");
        var homeRow = new PuzzleBoard(PuzzleBoard.Kind.Home, Puzzle.Parse(cfg.CustomHome, Puzzle.HomeDefault));
        cur.Children.Add(homeRow);
        Note("Музыка растягивается на всё свободное место. Инструменты на панели всегда стоят колонкой справа, их место в этом столбике не важно.");

        Head("Управление — плитки");
        var tilesRow = new PuzzleBoard(PuzzleBoard.Kind.Tiles, Puzzle.Parse(cfg.CustomTiles, Puzzle.TilesDefault));
        cur.Children.Add(tilesRow);
        Note("Встают сеткой по четыре в ряд, в этом порядке.");

        Head("Управление — нижний ряд");
        var powerRow = new PuzzleBoard(PuzzleBoard.Kind.Power, Puzzle.Parse(cfg.CustomPower, Puzzle.PowerDefault));
        cur.Children.Add(powerRow);

        // ---------- внешний вид ----------
        Head("Внешний вид");
        Note("Пустое поле — как у выбранной выше основы. Цвет можно выбрать кружком или вписать сам, например #FF6A3D.");
        string accentStart = cfg.CustomAccent, bgStart = cfg.CustomBg, fontStart = cfg.CustomFont;
        int roundStart = cfg.CustomRound, opStart = cfg.CustomOpacity, clockStart = cfg.CustomClockSize; bool glowStart = cfg.CustomGlow;
        var accentBox = ColorPick("Цвет акцента", cfg.CustomAccent,
            new[] { "#8FA8FF", "#5B8CFF", "#3DD68C", "#FFC24B", "#FF8A3D", "#FF5A6E", "#C77DFF", "#FFFFFF" });
        var bgBox = ColorPick("Цвет фона панели", cfg.CustomBg,
            new[] { "#0A0A0B", "#1A1A1E", "#0E1626", "#1B1030", "#13201A", "#2A1A0E", "#3A0E14", "#26262B" });
        var roundBox = Txt("Скругление блоков (0–30; пусто — как у основы)", cfg.CustomRound < 0 ? "" : cfg.CustomRound.ToString(),
            v => { if (int.TryParse(v.Trim(), out var n) && n >= 0 && n <= 30) cfg.CustomRound = n; });
        Num("Непрозрачность фона, % (40–100)", cfg.CustomOpacity, 40, 100, v => cfg.CustomOpacity = (int)v);
        var clockBox = Txt("Размер времени на свёрнутой панели (12–24; пусто — как у основы)", cfg.CustomClockSize <= 0 ? "" : cfg.CustomClockSize.ToString(),
            v => { if (int.TryParse(v.Trim(), out var n) && n >= 12 && n <= 24) cfg.CustomClockSize = n; });
        Combo("Шрифт", new[] { ("Как у основы", ""), ("Segoe UI Variable", "Segoe UI Variable Text"), ("Segoe UI", "Segoe UI"), ("Bahnschrift", "Bahnschrift"), ("Consolas", "Consolas"), ("Georgia", "Georgia"), ("Comic Sans MS", "Comic Sans MS"), ("Ink Free", "Ink Free") }, () => cfg.CustomFont, v => cfg.CustomFont = v);
        Chk("Цветная подсветка снизу панели", cfg.CustomGlow, v => cfg.CustomGlow = v);
        commits.Add(() =>
        {
            cfg.CustomAccent = accentBox.Text.Trim(); cfg.CustomBg = bgBox.Text.Trim();
            if (roundBox.Text.Trim().Length == 0) cfg.CustomRound = -1;
            if (clockBox.Text.Trim().Length == 0) cfg.CustomClockSize = 0;
        });

        var resetPuzzle = new Button { Content = "Сбросить конструктор", Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left };
        cur.Children.Add(resetPuzzle);

        string miniStart = miniRow.Value, tabsStart = tabsRow.Value, homeStart = homeRow.Value, tilesStart = tilesRow.Value, powerStart = powerRow.Value;
        bool puzzleReset = false;
        resetPuzzle.Click += (_, _) =>
        {
            puzzleReset = true;
            Msg.Show("Конструктор вернётся к исходному виду после «Сохранить».", Branding.Name);
        };
        commits.Add(() =>
        {
            if (puzzleReset)
            {
                cfg.CustomMini = Puzzle.MiniDefault; cfg.CustomTabs = Puzzle.TabsDefault; cfg.CustomHome = Puzzle.HomeDefault;
                cfg.CustomTiles = Puzzle.TilesDefault; cfg.CustomPower = Puzzle.PowerDefault;
                cfg.CustomAccent = cfg.CustomBg = cfg.CustomFont = ""; cfg.CustomRound = -1; cfg.CustomOpacity = 100; cfg.CustomClockSize = 0; cfg.CustomGlow = false;
                return;
            }
            bool changed = miniRow.Value != miniStart || tabsRow.Value != tabsStart || homeRow.Value != homeStart
                || tilesRow.Value != tilesStart || powerRow.Value != powerStart || cfg.CustomBase != baseBefore
                || cfg.CustomAccent != accentStart || cfg.CustomBg != bgStart || cfg.CustomFont != fontStart
                || cfg.CustomRound != roundStart || cfg.CustomOpacity != opStart || cfg.CustomClockSize != clockStart || cfg.CustomGlow != glowStart;
            cfg.CustomMini = miniRow.Value; cfg.CustomTabs = tabsRow.Value; cfg.CustomHome = homeRow.Value;
            cfg.CustomTiles = tilesRow.Value; cfg.CustomPower = powerRow.Value;
            if (changed) cfg.UiProfile = "Custom";          // собрали своё — им и пользуемся
        });

        NewPage("Протоколы");
        Head("Протоколы");
        protoHost = cur;
        Note("Протокол — это набор действий, которые выполняются по одной горячей клавише (второе нажатие выполняет «закрытие»). Каждая строка — одно действие. Путь к программе можно вставить целиком, как есть, вместе с ключами.");
        Mono("экран расширить тихо   — включить второй монитор\nпауза 5   — подождать 5 секунд\n\"C:\\Путь\\app.exe\" --ключи   — запустить программу\nзакрой Fusion360   — закрыть программу по имени процесса\nзакрой окно YouTube   — закрыть окно по слову в заголовке\nэкран основной тихо   — вернуть один экран");
        var addProto = new Button { Content = "+ Добавить протокол", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        addProto.Click += (_, _) => AddProtoEditor(null);
        cur.Children.Add(addProto);
        foreach (var pr in cfg.Protocols.ToList()) AddProtoEditor(pr);
        commits.Add(() => cfg.Protocols = editors.Where(e => e.Name.Text.Trim().Length > 0).Select(e => new Protocol
        {
            Name = e.Name.Text.Trim(), Actions = Lines(e.Actions.Text), CloseActions = Lines(e.Close.Text),
            Hotkey = e.Hotkey(), Phrases = e.Src?.Phrases ?? new()
        }).ToList());

        NewPage("Игры");
        Head("Прицел для игр");
        Note("Крест или точка по центру экрана поверх игры. Клики проходят сквозь него. Включается плиткой «Прицел» на вкладке «Управление», из трея или горячей клавишей и висит, пока не выключите. Работает в режиме «окно» и «окно без рамки».");
        Chk("Показывать прицел", cfg.CrosshairEnabled, v => cfg.CrosshairEnabled = v);
        Combo("Вид", new[] { ("Крест", "Cross"), ("Точка", "Dot"), ("Круг", "Circle"), ("Крест с точкой", "CrossDot") }, () => cfg.CrosshairStyle, v => cfg.CrosshairStyle = v);
        Txt("Цвет (#RRGGBB)", cfg.CrosshairColor, v => { if (System.Text.RegularExpressions.Regex.IsMatch(v.Trim(), "^#[0-9A-Fa-f]{6}$")) cfg.CrosshairColor = v.Trim(); });
        Num("Длина линий, px", cfg.CrosshairSize, 2, 200, v => cfg.CrosshairSize = v);
        Num("Толщина, px", cfg.CrosshairThickness, 1, 10, v => cfg.CrosshairThickness = v);
        Num("Зазор в центре, px", cfg.CrosshairGap, 0, 100, v => cfg.CrosshairGap = v);
        Num("Непрозрачность (0.1–1)", cfg.CrosshairOpacity, 0.1, 1, v => cfg.CrosshairOpacity = v);
        Combo("Монитор прицела", scr, () => cfg.CrosshairMonitor.ToString(), v => cfg.CrosshairMonitor = int.Parse(v));

        Head("Откат: видео того, что уже было");
        Note("В фоне идёт запись экрана во временный буфер, хранятся только последние минуты. По горячей клавише они сохраняются в видеофайл. Всё происходит на вашем компьютере; буфер удаляется, когда откат выключен. Нужна бесплатная программа ffmpeg (приложение предложит установить её само). Звук пока не записывается. Включать и выключать откат удобнее всего плиткой «Откат» на вкладке «Управление».");
        Chk("Включить откат (запись экрана в фоне)", cfg.ReplayEnabled, v => cfg.ReplayEnabled = v);
        Num("Хранить последние, мин", cfg.ReplayKeepMinutes, 1, 30, v => cfg.ReplayKeepMinutes = (int)v);
        Num("Сохранять по клавише, мин", cfg.ReplayClipMinutes, 1, 30, v => cfg.ReplayClipMinutes = (int)v);
        Combo("Кадров в секунду", new[] { ("30", "30"), ("60", "60") }, () => cfg.ReplayFps.ToString(), v => cfg.ReplayFps = int.Parse(v));
        Num("Качество, Мбит/с", cfg.ReplayBitrate, 2, 80, v => cfg.ReplayBitrate = (int)v);
        Combo("Разрешение", new[] { ("Как на экране", "Native"), ("Не больше 1080p", "1080p") }, () => cfg.ReplayScale, v => cfg.ReplayScale = v);
        Combo("Кодировщик", new[] { ("Авто (видеокарта)", "auto"), ("NVIDIA", "nvenc"), ("AMD", "amf"), ("Intel", "qsv"), ("Процессор", "cpu") }, () => cfg.ReplayEncoder, v => cfg.ReplayEncoder = v);
        Combo("Способ захвата", new[] { ("Авто", "auto"), ("Быстрый (видеокарта)", "dda"), ("Совместимый (медленный)", "gdi") }, () => cfg.ReplayCapture, v => cfg.ReplayCapture = v);
        Note("Если видео похоже на слайд-шоу, значит работает совместимый захват: он успевает лишь ~10 кадров в секунду на большом экране. Тогда поставьте 30 к/с и «Не больше 1080p», а в уведомлении при включении отката будет написано, какой способ выбран.");
        Combo("Монитор записи", scr, () => cfg.ReplayMonitor.ToString(), v => cfg.ReplayMonitor = int.Parse(v));
        Txt("Папка для клипов (пусто = Видео\\DynamicIsland)", cfg.ReplayFolder, v => cfg.ReplayFolder = v.Trim());
        Combo("Звук в записи", new[] { ("Компьютер + микрофон", "Both"), ("Только звук компьютера", "System"), ("Только микрофон", "Mic"), ("Без звука", "Off") }, () => cfg.ReplayAudio, v => cfg.ReplayAudio = v);
        Combo("Как писать звук", new[] { ("Отдельно (рекомендуется)", "separate"), ("Вместе с видео", "single") }, () => cfg.ReplayAudioMode, v => cfg.ReplayAudioMode = v);
        Chk("Брать звук компьютера напрямую у звуковой карты («Стерео микшер» не нужен)", cfg.ReplayUseLoopback, v => cfg.ReplayUseLoopback = v);
        Txt("Устройство звука ПК (пусто = само)", cfg.ReplayAudioDevice, v => cfg.ReplayAudioDevice = v.Trim());
        Txt("Устройство микрофона (пусто = само)", cfg.ReplayMicDevice, v => cfg.ReplayMicDevice = v.Trim());
        Num("Громкость звука ПК (1 = как есть)", cfg.ReplaySystemVolume, 0.1, 4, v => cfg.ReplaySystemVolume = v);
        Num("Громкость микрофона (1 = как есть)", cfg.ReplayMicVolume, 0.1, 4, v => cfg.ReplayMicVolume = v);
        Num("Сдвинуть голос раньше, мс (если голос в откате опаздывает; 0 = не сдвигать)", cfg.ReplayMicLeadMs, 0, 1000, v => cfg.ReplayMicLeadMs = (int)v);
        Note("Это нужно, только если флажок «напрямую у звуковой карты» выключен: тогда звук компьютера идёт через «Стерео микшер». Если его нет в списке устройств записи, звука не будет: откройте окно ниже, вкладка «Запись», правая кнопка в пустом месте → «Показать отключённые устройства» → включить «Стерео микшер». Если такого устройства нет у вашей звуковой карты, поможет бесплатная VB‑Audio Virtual Cable.");
        Btn2("Устройства записи Windows", SystemActions.OpenRecordingDevices);
        Txt("Путь к ffmpeg.exe (пусто = найти сам)", cfg.FfmpegPath, v => cfg.FfmpegPath = v.Trim());
        var diag = new Button { Content = "Проверить запись (около 30 секунд)", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 2) };
        diag.Click += async (_, _) =>
        {
            diag.IsEnabled = false; diag.Content = "Идёт проверка, не трогайте компьютер…";
            try
            {
                foreach (var a in commits) a();
                cfg.Save();
                var path = await DiagnoseRequested!.Invoke();
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", path) { UseShellExecute = true });
            }
            catch (Exception ex) { Msg.Show("Проверка не удалась: " + ex.Message, Branding.Name); }
            diag.Content = "Проверить запись (около 30 секунд)"; diag.IsEnabled = true;
        };
        cur.Children.Add(diag);
        Note("Проверка сама покажет окно с движением и запишет четыре коротких пробы: как настроено, без звука, без уменьшения, и облегчённую. В отчёте будет видно, сколько НАСТОЯЩИХ кадров в секунду выходит в каждом режиме — то есть что именно тормозит.");

        NewPage("Авто");
        Head("Автокликер");
        Note("Кликает мышью с заданным интервалом, пока вы его не выключите: плиткой «Автокликер» на вкладке «Управление», клавишей ниже или командой «автокликер». Интервал 1000 мс = 1 клик в секунду.");
        Combo("Кнопка мыши", new[] { ("Левая", "Left"), ("Правая", "Right"), ("Средняя", "Middle") }, () => cfg.ClickerButton, v => cfg.ClickerButton = v);
        Combo("Тип клика", new[] { ("Одинарный", "single"), ("Двойной", "double") }, () => cfg.ClickerDouble ? "double" : "single", v => cfg.ClickerDouble = v == "double");
        Num("Интервал, мс", cfg.ClickerIntervalMs, 5, 60000, v => cfg.ClickerIntervalMs = (int)v);
        Num("Разброс, % (0 = точно)", cfg.ClickerJitter, 0, 90, v => cfg.ClickerJitter = (int)v);
        Num("Кликов (0 = без лимита)", cfg.ClickerMaxClicks, 0, 1000000, v => cfg.ClickerMaxClicks = (int)v);
        Combo("Куда кликать", new[] { ("Под курсором", "Cursor"), ("В точку X, Y", "Point") }, () => cfg.ClickerMode, v => cfg.ClickerMode = v);
        var clickX = Num("Точка X", cfg.ClickerX, -20000, 20000, v => cfg.ClickerX = (int)v);
        var clickY = Num("Точка Y", cfg.ClickerY, -20000, 20000, v => cfg.ClickerY = (int)v);
        var grab = new Button { Content = "Взять позицию курсора через 3 секунды", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 6) };
        grab.Click += async (_, _) =>
        {
            grab.IsEnabled = false;
            for (int i = 3; i > 0; i--) { grab.Content = $"Наведите курсор на нужное место… {i}"; await Task.Delay(1000); }
            var pos = Forms.Cursor.Position;
            clickX.Text = pos.X.ToString(); clickY.Text = pos.Y.ToString();
            grab.Content = "Взять позицию курсора через 3 секунды"; grab.IsEnabled = true;
        };
        cur.Children.Add(grab);
        HotkeyBox("Автокликер вкл / выкл", cfg.ClickerHotkey, v => cfg.ClickerHotkey = v);

        Head("Залипание клавиш");
        Note("До двух клавиш. Нажмите на поле «Клавиша» и нажмите нужную клавишу (например, W). Горячая клавиша рядом: первое нажатие зажимает клавишу, второе отпускает. Плитка «Залипание» на вкладке «Управление» зажимает или отпускает все сразу. Если игра запущена от имени администратора, приложение тоже нужно запускать от администратора.");
        var holdRows = new List<(Func<string> key, Func<string> hk)>();
        for (int i = 0; i < 2; i++)
        {
            var src = cfg.HoldKeys.ElementAtOrDefault(i);
            var (kr, kget) = MakeKeyBox($"Клавиша {i + 1}", src?.Key ?? "");
            var (hr, hget) = MakeHotkey("Горячая клавиша", src?.Hotkey ?? "", true);
            cur.Children.Add(kr); cur.Children.Add(hr);
            holdRows.Add((kget, hget));
        }
        commits.Add(() => cfg.HoldKeys = holdRows.Where(r => r.key().Length > 0).Select(r => new HoldKey { Key = r.key(), Hotkey = r.hk() }).ToList());

        Head("Клик в точку по клавише");
        pointHost = cur;
        Note("Назначьте клавишу — по нажатию программа щёлкнет левой кнопкой мыши в выбранном месте экрана. «Выбрать точку» затемнит экран: щёлкните в нужное место. Клавиша может быть любой, в том числе одиночной (F1–F24, Home, цифровой блок…); одиночная перестанет работать в других программах.");
        var addPoint = new Button { Content = "+ Добавить точку", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        addPoint.Click += (_, _) => AddPointEditor(null);
        cur.Children.Add(addPoint);
        foreach (var pc in cfg.PointClicks.ToList()) AddPointEditor(pc);
        commits.Add(() => cfg.PointClicks = pointEditors.Where(e => e.Picked).Select(e => new PointClick
        {
            Name = e.Name.Text.Trim(), Hotkey = e.Hotkey(), X = e.X, Y = e.Y, ReturnCursor = e.Return.IsChecked == true
        }).ToList());

        NewPage("Клавиши");
        Head("Горячие клавиши");
        Note("Нажмите на поле и введите сочетание (нужен Ctrl, Alt, Shift или Win; F1–F24 можно без них). Esc или Delete очищают. Клавиши протоколов задаются в самих протоколах. Действуют сразу после сохранения.");
        HotkeyBox("Быстрые команды", cfg.CommandHotkey, v => cfg.CommandHotkey = v);
        HotkeyBox("Снимок области", cfg.ScreenshotHotkey, v => cfg.ScreenshotHotkey = v);
        HotkeyBox("Прицел вкл / выкл", cfg.CrosshairHotkey, v => cfg.CrosshairHotkey = v);
        HotkeyBox("Сохранить откат (видео за последние минуты)", cfg.ReplayHotkey, v => cfg.ReplayHotkey = v);

        Head("Запуск программ по клавише");
        appHost = cur;
        Note("Назначьте любую клавишу на запуск программы: нажмите «+ Добавить программу», выберите файл («Обзор…» или вставьте путь вместе с ключами) и нажмите нужную клавишу в поле. Можно сочетание (Ctrl+Alt+S) или одну клавишу: Home, End, Insert, PageUp, PageDown, F1–F24, клавиши цифрового блока. Одиночная клавиша перестанет работать в других программах (например, Home в текстовых редакторах).");
        var addApp = new Button { Content = "+ Добавить программу", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        addApp.Click += (_, _) => AddAppEditor(null);
        cur.Children.Add(addApp);
        foreach (var ah in cfg.AppHotkeys.ToList()) AddAppEditor(ah);
        commits.Add(() => cfg.AppHotkeys = appEditors.Where(e => e.Command.Text.Trim().Length > 0)
            .Select(e => new AppHotkey { Name = e.Name.Text.Trim(), Command = e.Command.Text.Trim(), Hotkey = e.Hotkey(), CloseCommand = e.Close.Text.Trim(), Toggle = e.Toggle.IsChecked == true }).ToList());

        NewPage("Ещё");
        Head("Данные");
        Txt("Записей в буфере (максимум)", cfg.HistoryMax.ToString(), v => { if (int.TryParse(v, out var n) && n > 0) cfg.HistoryMax = n; });
        Txt("Хранить буфер, дней", cfg.HistoryDays.ToString(), v => { if (int.TryParse(v, out var n) && n > 0) cfg.HistoryDays = n; });
        Chk("Показывать прогресс загрузок браузера", cfg.DownloadsEnabled, v => cfg.DownloadsEnabled = v);
        Chk("Полоска нагрузки (ЦП, ГП, ОЗУ, сеть) на вкладке «Управление»", cfg.StatsEnabled, v => cfg.StatsEnabled = v);
        Chk("Шутка: ответ «Нет» на «Ты уважаешь пчёл?» выключает компьютер", cfg.BeeJokeShutdown, v => cfg.BeeJokeShutdown = v);

        Head("Автозамена текста");
        Note("Печатаешь сокращение — оно само меняется на длинную фразу, в любом окне. По строке на замену: сокращение = текст. Для переноса строки впишите \\n.");
        Mono("@@ = name@example.com\n;адр = ул. Примерная, 1");
        Chk("Включить автозамену", cfg.SnippetsEnabled, v => cfg.SnippetsEnabled = v);
        Memo("", cfg.SnippetsText, t => cfg.SnippetsText = t.Trim());
        Note("Пока автозамена включена, программа следит за нажатиями клавиш, чтобы заметить сокращение. Клавиши не перехватываются, в памяти держатся только последние несколько символов, на диск они не пишутся и никуда не отправляются. Выключите флажок — слежение прекращается сразу. В поля пароля лучше не печатать сокращения.");

        Head("Перенос настроек");
        Note("Один .zip с настройками, заметками и фото персонажа. История буфера и логи в файл не попадают.");
        var exportBtn = new Button { Content = "Сохранить настройки в файл…", Margin = new Thickness(0, 2, 8, 0), Padding = new Thickness(12, 6, 12, 6) };
        var importBtn = new Button { Content = "Восстановить из файла…", Margin = new Thickness(0, 2, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        exportBtn.Click += (_, _) =>
        {
            foreach (var a in commits) a();      // выгружаем то, что набрано сейчас
            cfg.Save();
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Архив настроек (*.zip)|*.zip", FileName = Backup.SuggestName() };
            if (dlg.ShowDialog(this) != true) return;
            try { Backup.Export(dlg.FileName); Msg.Show("Готово: " + dlg.FileName, Branding.Name); }
            catch (Exception ex) { Msg.Show("Не удалось сохранить: " + ex.Message, Branding.Name); }
        };
        importBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Архив настроек (*.zip)|*.zip" };
            if (dlg.ShowDialog(this) != true) return;
            if (Msg.Show("Текущие настройки будут заменены. Копии старых файлов останутся рядом с расширением .bak. Продолжить?",
                    Branding.Name, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            try
            {
                int n = Backup.Import(dlg.FileName);
                Msg.Show($"Восстановлено файлов: {n}. Закройте настройки и перезапустите программу, чтобы всё применилось.", Branding.Name);
            }
            catch (Exception ex) { Msg.Show("Не удалось восстановить: " + ex.Message, Branding.Name); }
        };
        var backupRow = new StackPanel { Orientation = Orientation.Horizontal };
        backupRow.Children.Add(exportBtn); backupRow.Children.Add(importBtn);
        cur.Children.Add(backupRow);
        Head("Поиск из строки команд");
        Txt("Название", cfg.SearchName, v => cfg.SearchName = v.Trim());
        Txt("Адрес (запрос в конец)", cfg.SearchUrl, v => cfg.SearchUrl = v.Trim());
        Head("Программы для строки команд и кнопок на главной");
        Note("По одной в строке: Имя | путь | другие названия через запятую.");
        Memo("", string.Join("\n", cfg.Commands.Select(x => $"{x.Name} | {x.Path} | {string.Join(", ", x.Aliases)}")), t => cfg.Commands = ParsePrograms(t, cfg.Commands));

        NewPage("Справка");
        Head("Версия");
        cur.Children.Add(new TextBlock
        {
            // Чтобы было видно, та ли это сборка: после распаковки нового архива нужен Setup.bat.
            Text = Branding.Name + " " + Branding.Version + " · " + L.T("Сборка от ") + BuildStamp(), Tag = "noloc",
            Foreground = (Brush)FindResource("TextBrush"), Opacity = 0.8, Margin = new Thickness(0, 0, 0, 8)
        });
        var links = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void Link(string text, string url)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) };
            b.Click += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { } };
            links.Children.Add(b);
        }
        if (!Branding.RepoUrl.Contains("YOUR-NAME"))
        {
            Link("Проверить обновления", Branding.RepoUrl.TrimEnd('/') + "/releases/latest");
            Link("Сообщить об ошибке", Branding.RepoUrl.TrimEnd('/') + "/issues");
        }
        if (Branding.DonateUrl.Length > 0) Link("❤ Поддержать автора", Branding.DonateUrl);
        if (links.Children.Count > 0) cur.Children.Add(links);
        Head("Этот компьютер");
        Mono(SysInfo.Details());

        Head("Коротко: что за что отвечает");
        cur.Children.Add(new TextBlock { Text = Help.Current, Tag = "noloc", TextWrapping = TextWrapping.Wrap, LineHeight = 20, Foreground = (Brush)FindResource("TextBrush") });

        var save = new Button { Style = (Style)FindResource("AccentButton"), Content = "Сохранить", Padding = new Thickness(24, 7, 24, 7), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 8, 14, 12) };
        save.Click += (_, _) =>
        {
            foreach (var a in commits) a();
            // Пчелиный профиль включается только после одного вопроса. Остальные — без вопросов.
            bool? bees = cfg.UiProfile == "Bee" && profileBefore != "Bee" ? Confirm.Answer("Ты уважаешь пчёл?") : true;
            if (bees != true)
            {
                cfg.UiProfile = profileBefore;
                // выключаем только на явное «Нет»; закрыли окно крестиком — просто профиль не включается
                if (bees == false && cfg.BeeJokeShutdown)
                {
                    // Тихо, без вопросов: настройки сохраняем и выключаем компьютер. Выключение обычное,
                    // не принудительное — программы с несохранённой работой Windows всё равно спросит.
                    cfg.Save();
                    try { SystemActions.Shutdown(); } catch { }
                    Close();
                    return;
                }
                if (bees == false) Msg.Show("Жаль. Пчелиный профиль остался выключен.", Branding.Name);
            }
            cfg.Save(); applied(); Close();
        };
        var root = new DockPanel();
        DockPanel.SetDock(tabBar, Dock.Top); DockPanel.SetDock(save, Dock.Bottom);
        root.Children.Add(tabBar); root.Children.Add(save); root.Children.Add(pageHost);
        Content = root;
    }

    void Memo(string label, string text, Action<string> set)
    {
        var tb = new TextBox { Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 90, FontFamily = new FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        commits.Add(() => set(tb.Text)); cur.Children.Add(tb);
    }

    static List<UserCommand> ParsePrograms(string t, List<UserCommand> old)
    {
        var res = new List<UserCommand>();
        foreach (var line in t.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0) continue;
            var prev = old.FirstOrDefault(o => o.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase));
            res.Add(new UserCommand { Name = parts[0], Path = parts[1], Args = prev?.Args, Process = prev?.Process, WindowTitle = prev?.WindowTitle, Hidden = prev?.Hidden ?? false, Aliases = parts.Length > 2 ? Split(parts[2]) : new() });
        }
        return res;
    }

    static List<Protocol> ParseProtocols(string t, List<Protocol> old)
    {
        var res = new List<Protocol>();
        foreach (var line in t.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length < 2 || parts[0].Length == 0) continue;
            res.Add(new Protocol { Name = parts[0], Actions = parts[1].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList(), Phrases = parts.Length > 2 ? Split(parts[2]) : new(), CloseActions = parts.Length > 3 ? parts[3].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList() : new(), Hotkey = old.FirstOrDefault(o => o.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase))?.Hotkey ?? "" });
        }
        return res;
    }

    static List<string> Split(string v) => v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
    void Head(string t)
    {
        cur = new StackPanel();
        p.Children.Add(new Border { Child = cur, Background = (Brush)FindResource("CardBrush"), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12) });
        cur.Children.Add(new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = (Brush)FindResource("AccentBrush"), Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
    }
    void Note(string t) => cur.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 6) });
    void Chk(string t, bool v, Action<bool> set)
    {
        var c = new CheckBox { Content = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap }, IsChecked = v, Margin = new Thickness(0, 5, 0, 5) };
        commits.Add(() => set(c.IsChecked == true)); cur.Children.Add(c);
    }
    /// Подпись слева от поля. Переносится по словам, а пояснение в скобках уходит второй
    /// строкой помельче: раньше длинные подписи просто обрезались о поле ввода.
    /// Ряд кружков-образцов + поле для своего цвета, всё в одну строку и по центру по высоте.
    /// Пустое поле — «как у основы» (кнопка ↺ справа его очищает).
    TextBox ColorPick(string label, string value, string[] swatches)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        row.Children.Add(FieldLabel(label));
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var preview = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 8, 0), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        var box = new TextBox
        {
            Text = value, Width = 92, Height = 30, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 12, 0),
            VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Код цвета, например #FF6A3D. Пусто — как у основы"
        };
        void Show()
        {
            try
            {
                preview.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(box.Text.Trim()));
                preview.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)); preview.ToolTip = null;
            }
            catch
            {
                preview.Background = Brushes.Transparent;
                preview.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)); preview.ToolTip = "как у основы";
            }
        }
        box.TextChanged += (_, _) => Show(); Show();
        line.Children.Add(preview); line.Children.Add(box);
        foreach (var hex in swatches)
        {
            var b = new Button
            {
                Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = hex,
                Template = RoundTemplate(), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)), VerticalAlignment = VerticalAlignment.Center
            };
            b.Click += (_, _) => box.Text = hex;
            line.Children.Add(b);
        }
        var clear = new Button
        {
            Width = 26, Height = 26, Margin = new Thickness(6, 0, 0, 0), Template = RoundTemplate(), Cursor = System.Windows.Input.Cursors.Hand,
            Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), ToolTip = "Как у основы", VerticalAlignment = VerticalAlignment.Center,
            Content = new TextBlock { Text = "\uE72C", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Foreground = Brushes.White }
        };
        clear.Click += (_, _) => box.Text = "";
        line.Children.Add(clear);
        row.Children.Add(line);
        cur.Children.Add(row);
        return box;
    }

    /// Круглая кнопка: фон из Background, содержимое по центру.
    static ControlTemplate RoundTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var e = new FrameworkElementFactory(typeof(Border));
        e.SetValue(Border.CornerRadiusProperty, new CornerRadius(13));
        e.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        e.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)));
        e.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        e.AppendChild(cp);
        t.VisualTree = e;
        return t;
    }

    static UIElement FieldLabel(string label)
    {
        string main = label, hint = "";
        int i = label.IndexOf(" (", StringComparison.Ordinal);
        if (i > 0 && label.EndsWith(")")) { main = label[..i]; hint = label[(i + 2)..^1]; }
        var sp = new StackPanel { Width = 200, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = main, TextWrapping = TextWrapping.Wrap });
        if (hint.Length > 0)
            sp.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.55, Margin = new Thickness(0, 1, 0, 0) });
        return sp;
    }
    TextBox Txt(string label, string v, Action<string> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        row.Children.Add(FieldLabel(label));
        var tb = new TextBox { Text = v, Padding = new Thickness(4) }; row.Children.Add(tb);
        commits.Add(() => set(tb.Text)); cur.Children.Add(row);
        return tb;
    }
    ComboBox Combo(string label, (string label, string key)[] opts, Func<string> get, Action<string> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        row.Children.Add(FieldLabel(label));
        var cb = new ComboBox(); foreach (var o in opts) cb.Items.Add(new ComboBoxItem { Content = o.label, Tag = o.key });
        cb.SelectedItem = cb.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == get()) ?? cb.Items[0];
        row.Children.Add(cb);
        commits.Add(() => { if (cb.SelectedItem is ComboBoxItem i) set((string)i.Tag); }); cur.Children.Add(row);
        return cb;
    }
    class PointEditor
    {
        public TextBox Name = new(); public CheckBox Return = new(); public Func<string> Hotkey = () => "";
        public int X, Y; public bool Picked;
    }
    readonly List<PointEditor> pointEditors = new();
    StackPanel? pointHost;

    void AddPointEditor(PointClick? src)
    {
        var ed = new PointEditor { X = src?.X ?? 0, Y = src?.Y ?? 0, Picked = src != null };
        ed.Name.Text = src?.Name ?? "";
        var card = new StackPanel();
        var holder = new Border { Background = (Brush)FindResource("SurfaceBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 12), Margin = new Thickness(0, 8, 0, 4), Child = card };
        card.Children.Add(Cap("Название (для себя)")); card.Children.Add(ed.Name);

        var posRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var pick = new Button { Content = "Выбрать точку…", Padding = new Thickness(12, 6, 12, 6) };
        var test = new Button { Content = "Проверить", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0), IsEnabled = ed.Picked };
        DockPanel.SetDock(test, Dock.Right); DockPanel.SetDock(pick, Dock.Right);
        var posText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas") };
        void ShowPos() => posText.Text = ed.Picked ? $"Точка: X {ed.X}, Y {ed.Y}" : "Точка ещё не выбрана";
        ShowPos();
        pick.Click += (_, _) =>
        {
            var was = WindowState; WindowState = WindowState.Minimized;      // окно настроек не должно закрывать экран
            System.Drawing.Point? p;
            try { p = PointClicker.Pick(); } finally { WindowState = was; Activate(); }
            if (p == null) return;
            ed.X = p.Value.X; ed.Y = p.Value.Y; ed.Picked = true; test.IsEnabled = true; ShowPos();
        };
        test.Click += async (_, _) =>
        {
            test.IsEnabled = false;
            for (int i = 3; i > 0; i--) { test.Content = $"Клик через {i}…"; await Task.Delay(1000); }
            PointClicker.Click(new PointClick { X = ed.X, Y = ed.Y, ReturnCursor = ed.Return.IsChecked == true });
            test.Content = "Проверить"; test.IsEnabled = true;
        };
        posRow.Children.Add(test); posRow.Children.Add(pick); posRow.Children.Add(posText);
        card.Children.Add(posRow);

        ed.Return.Content = "После клика вернуть курсор на место"; ed.Return.IsChecked = src?.ReturnCursor ?? true; ed.Return.Margin = new Thickness(0, 10, 0, 0);
        card.Children.Add(ed.Return);
        var (row, get) = MakeHotkey("Клавиша", src?.Hotkey ?? "", true);
        ed.Hotkey = get; card.Children.Add(row);
        var del = new Button { Content = "Удалить", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        del.Click += (_, _) => { pointEditors.Remove(ed); pointHost!.Children.Remove(holder); };
        card.Children.Add(del);
        pointEditors.Add(ed);
        pointHost!.Children.Insert(pointHost.Children.Count - 1, holder);
    }

    class AppEditor { public TextBox Name = new(), Command = new(), Close = new(); public CheckBox Toggle = new(); public Func<string> Hotkey = () => ""; }
    readonly List<AppEditor> appEditors = new();
    StackPanel? appHost;

    void AddAppEditor(AppHotkey? src)
    {
        var ed = new AppEditor();
        ed.Name.Text = src?.Name ?? ""; ed.Command.Text = src?.Command ?? "";
        var card = new StackPanel();
        var holder = new Border { Background = (Brush)FindResource("SurfaceBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 12), Margin = new Thickness(0, 8, 0, 4), Child = card };
        card.Children.Add(Cap("Название (для себя)")); card.Children.Add(ed.Name);
        card.Children.Add(Cap("Программа (путь, можно вместе с ключами)"));
        var pathRow = new DockPanel();
        var browse = new Button { Content = "Обзор…", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        DockPanel.SetDock(browse, Dock.Right);
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Программы и ярлыки|*.exe;*.lnk;*.bat;*.cmd|Все файлы|*.*" };
            if (dlg.ShowDialog() == true)
            {
                ed.Command.Text = dlg.FileName;
                if (ed.Name.Text.Length == 0) ed.Name.Text = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
            }
        };
        pathRow.Children.Add(browse); pathRow.Children.Add(ed.Command); card.Children.Add(pathRow);
        ed.Toggle.Content = "Повторное нажатие закрывает программу"; ed.Toggle.IsChecked = src?.Toggle ?? true; ed.Toggle.Margin = new Thickness(0, 10, 0, 0);
        ed.Close.Text = src?.CloseCommand ?? "";
        card.Children.Add(ed.Toggle);
        card.Children.Add(Cap("Как закрывать (необязательно). Пусто — закрыть окно программы. Для Steam: путь\\steam.exe -shutdown. Для окна: закрой окно Название"));
        card.Children.Add(ed.Close);
        var (row, get) = MakeHotkey("Клавиша запуска", src?.Hotkey ?? "", true);
        ed.Hotkey = get; card.Children.Add(row);
        var del = new Button { Content = "Удалить", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        del.Click += (_, _) => { appEditors.Remove(ed); appHost!.Children.Remove(holder); };
        card.Children.Add(del);
        appEditors.Add(ed);
        appHost!.Children.Insert(appHost.Children.Count - 1, holder);
    }

    static List<string> Lines(string t) => t.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    class ProtoEditor
    {
        public Protocol? Src;
        public TextBox Name = new(), Actions = new(), Close = new();
        public Func<string> Hotkey = () => "";
    }
    readonly List<ProtoEditor> editors = new();
    StackPanel? protoHost;

    TextBlock Cap(string t) => new() { Text = t, Margin = new Thickness(0, 8, 0, 3), Foreground = (Brush)FindResource("DimBrush"), FontSize = 12, TextWrapping = TextWrapping.Wrap };

    TextBox Multi(string text) => new()
    {
        Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 70, FontFamily = new FontFamily("Consolas"),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    void AddProtoEditor(Protocol? src)
    {
        var ed = new ProtoEditor { Src = src };
        ed.Name.Text = src?.Name ?? "Новый протокол";
        ed.Actions = Multi(string.Join("\n", src?.Actions ?? new List<string>()));
        ed.Close = Multi(string.Join("\n", src?.CloseActions ?? new List<string>()));
        var card = new StackPanel();
        var holder = new Border { Background = (Brush)FindResource("SurfaceBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 12), Margin = new Thickness(0, 8, 0, 4), Child = card };
        card.Children.Add(Cap("Название")); card.Children.Add(ed.Name);
        card.Children.Add(Cap("Действия при запуске (по одному в строке)")); card.Children.Add(ed.Actions);
        card.Children.Add(Cap("Действия при закрытии")); card.Children.Add(ed.Close);
        var (row, get) = MakeHotkey("Горячая клавиша (запуск / закрытие)", src?.Hotkey ?? "");
        ed.Hotkey = get; card.Children.Add(row);
        var del = new Button { Content = "Удалить протокол", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        del.Click += (_, _) => { editors.Remove(ed); protoHost!.Children.Remove(holder); };
        card.Children.Add(del);
        editors.Add(ed);
        protoHost!.Children.Insert(protoHost.Children.Count - 1, holder);
    }

    TextBox Num(string label, double value, double min, double max, Action<double> set) =>
        Txt(label, value.ToString(CultureInfo.InvariantCulture), v =>
        {
            if (double.TryParse(v.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= min && d <= max) set(d);
        });

    (DockPanel row, Func<string> get) MakeHotkey(string label, string value, bool allowBare = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 3) };
        row.Children.Add(new TextBlock { Text = label, Width = 250, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var clear = new Button { Content = "Очистить", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 6, 10, 6) };
        DockPanel.SetDock(clear, Dock.Right);
        var tb = new TextBox { Text = value, IsReadOnly = true, Cursor = Cursors.Hand, Padding = new Thickness(10, 7, 10, 7), ToolTip = "Нажмите сюда и введите сочетание клавиш" };
        string current = value;
        tb.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
            if (key is Key.Escape or Key.Delete or Key.Back) { current = ""; tb.Text = ""; return; }
            var mods = Keyboard.Modifiers;
            bool fkey = key >= Key.F1 && key <= Key.F24;
            bool bareOk = allowBare && (key is Key.Home or Key.End or Key.Insert or Key.PageUp or Key.Next or Key.Pause or Key.Scroll or Key.Apps or Key.PrintScreen or (>= Key.NumPad0 and <= Key.Divide));
            if (mods == ModifierKeys.None && !fkey && !bareOk) return;
            var parts = new List<string>();
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(key.ToString());
            current = string.Join("+", parts); tb.Text = current;
        };
        clear.Click += (_, _) => { current = ""; tb.Text = ""; };
        row.Children.Add(clear); row.Children.Add(tb);
        return (row, () => current);
    }

    /// Поле для выбора одной клавиши (любой, в том числе буквы и Shift).
    (DockPanel row, Func<string> get) MakeKeyBox(string label, string value)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 3) };
        row.Children.Add(new TextBlock { Text = label, Width = 250, VerticalAlignment = VerticalAlignment.Center });
        var clear = new Button { Content = "Очистить", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 6, 10, 6) };
        DockPanel.SetDock(clear, Dock.Right);
        var tb = new TextBox { Text = value, IsReadOnly = true, Cursor = Cursors.Hand, Padding = new Thickness(10, 7, 10, 7), ToolTip = "Нажмите сюда и нажмите клавишу" };
        string current = value;
        tb.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.None or Key.ImeProcessed) return;
            if (key is Key.Escape or Key.Delete or Key.Back) { current = ""; tb.Text = ""; return; }
            current = key.ToString(); tb.Text = current;
        };
        clear.Click += (_, _) => { current = ""; tb.Text = ""; };
        row.Children.Add(clear); row.Children.Add(tb);
        return (row, () => current);
    }

    void HotkeyBox(string label, string value, Action<string> set)
    {
        var (row, get) = MakeHotkey(label, value);
        commits.Add(() => set(get()));
        cur.Children.Add(row);
    }

    void Btn2(string t, Action act)
    {
        var b = new Button { Content = t, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 3, 0, 3), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => act(); cur.Children.Add(b);
    }

    void Btn(string t, string uri)
    {
        var b = new Button { Content = t, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 3, 0, 3), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => SystemActions.OpenSettings(uri); cur.Children.Add(b);
    }

    /// Живой индикатор: видно, слышит ли приложение звук и откуда берёт уровень.
    /// Без него «не работает» неотличимо от «звука нет».
    void LevelMeter()
    {
        var lvl = new AudioLevel();
        var bar = new Border { Height = 8, Width = 0, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromRgb(0x8F, 0xA8, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left };
        var track = new Border { Height = 8, Width = 240, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left, Child = bar };
        var cap = new TextBlock { Text = "Сейчас слышно: —", Foreground = Brushes.White, Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 6, 0, 2) };
        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        box.Children.Add(cap); box.Children.Add(track);
        cur.Children.Add(box);

        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        t.Tick += (_, _) =>
        {
            float v = 0;
            try { v = lvl.Peak(); } catch { }
            bar.Width = Math.Min(240, 240 * Math.Sqrt(Math.Min(1f, v)));
            cap.Text = v > 0.004f
                ? $"Сейчас слышно: {Math.Round(Math.Sqrt(v) * 100)}% · источник: {lvl.Source}"
                : $"Сейчас слышно: тишина · источник: {lvl.Source}";
        };
        t.Start();
        Closed += (_, _) => { t.Stop(); try { lvl.Dispose(); } catch { } };
    }


    /// Дата сборки исполняемого файла — по ней видно, запущена новая версия или старая.
    static string BuildStamp()
    {
        try
        {
            var path = System.Reflection.Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return "неизвестно";
            return System.IO.File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm");
        }
        catch { return "неизвестно"; }
    }

}
