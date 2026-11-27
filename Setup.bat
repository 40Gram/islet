@echo off
cd /d "%~dp0"
dotnet --list-sdks 2>nul | findstr /r "^8\. ^9\. ^1[0-9]\." >nul
if errorlevel 1 (
  echo .NET SDK not found. Installing via winget...
  winget install --id Microsoft.DotNet.SDK.8 -e --accept-package-agreements --accept-source-agreements
  echo.
  echo .NET installed. Close this window and run Setup.bat again.
  pause
  exit /b
)
echo Building...
dotnet publish -c Release -r win-x64 --self-contained false -o "%~dp0app"
if errorlevel 1 (
  echo Build failed. Send the text above to Claude.
  pause
  exit /b
)
set "DI_DIR=%~dp0"
powershell -NoProfile -EncodedCommand JABkAD0AWwBFAG4AdgBpAHIAbwBuAG0AZQBuAHQAXQA6ADoARwBlAHQARgBvAGwAZABlAHIAUABhAHQAaAAoACcARABlAHMAawB0AG8AcAAnACkAOwAkAHMAPQAoAE4AZQB3AC0ATwBiAGoAZQBjAHQAIAAtAEMAbwBtAE8AYgBqAGUAYwB0ACAAVwBTAGMAcgBpAHAAdAAuAFMAaABlAGwAbAApAC4AQwByAGUAYQB0AGUAUwBoAG8AcgB0AGMAdQB0ACgAKABKAG8AaQBuAC0AUABhAHQAaAAgACQAZAAgACcARAB5AG4AYQBtAGkAYwAgAEkAcwBsAGEAbgBkAC4AbABuAGsAJwApACkAOwAkAHMALgBUAGEAcgBnAGUAdABQAGEAdABoAD0AJABlAG4AdgA6AEQASQBfAEQASQBSACsAJwBTAHQAYQByAHQALgB2AGIAcwAnADsAJABzAC4AVwBvAHIAawBpAG4AZwBEAGkAcgBlAGMAdABvAHIAeQA9ACQAZQBuAHYAOgBEAEkAXwBEAEkAUgA7ACQAcwAuAEkAYwBvAG4ATABvAGMAYQB0AGkAbwBuAD0AJwBzAGgAZQBsAGwAMwAyAC4AZABsAGwALAA0ADMAJwA7ACQAcwAuAFMAYQB2AGUAKAApAA==
echo Done. Shortcut created on the Desktop.
wscript "%~dp0Start.vbs"
