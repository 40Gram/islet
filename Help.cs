namespace DynamicIsland;

/// Короткая справка (вкладка «Справка» в настройках и файл Инструкция.txt).
public static class Help
{
    /// Справка на языке интерфейса.
    public static string Current => L.En ? En : Text;

    public const string Text = @"ISLET: КОРОТКО

ОСНОВЫ
• Островок висит у верхнего края экрана. Наведите курсор: он раскроется. Клик мимо раскрытого островка закрывает его сразу.
• Значок в трее (у часов): настройки, быстрые команды, снимок области, прицел, выход. Двойной щелчок по значку открывает настройки.
• Оформление: Настройки → Основное → «Профиль оформления»: «Классический», «Новый» (крупные скругления, широкие «ушки», подсветка цветом темы снизу), «Минимализм» (по умолчанию; только самое нужное: чёрный фон и синий акцент; в раскрытом виде — Главная с музыкой и громкостью, Буфер, Заметки с напоминаниями и таймером и Управление с полоской нагрузки; спрятаны вкладки «Текст» и «Погода», инструменты и ярлыки на главной, приветствие и подсветка — всё возвращается сменой профиля) или «Янтарный» (чёрные блоки на янтарном фоне). Рядом — «Тема» для цвета. Персонажи: Художник, Моё фото, Глазки, Котик.
• Приветствие: при запуске рядом с персонажем на несколько секунд появляется «Привет». Текст, длительность и само приветствие — Настройки → Основное.
• Настройки: значок в трее, кнопка ⚙ в шапке островка или команда «настройки». «Сохранить» применяет всё сразу.
• Запуск вместе с Windows: Настройки → Основное → «Запускать вместе с Windows».

ВКЛАДКИ ОСТРОВКА
• Главная: плеер (обложка, прогресс, ⏮ ⏯ ⏭), громкость, инструменты: Область (снимок в буфер), Весь экран, Текст с экрана (распознавание), Пипетка (цвет в буфер), Чистый текст, Команда. Ниже быстрые запуски: «+» добавляет программу, правая кнопка по значку убирает её.
• Буфер: история копирований — текст, файлы и картинки (включая снимки экрана, у них видно миниатюру). Клик копирует обратно, 💾 сохраняет картинку в файл, 📌 закрепляет, ✕ удаляет, сверху поиск, корзина очищает всё.
• Текст: правка текста одной кнопкой (регистр, раскладка, транслит, JSON, Base64…). Результат сразу в буфере.
• Заметки: вкладки заметок, таймер (пресеты 5/10/15/25/45 мин и «Своё время»), напоминания: напишите «позвонить маме завтра в 9» и Enter. Когда время придёт, сверху появится карточка поверх всего (в том числе поверх игры): Enter закрывает, Пробел откладывает на 10 минут; игре нажатия не мешают.
• Погода: сейчас, по часам, на 7 дней. Город: Настройки → Основное.
• Управление: сверху характеристики компьютера (процессор, видеокарта, объём памяти — наведите курсор, покажет подробности) и тонкая полоска нагрузки (ЦП, ГП, ОЗУ, сеть; выключается в Настройки → Ещё), ниже плитки Wi‑Fi, Bluetooth, Тёмная тема, VPN (откроет настройки Windows), Прицел, Откат, Автокликер, Залипание. Внизу: Блокировка, Сон, Перезагрузка, Выключение. Громкость: кнопка 🎚 рядом с ползунком открывает громкость отдельных программ.

СЛУЧАЙНОЕ РАСКРЫТИЕ
Панель раскрывается, только если курсор спокойно постоит на ней (по умолчанию 0,2 с). Если провести курсор мимо — к вкладкам браузера, к раскладке окон — она не откроется. Если над ней зажата кнопка мыши (тащите окно или вкладку), она не откроется, пока курсор не уйдёт и не вернётся. Клик по свёрнутой панели раскрывает её сразу. Настройки → Основное: «Раскрывать панель» (наведением или только кликом) и задержка наведения.

СКРИНШОТЫ
Когда открыто выделение области (Win+Shift+S, «Ножницы», ShareX, Lightshot, Greenshot и подобные, а также своё выделение области программы), панель уходит под него: на снимке она есть, но рамку тянуть и кнопки сверху нажимать не мешает и сама не раскрывается.

СВОЙ ПРОФИЛЬ (Настройки → Конструктор)
Панель собирается как пазл. Три ряда кусочков: свёрнутая панель (персонаж, время, дата, погода, полоски музыки, обложка), вкладки и блоки главной (время и дата, музыка, громкость, ярлыки, инструменты). Тащите кусочек мышью — меняется порядок; клик — выключить или включить (выключенный зачёркнут). Сверху выбирается, чьи цвета и форму взять: минимализм, новый, янтарный или классический. После «Сохранить» включается профиль «Свой»; вернуться можно в Основное → «Профиль оформления». Там же собираются плитки «Управления» и нижний ряд кнопок, а в разделе «Внешний вид» меняются цвет акцента и фона (кружки-образцы или свой код цвета), скругление блоков, прозрачность фона, размер времени, шрифт и подсветка снизу. «Сбросить конструктор» возвращает исходный набор и внешний вид.

ПЕРЕДВИНУТЬ ПАНЕЛЬ
Зажмите левой кнопкой пустое место на панели и ведите влево или вправо — она поедет вдоль верхнего края, положение запомнится. Посередине шапки главной — заряд беспроводной мыши, клавиатуры, геймпада и наушников (Logitech, DualSense/DualShock, Xbox, MCHOSE, любые Bluetooth-устройства и донглы со стандартным полем заряда); выключается в Настройках → Основное. Довели курсор до другого монитора — панель переедет туда. Возле середины экрана панель сама «прилипает» к центру. Двойной клик по пустому месту (или Настройки → Основное → «Вернуть панель в центр») — обратно в центр.

КЛИК В ТОЧКУ ПО КЛАВИШЕ (Настройки → Авто)
«+ Добавить точку» → «Выбрать точку…» (экран затемнится, щёлкните в нужное место) → задайте клавишу → «Сохранить». По нажатию клавиши программа щёлкнет левой кнопкой мыши в этой точке и (по желанию) вернёт курсор назад. «Проверить» щёлкает через 3 секунды. Если игра запущена от администратора, программу тоже нужно запускать от администратора.

ЗАКРЫТЬ ПРОГРАММУ
Маленький крестик справа в шапке раскрытой панели (рядом с шестерёнкой) — спросит подтверждение. То же самое есть в меню значка в трее → «Выход». Вернуть программу: ярлык «Islet» на рабочем столе или Islet.exe.

ГОРЯЧИЕ КЛАВИШИ (по умолчанию; меняются в Настройки → Клавиши)
Ctrl+Alt+Пробел быстрые команды · Ctrl+Alt+S снимок области · Ctrl+Alt+X прицел · Ctrl+Alt+R сохранить откат · Ctrl+Alt+K автокликер вкл/выкл · клавиши залипания, кликов в точку, протоколов и запуска программ задаёте сами.
Как назначить: нажмите на поле, затем нужное сочетание. Esc или Delete в поле очищают его.

БЫСТРЫЕ КОМАНДЫ (Ctrl+Alt+Пробел)
таймер 10 · напомни позвонить завтра в 9 · громкость 50 · скриншот · прицел · откат · автокликер · залипание · добавить Имя · закрой Имя · настройки · 12*34 (калькулятор). Любой другой текст ищется в браузере.

ПРОТОКОЛЫ (Настройки → Протоколы)
Набор действий по одной клавише: «+ Добавить протокол», действия по одному в строке, повторное нажатие выполняет «закрытие». Действия: экран расширить тихо · экран основной тихо · пауза 5 · открой Имя · закрой Имя · закрой окно Слово · путь к программе как есть (""C:\Путь\app.exe"" --ключи).

ЗАПУСК ПО КЛАВИШЕ (Настройки → Клавиши, раздел «Запуск программ»)
«+ Добавить программу» → путь («Обзор…») → клавиша. Можно одну клавишу (Home, End, Insert, F1–F24…): в других программах она тогда не работает. Повторное нажатие закрывает программу. Для Steam в поле «Как закрывать» укажите: ""C:\Program Files (x86)\Steam\steam.exe"" -shutdown

ИГРЫ (Настройки → Игры)
• Прицел: вид, цвет, размер. Работает в играх в режиме «окно» и «окно без рамки». Вкл/выкл: плитка, трей, Ctrl+Alt+X.
• Откат: запись экрана в фоне, хранятся последние минуты. Ctrl+Alt+R сохраняет клип в «Видео\DynamicIsland». Нужен ffmpeg (приложение предложит установить сам). Записывается без выгрузки кадров из видеокарты, поэтому 1440p60 тянет. Если видео как слайд-шоу — Настройки → Игры → «Проверить запись»: покажет настоящую частоту кадров и причину. При включении в уведомлении написано, какой способ захвата выбран: «быстрый» — всё гладко; «совместимый» — будет слайд-шоу, тогда поставьте 30 к/с и «Не больше 1080p». Звук: по умолчанию пишутся сразу звук компьютера и микрофон в одну дорожку, отдельным процессом (иначе звуковой вход тормозит захват экрана). Звук компьютера берётся напрямую у звуковой карты, «Стерео микшер» для этого не нужен. Чего не хватает, приложение скажет в уведомлении; громкость каждого источника настраивается отдельно.

АВТОЗАМЕНА И ПЕРЕНОС НАСТРОЕК (Настройки → Ещё)
• Автозамена текста: по строке на замену — «сокращение = текст», например «@@ = name@example.com». Печатаете сокращение в любом окне — оно само меняется на фразу. Для переноса строки впишите \n. По умолчанию выключена. Пока включена, приложение следит за нажатиями клавиш, чтобы заметить сокращение: клавиши не перехватываются, в памяти держатся только последние несколько символов, на диск они не пишутся и никуда не отправляются. Выключите флажок — слежение прекращается сразу. В поля пароля сокращения лучше не печатать.
• Перенос настроек: «Сохранить настройки в файл…» складывает настройки, заметки и фото персонажа в один .zip; «Восстановить из файла…» возвращает их на другом компьютере (старые файлы остаются рядом с расширением .bak, после восстановления нужен перезапуск). История буфера и логи в архив не попадают.

АВТО (Настройки → Авто)
• Автокликер: кнопка мыши, интервал (мс), разброс %, число кликов (0 = пока не выключите), клик под курсором или в точке X, Y. Вкл/выкл: плитка «Автокликер» или Ctrl+Alt+K.
• Залипание клавиш: до двух клавиш, у каждой своя горячая клавиша. Первое нажатие зажимает клавишу, второе отпускает. Плитка «Залипание» зажимает/отпускает все сразу. При выходе из приложения клавиши отпускаются.

ФАЙЛЫ И ПРИВАТНОСТЬ
Всё хранится на компьютере: %AppData%\DynamicIsland (настройки, история буфера, заметки). Откат пишет временные файлы в %LocalAppData%\DynamicIsland и удаляет их при выключении. Погода запрашивается с open-meteo.com (город и координаты).

УСТАНОВКА И ОБНОВЛЕНИЕ
Скачайте Islet.exe со страницы релизов на GitHub и запустите — устанавливать ничего не нужно, .NET уже внутри. При первом запуске появится ярлык на рабочем столе. Windows может показать «Система Windows защитила ваш компьютер» — это из-за того, что у программы нет платной цифровой подписи: «Подробнее» → «Выполнить в любом случае».
• Обновление: закройте программу (крестик в шапке или трей → «Выход») и замените Islet.exe новым. Настройки сохранятся. Версия: Настройки → Справка.
• Удаление: выключите «Запускать вместе с Windows», закройте программу и удалите Islet.exe и ярлык. Настройки лежат в %AppData%\DynamicIsland — эту папку тоже можно удалить.
";

