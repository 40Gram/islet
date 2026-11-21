@echo off
rem Builds the public release: one Islet.exe that runs without installing .NET.
rem Result: release\Islet.exe  (upload it to GitHub Releases)
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 goto nosdk
rmdir /s /q "%~dp0release" 2>nul
echo Building Islet.exe, this takes a minute...
dotnet publish "%~dp0DynamicIsland.csproj" -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none -o "%~dp0release\build"
if errorlevel 1 goto fail
move /y "%~dp0release\build\DynamicIsland.exe" "%~dp0release\Islet.exe" >nul
rmdir /s /q "%~dp0release\build" 2>nul
powershell -NoProfile -Command "$h=(Get-FileHash '%~dp0release\Islet.exe' -Algorithm SHA256).Hash; Set-Content '%~dp0release\SHA256.txt' ('Islet.exe  ' + $h)"
echo.
echo Done: release\Islet.exe
echo Upload Islet.exe (and SHA256.txt) to a new GitHub Release.
pause
exit /b
:nosdk
echo .NET SDK not found. Run Setup.bat first (it installs the SDK).
pause
exit /b
:fail
echo Build failed. Send the text above to Claude.
pause
