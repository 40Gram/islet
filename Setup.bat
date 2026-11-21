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
powershell -NoProfile -EncodedCommand JABkAD0AWwBFAG4AdgBpAHIAbwBuAG0AZQBuAHQAXQA6ADoARwBlAHQARgBvAGwAZABlAHIAUABhAHQAaAAoACcARABlAHMAawB0AG8AcAAnACkAOwBmAG8AcgBlAGEAYwBoACgAJABuACAAaQBuACAAQAAoACcAHwRABD4EMwRABDAEPAQ8BDAELAAgADoEPgRCBD4EQAQwBE8EIABDBDIEMAQ2BDAENQRCBCAAPwRHBFEEOwQ+BDoELgBsAG4AawAnACkAKQB7AFIAZQBtAG8AdgBlAC0ASQB0AGUAbQAgACgASgBvAGkAbgAtAFAAYQB0AGgAIAAkAGQAIAAkAG4AKQAgAC0ARQByAHIAbwByAEEAYwB0AGkAbwBuACAAUwBpAGwAZQBuAHQAbAB5AEMAbwBuAHQAaQBuAHUAZQB9ADsAJABzAD0AKABOAGUAdwAtAE8AYgBqAGUAYwB0ACAALQBDAG8AbQBPAGIAagBlAGMAdAAgAFcAUwBjAHIAaQBwAHQALgBTAGgAZQBsAGwAKQAuAEMAcgBlAGEAdABlAFMAaABvAHIAdABjAHUAdAAoACgASgBvAGkAbgAtAFAAYQB0AGgAIAAkAGQAIAAnAEQAeQBuAGEAbQBpAGMAIABJAHMAbABhAG4AZAAuAGwAbgBrACcAKQApADsAJABzAC4AVABhAHIAZwBlAHQAUABhAHQAaAA9ACQAZQBuAHYAOgBEAEkAXwBEAEkAUgArACcAUwB0AGEAcgB0AC4AdgBiAHMAJwA7ACQAcwAuAFcAbwByAGsAaQBuAGcARABpAHIAZQBjAHQAbwByAHkAPQAkAGUAbgB2ADoARABJAF8ARABJAFIAOwAkAHMALgBJAGMAbwBuAEwAbwBjAGEAdABpAG8AbgA9ACcAcwBoAGUAbABsADMAMgAuAGQAbABsACwANAAzACcAOwAkAHMALgBTAGEAdgBlACgAKQA=
echo Done. Shortcut created on the Desktop.
wscript "%~dp0Start.vbs"