    public const string En = @"ISLET: QUICK GUIDE

BASICS
• The island sits at the top edge of the screen. Hover over it and it opens. A click outside the open island closes it at once.
• Tray icon (by the clock): settings, quick commands, area screenshot, crosshair, exit. Double-click the icon to open settings.
• Look: Settings → General → “Look profile”: “Minimal” (default; just the essentials: black background, blue accent; Home with music and volume, Clipboard, Notes with reminders and timer, Controls with the load strip), “Modern” (big roundings, wide “ears”, coloured glow at the bottom), “Classic”, “Amber” (black blocks on amber) or “Custom” (build it yourself in Settings → Builder). “Theme” sets the colour. Characters: Artist, My photo, Eyes, Cat.
• Greeting: at startup “Hi” appears next to the character for a few seconds. Text, duration and the greeting itself: Settings → General.
• Settings: tray icon, the ⚙ button in the island header, or the command «настройки». “Save” applies everything at once.
• Start with Windows: Settings → General → “Start with Windows”.
• Language: Settings → General → “Language”.

ISLAND TABS
• Home: player (cover, progress, ⏮ ⏯ ⏭), volume, tools: Area (screenshot to clipboard), Full screen, Text from the screen (OCR), Colour picker, Plain text, Command. Below are quick launches: “+” adds a program, right-click an icon to remove it.
• Clipboard: copy history — text, files and images (screenshots included, with thumbnails). Click copies it back, 💾 saves an image to a file, 📌 pins, ✕ deletes; search on top, the bin clears everything.
• Text: one-click text edits (case, keyboard layout, translit, JSON, Base64…). The result goes straight to the clipboard.
• Notes: note tabs, a timer (5/10/15/25/45 min presets and “Custom time”) and reminders: type what and when and press Enter. When it's time, a card appears on top of everything (games too): Enter closes it, Space snoozes 10 minutes; the game doesn't receive these keys.
• Weather: now, hourly and 7 days. City: Settings → General.
• Controls: PC specs on top (CPU, graphics, RAM — hover for details) and a thin load strip (CPU, GPU, RAM, network; turn it off in Settings → More), then tiles: Wi-Fi, Bluetooth, Dark theme, VPN (opens Windows settings), Crosshair, Replay, Auto-clicker, Key hold. At the bottom: Lock, Sleep, Restart, Shut down. Volume: the 🎚 button next to the slider opens per-app volume.

ACCIDENTAL OPENING
The panel opens only if the cursor rests on it (0.2 s by default). Sweeping the cursor past it — to browser tabs or the window snap layouts — doesn't open it. If a mouse button is held over it (dragging a window or a tab), it won't open until the cursor leaves and comes back. Clicking the collapsed panel opens it at once. Settings → General: “Open the panel” (hover or click only) and the hover delay.

SCREENSHOTS
While an area selection is open (Win+Shift+S, Snipping Tool, ShareX, Lightshot, Greenshot and similar, and the app's own area selection), the panel goes under it: it's on the screenshot but doesn't get in the way of the frame and the buttons, and doesn't open by itself.

CUSTOM PROFILE (Settings → Builder)
Build the panel like a puzzle: collapsed panel (character, time, date, weather, music bars, cover), tabs, Home blocks (time and date, music, volume, shortcuts, tools), Controls tiles and the bottom row. Drag a piece to reorder; drag it into “Spare” or click it to hide. Choose whose colours and shape to use, and in “Appearance” set accent and background colour, block rounding, background opacity, time size, font and the bottom glow. After “Save” the “Custom” profile turns on. “Reset the builder” restores the defaults.

MOVE THE PANEL
Hold the left button on an empty spot of the panel and drag left or right — it slides along the top edge and remembers the spot. The middle of the Home header shows the battery of your wireless mouse, keyboard, gamepad and headphones (Logitech, DualSense/DualShock, Xbox, MCHOSE, any Bluetooth device and dongles with the standard HID battery field); turn it off in Settings → General. Drag onto another monitor and it moves there. Near the middle it snaps to the centre. Double-click an empty spot (or Settings → General → “Move the panel back to the centre”) to centre it.

CLICK A POINT BY KEY (Settings → Auto)
“+ Add a point” → “Pick a point…” (the screen dims, click the spot) → set a key → “Save”. Pressing the key left-clicks that spot and (optionally) returns the cursor. “Test” clicks after 3 seconds. If a game runs as administrator, run Islet as administrator too.

CLOSE THE PROGRAM
The small cross on the right of the open panel header (next to the gear) — it asks for confirmation. Also tray icon → “Exit”. Bring it back: the “Islet” desktop shortcut or Islet.exe.

HOTKEYS (defaults; change them in Settings → Keys)
Ctrl+Alt+Space quick commands · Ctrl+Alt+S area screenshot · Ctrl+Alt+X crosshair · Ctrl+Alt+R save replay · Ctrl+Alt+K auto-clicker on/off · keys for key hold, point clicks, protocols and program launches are up to you.
To assign: click the field, then press the combination. Esc or Delete in the field clears it.

QUICK COMMANDS (Ctrl+Alt+Space)
The command bar understands Russian commands for now: таймер 10 (timer) · напомни 18:30 текст (remind) · громкость 50 (volume) · скриншот · прицел · откат · автокликер · добавить Name · закрой Name · настройки · 12*34 (calculator). Any other text is searched in the browser.

PROTOCOLS (Settings → Protocols)
A set of actions on one key: “+ Add a protocol”, one action per line; pressing again runs the closing actions. Actions: экран расширить тихо (extend to the 2nd screen) · экран основной тихо (one screen) · пауза 5 (wait 5 s) · открой Name · закрой Name · закрой окно Word · a program path as is (""C:\Path\app.exe"" --args).

LAUNCH BY KEY (Settings → Keys, “Launch programs by key”)
“+ Add a program” → path (“Browse…”) → key. A single key works (Home, End, Insert, F1–F24…), but then it stops working in other programs. Pressing again closes the program. For Steam put this into “How to close”: ""C:\Program Files (x86)\Steam\steam.exe"" -shutdown

GAMES (Settings → Games)
• Crosshair: style, colour, size. Works in “windowed” and “borderless” games. On/off: tile, tray, Ctrl+Alt+X.
• Replay: background screen recording that keeps the last minutes. Ctrl+Alt+R saves a clip to “Videos\DynamicIsland”. Needs ffmpeg (the app offers to install it). Frames aren't copied out of the graphics card, so 1440p60 is fine. If the video looks like a slideshow — Settings → Games → “Test the recording”: it shows the real frame rate and the cause. Sound: PC sound and the microphone together by default, in a separate process; PC sound is taken straight from the sound card, no Stereo Mix needed. Each source has its own volume.

TEXT EXPANSION AND MOVING SETTINGS (Settings → More)
• Text expansion: one replacement per line — “abbreviation = text”, e.g. “@@ = name@example.com”. Type the abbreviation in any window and it turns into the phrase. Type \n for a line break. Off by default. While on, the app watches keystrokes to notice abbreviations: keys aren't intercepted, only the last few characters are kept in memory, never written to disk or sent anywhere. Untick the box and watching stops at once. Better not to type abbreviations into password fields.
• Move settings: “Save settings to a file…” packs settings, notes and the character photo into one .zip; “Restore from a file…” brings them back on another PC (old files stay next to them as .bak; restart afterwards). Clipboard history and logs aren't included.

AUTO (Settings → Auto)
• Auto-clicker: mouse button, interval (ms), jitter %, number of clicks (0 = until you stop it), under the cursor or at point X, Y. On/off: the “Auto-clicker” tile or Ctrl+Alt+K.
• Key hold: up to two keys, each with its own hotkey. First press holds the key, second releases it. The “Key hold” tile holds/releases all at once. Keys are released when the app exits.

FILES AND PRIVACY
Everything stays on your PC: %AppData%\DynamicIsland (settings, clipboard history, notes). Replay writes temporary files to %LocalAppData%\DynamicIsland and deletes them when turned off. Weather is fetched from open-meteo.com (city and coordinates only). Nothing else goes online.

INSTALL AND UPDATE
Download Islet.exe from the GitHub releases page and run it — nothing to install, .NET is built in. The first run puts a shortcut on the desktop. Windows may say “Windows protected your PC” because the app has no paid code-signing certificate: “More info” → “Run anyway”.
• Update: close the app (cross in the header or tray → “Exit”) and replace Islet.exe with the new one. Settings are kept. Version: Settings → Help.
• Uninstall: turn off “Start with Windows”, close the app, delete Islet.exe and the shortcut. Settings live in %AppData%\DynamicIsland — you can delete that folder too.
";
}
