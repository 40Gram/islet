#!/usr/bin/env bash
# Same as Build.bat, for Linux/macOS. Result in ./release
set -e
cd "$(dirname "$0")"
rm -rf release
dotnet publish NetBond.Client/NetBond.Client.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o release
dotnet publish NetBond.Server/NetBond.Server.csproj -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o release/server
dotnet publish NetBond.Cli/NetBond.Cli.csproj -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o release/linux-client
cp server/install-server.sh release/server/
dotnet publish NetBond.Server/NetBond.Server.csproj -c Release -r linux-arm64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o release/server-arm64
cp server/install-server.sh release/server-arm64/
dotnet publish NetBond.Server/NetBond.Server.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o release/server-windows
echo "Done: release/NetBond.exe, release/server/, release/server-arm64/, release/server-windows/, release/linux-client/"
