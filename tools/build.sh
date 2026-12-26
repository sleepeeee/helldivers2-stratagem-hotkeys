#!/usr/bin/env bash
# 一次做完：編譯 → 打包 dist/HD2Hotkeys_Setup.exe（GitHub 下載頁的檔名不能有中文）。
# 打包工具在 .tools/inno：Inno Setup 7.1.1 官方版，用 /PORTABLE=1 裝在專案內。
set -e
cd "$(dirname "$0")/.."
dotnet build src/HD2Hotkeys.csproj -c Release -v q -nologo | grep -E "error|warn" | sort -u || true
( cd installer && ../.tools/inno/ISCC.exe -Q setup.iss )
cp docs/使用說明.html dist/
ls -la dist
sha256sum dist/*.exe
