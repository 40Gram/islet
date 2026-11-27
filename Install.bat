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
powershell -NoProfile -EncodedCommand JABkAD0AWwBFAG4AdgBpAHIAbwBuAG0AZQBuAHQAXQA6ADoARwBlAHQARgBvAGwAZABlAHIAUABhAHQAaAAoACcARABlAHMAawB0AG8AcAAnACkAOwAkAHMAPQAoAE4AZQB3AC0ATwBiAGoAZQBjAHQAIAAtAEMAbwBtAE8AYgBqAGUAYwB0ACAAVwBTAGMAcgBpAHAAdAAuAFMAaABlAGwAbAApAC4AQwByAGUAYQB0AGUAUwBoAG8AcgB0AGMAdQB0ACgAKABKAG8AaQBuAC0AUABhAHQAaAAgACQAZAAgACcARAB5AG4AYQBtAGkAYwAgAEkAcwBsAGEAbgBkAC4AbABuAGsAJwApACkAOwAkAHMALgBUAGEAcgBnAGUAdABQAGEAdABoAD0AJABlAG4AdgA6AEQASQBfAEQASQBSACsAJwBTAHQAYQByAHQALgB2AGIAcwAnADsAJABzAC4AVwBvAHIAawBpAG4AZwBEAGkAcgBlAGMAdABvAHIAeQA9ACQAZQBuAHYAOgBEAEkAXwBEAEkAUgA7ACQAcwAuAEkAYwBvAG4ATABvAGMAYQB0AGkAbwBuAD0AJwBzAGgAZQBsAGwAMwAyAC4AZABsAGwALAA0ADMAJwA7ACQAcwAuAFMAYQB2AGUAKAApAA==
echo  Готово. Запускаю программу...
wscript "%~dp0Start.vbs"
echo.
echo  Дальше запускайте через ярлык "Dynamic Island" на рабочем столе.
echo  Инструкция лежит рядом (файл Инструкция.txt) и в программе: Настройки - Справка.
echo  Не переносите эту папку после установки (иначе запустите Install.bat снова).
echo.
pause
