@echo off
chcp 866 >nul
cd /d "%~dp0"
title Dynamic Island - установка
echo.
echo  === Dynamic Island: установка ===
echo.
set "DN=dotnet"
if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DN=%ProgramFiles%\dotnet\dotnet.exe"
"%DN%" --list-runtimes 2>nul | findstr /r /c:"Microsoft.WindowsDesktop.App [89]\." /c:"Microsoft.WindowsDesktop.App 1[0-9]\." >nul
if not errorlevel 1 goto have_net

echo  Для работы нужен бесплатный компонент Microsoft: .NET Desktop Runtime 8.
echo  Сейчас он не установлен.
echo.
choice /c YN /n /m "  Установить его сейчас автоматически? [Y - да, N - нет]: "
if errorlevel 2 goto manual
where winget >nul 2>nul
if errorlevel 1 goto manual
echo.
echo  Устанавливаю .NET (Windows может попросить разрешение)...
winget install --id Microsoft.DotNet.DesktopRuntime.8 -e --accept-package-agreements --accept-source-agreements
if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DN=%ProgramFiles%\dotnet\dotnet.exe"
"%DN%" --list-runtimes 2>nul | findstr /r /c:"Microsoft.WindowsDesktop.App [89]\." /c:"Microsoft.WindowsDesktop.App 1[0-9]\." >nul
if errorlevel 1 goto manual
goto have_net

:manual
echo.
echo  Установите .NET Desktop Runtime 8 вручную. Сейчас откроется страница загрузки:
echo  скачайте "Desktop Runtime" для Windows x64, установите и запустите Install.bat снова.
start https://dotnet.microsoft.com/download/dotnet/8.0
pause
exit /b 1

:have_net
echo  .NET найден.
echo  Создаю ярлык на рабочем столе...
set "DI_DIR=%~dp0"
powershell -NoProfile -EncodedCommand JABkAD0AWwBFAG4AdgBpAHIAbwBuAG0AZQBuAHQAXQA6ADoARwBlAHQARgBvAGwAZABlAHIAUABhAHQAaAAoACcARABlAHMAawB0AG8AcAAnACkAOwBmAG8AcgBlAGEAYwBoACgAJABuACAAaQBuACAAQAAoACcAHwRABD4EMwRABDAEPAQ8BDAELAAgADoEPgRCBD4EQAQwBE8EIABDBDIEMAQ2BDAENQRCBCAAPwRHBFEEOwQ+BDoELgBsAG4AawAnACkAKQB7AFIAZQBtAG8AdgBlAC0ASQB0AGUAbQAgACgASgBvAGkAbgAtAFAAYQB0AGgAIAAkAGQAIAAkAG4AKQAgAC0ARQByAHIAbwByAEEAYwB0AGkAbwBuACAAUwBpAGwAZQBuAHQAbAB5AEMAbwBuAHQAaQBuAHUAZQB9ADsAJABzAD0AKABOAGUAdwAtAE8AYgBqAGUAYwB0ACAALQBDAG8AbQBPAGIAagBlAGMAdAAgAFcAUwBjAHIAaQBwAHQALgBTAGgAZQBsAGwAKQAuAEMAcgBlAGEAdABlAFMAaABvAHIAdABjAHUAdAAoACgASgBvAGkAbgAtAFAAYQB0AGgAIAAkAGQAIAAnAEQAeQBuAGEAbQBpAGMAIABJAHMAbABhAG4AZAAuAGwAbgBrACcAKQApADsAJABzAC4AVABhAHIAZwBlAHQAUABhAHQAaAA9ACQAZQBuAHYAOgBEAEkAXwBEAEkAUgArACcAUwB0AGEAcgB0AC4AdgBiAHMAJwA7ACQAcwAuAFcAbwByAGsAaQBuAGcARABpAHIAZQBjAHQAbwByAHkAPQAkAGUAbgB2ADoARABJAF8ARABJAFIAOwAkAHMALgBJAGMAbwBuAEwAbwBjAGEAdABpAG8AbgA9ACcAcwBoAGUAbABsADMAMgAuAGQAbABsACwANAAzACcAOwAkAHMALgBTAGEAdgBlACgAKQA=
echo  Готово. Запускаю программу...
wscript "%~dp0Start.vbs"
echo.
echo  Дальше запускайте через ярлык "Dynamic Island" на рабочем столе.
echo  Инструкция лежит рядом (файл Инструкция.txt) и в программе: Настройки - Справка.
echo  Не переносите эту папку после установки (иначе запустите Install.bat снова).
echo.
pause
