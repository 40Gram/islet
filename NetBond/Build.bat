@echo off
rem Builds NetBond:
rem   release\NetBond.exe            - the Windows program (runs without installing .NET)
rem   release\server\netbond-server  - the server for a Linux VPS + install-server.sh
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 goto nosdk
rmdir /s /q "%~dp0release" 2>nul
echo Building NetBond.exe...
dotnet publish "%~dp0NetBond.Client\NetBond.Client.csproj" -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none -o "%~dp0release"
if errorlevel 1 goto fail
echo Building the Linux server...
dotnet publish "%~dp0NetBond.Server\NetBond.Server.csproj" -c Release -r linux-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "%~dp0release\server"
if errorlevel 1 goto fail
copy /y "%~dp0server\install-server.sh" "%~dp0release\server\" >nul
echo Building the server for ARM VPS (Oracle Cloud Free)...
dotnet publish "%~dp0NetBond.Server\NetBond.Server.csproj" -c Release -r linux-arm64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "%~dp0release\server-arm64"
if errorlevel 1 goto fail
copy /y "%~dp0server\install-server.sh" "%~dp0release\server-arm64\" >nul
echo Building the server for a Windows PC...
dotnet publish "%~dp0NetBond.Server\NetBond.Server.csproj" -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "%~dp0release\server-windows"
if errorlevel 1 goto fail
echo.
echo Done:
echo   release\NetBond.exe          - run on your PC
echo   release\server\              - Linux VPS (x64): sudo bash install-server.sh
echo   release\server-arm64\        - Linux VPS on ARM (Oracle Cloud Free): sudo bash install-server.sh
echo   release\server-windows\      - server on a Windows PC with home internet
pause
exit /b
:nosdk
echo .NET 8 SDK not found. Install it: https://dotnet.microsoft.com/download/dotnet/8.0
pause
exit /b
:fail
echo Build failed. Send the text above to Claude.
pause
