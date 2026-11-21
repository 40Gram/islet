<p align="center"><img src="icon.png" width="112" alt="Islet icon"></p>

<h1 align="center">Islet</h1>
<p align="center"><b>A Dynamic-Island-style panel for Windows.</b><br>
A small capsule at the top of the screen with the time, weather and music — hover over it and it opens into a little control centre.</p>

<p align="center"><a href="#русский">Русский ниже ↓</a></p>

<!-- Put 2–3 screenshots into docs/ (e.g. docs/collapsed.png, docs/home.png) and uncomment:
<p align="center"><img src="docs/collapsed.png" width="420"> <img src="docs/home.png" width="420"></p>
-->

## Features

- **Collapsed capsule** — character, time, date, weather, music bars. Drag it anywhere along the top edge.
- **Home** — now playing from any app (Spotify, YouTube in the browser…), cover, progress and controls; volume and per-app volume.
- **Clipboard history** — text, files and images with thumbnails, search, pins.
- **Notes, timer and reminders** — “call mom tomorrow at 9pm”; reminders show on top of full-screen games and close with Enter.
- **Controls** — Wi-Fi, Bluetooth, dark theme, lock/sleep/restart/shut down, PC specs and live CPU/GPU/RAM/network load.
- **For gamers** — crosshair overlay, instant replay (saves the last minutes of your screen with PC sound and mic, needs ffmpeg), auto-clicker, key hold, click-a-point-by-key.
- **Productivity** — area screenshot, text from the screen (OCR), colour picker, text tools, text expansion, launch programs and multi-step “protocols” by hotkey.
- **Looks** — six profiles (Minimal, Modern, Classic, Bee, Amber, Custom) and a drag-and-drop **Builder** to make your own layout, colours, rounding and font.
- **Russian and English** interface.

## Download

Get **Islet.exe** from the [Releases](../../releases/latest) page and run it. No installer, no .NET needed — it's all inside.

> Windows may show **“Windows protected your PC”**: the app isn't signed with a paid certificate. Click **More info → Run anyway**.

Requirements: Windows 10 (1809+) or Windows 11, 64-bit. Replay additionally needs [ffmpeg](https://ffmpeg.org) — the app offers to install it via winget.

## Privacy

Everything stays on your computer (`%AppData%\DynamicIsland`). The only network request is the weather from [open-meteo.com](https://open-meteo.com) (city and coordinates). No accounts, no telemetry, no ads.

## Support the project

Islet is free. If you like it, you can support development — see the **Sponsor** button at the top of this page or *Settings → Help → Support the author* in the app. ❤

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

```bat
MakeRelease.bat          :: builds release\Islet.exe (single file, self-contained)
```

For development, `Setup.bat` installs the SDK if missing and `Start.vbs` rebuilds and runs the app when sources change. Developer notes (in Russian): [docs/DEVLOG.md](docs/DEVLOG.md).

## License

[MIT](LICENSE). “Dynamic Island” is a trademark of Apple Inc.; Islet is an independent project and is not affiliated with Apple.

---

## Русский

**Islet** — панель в стиле Dynamic Island для Windows: капсула у верхнего края экрана со временем, погодой и музыкой. Наведите курсор — раскроется маленький центр управления.

**Что умеет:** плеер и громкость (в том числе отдельных программ), история буфера с картинками и файлами, заметки, таймер и напоминания поверх игр, плитки Wi‑Fi/Bluetooth/темы/питания, характеристики и нагрузка компьютера, прицел, откат (запись последних минут экрана со звуком), автокликер, залипание клавиш, клик в точку по клавише, снимок области, текст с экрана, пипетка, автозамена, запуск программ и «протоколы» по горячим клавишам, шесть профилей оформления и конструктор своего.

**Скачать:** файл **Islet.exe** на странице [Releases](../../releases/latest). Установка не нужна, .NET уже внутри. Если Windows пишет «Система Windows защитила ваш компьютер» — «Подробнее» → «Выполнить в любом случае» (у программы нет платной цифровой подписи).

**Приватность:** всё хранится на компьютере, в сеть уходит только запрос погоды (open-meteo.com).

**Поддержать:** программа бесплатная; поддержать автора можно кнопкой **Sponsor** вверху страницы или в программе: Настройки → Справка.

**Язык:** Настройки → Основное → «Язык / Language».
