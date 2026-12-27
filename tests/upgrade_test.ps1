# 從改名前的 1.1.1 和同名的 1.1.2 更新。檢查改鍵、捷徑、應用程式清單及個人檔案。
param([Parameter(Mandatory)]$Old, [switch]$SameTitle)
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:HD2_TEST_HOST -ne 'github-hosted') { throw '升級測試限 GitHub 託管的臨時電腦' }
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$app = "$env:LOCALAPPDATA\Programs\HD2Hotkeys"; $cfg = "$env:APPDATA\HD2Hotkeys"
if ((Test-Path $app) -or (Test-Path $cfg)) { Write-Host '★ 這台電腦已經裝過，不測'; exit 1 }
$new = (Get-ChildItem "$(Split-Path $PSScriptRoot)\dist\*.exe")[0].FullName
$was = '絕地戰備快捷鍵'; $now = '絕地自動戰備快捷鍵'
if ($SameTitle) { $was = $now }
$menu = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs"; $desk = [Environment]::GetFolderPath('Desktop')
$script:bad = 0
function Say($ok, $t) { if (-not $ok) { $script:bad++ }; Write-Host ($(if ($ok) { '過　' } else { '★沒過 ' }) + $t) }
function Setup($f, $more) { (Start-Process $f "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $more" -Wait -PassThru).ExitCode }
function Listed { @(Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' | Get-ItemProperty | Where-Object { $_.DisplayName -like '絕地*快捷鍵' }) }

Say ((Setup $Old '/TASKS=desktop') -eq 0 -and (Test-Path "$menu\$was\$was.lnk") -and (Test-Path "$desk\$was.lnk")) "先裝 $((Get-Item $Old).VersionInfo.ProductVersion)，有開始功能表和桌面捷徑"
# 每輪建立獨立筆記，保留之前升級測試留下的檔案。
$personal = if ($SameTitle) { Join-Path $desk ("HD2-玩家筆記-" + [guid]::NewGuid() + ".txt") } else { "$menu\$was\玩家筆記.txt" }
if (Test-Path -LiteralPath $personal) { throw "已有同名筆記，停止測試" }
[IO.File]::WriteAllText($personal, '保留我')
# 換一顆鍵、留一個記號，更新後都要還在。更新時讓舊程式開著，跟玩家一樣
$exe = "$app\HD2Hotkeys.exe"; $file = "$cfg\設定.json"
$null = Start-Process $exe '--tray' -PassThru; Start-Sleep 4
Start-Process $exe '--quit' -Wait
$first = [regex]'"On": "[^"]*"'
[IO.File]::WriteAllText($file, $first.Replace([IO.File]::ReadAllText($file), '"On": "0:3B"', 1))
Set-Content "$cfg\更新測試.txt" 'x'
$p = Start-Process $exe '--tray' -PassThru; Start-Sleep 4
Say ((Setup $new '') -eq 0) '直接裝新版'
Start-Sleep 1
$l = @(Listed)
Say ($l.Count -eq 1 -and $l[0].DisplayName -eq $now) "已安裝的應用程式只有一個：$($l.DisplayName -join '、') $($l.DisplayVersion -join '、')"
$n = Start-Process $exe '--tray' -PassThru; Start-Sleep 4
$ver = (Get-Item $exe).VersionInfo.ProductVersion
$built = Join-Path (Split-Path $PSScriptRoot) 'src\bin\Release\net472\HD2Hotkeys.exe'
Say (-not $n.HasExited -and (Get-FileHash $exe).Hash -eq (Get-FileHash $built).Hash) '執行中的新版與打包前的檔案相符'
Start-Process $exe '--quit' -Wait
Say ($first.Match([IO.File]::ReadAllText($file)).Value -eq '"On": "0:3B"' -and (Test-Path "$cfg\更新測試.txt")) "新版 $ver 開過以後，改過的按鍵還在"
Say ((Test-Path $personal) -and [IO.File]::ReadAllText($personal) -eq '保留我') '舊捷徑旁的玩家檔案仍在'
Say (($SameTitle -or @(Get-ChildItem "$menu\$was" -Filter '*.lnk').Count -eq 0) -and (Test-Path "$menu\$now\$now.lnk")) '開始功能表有新版捷徑，沒有多餘的舊捷徑'
Say (($SameTitle -or -not (Test-Path "$desk\$was.lnk")) -and (Test-Path "$desk\$now.lnk")) '桌面有新版捷徑，沒有多餘的舊捷徑'
$p.Refresh(); Say $p.HasExited '更新時舊程式自動關掉'
$null = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Start-Sleep 3
Say (-not (Test-Path $app) -and @(Listed).Count -eq 0 -and -not (Test-Path "$menu\$now") -and -not (Test-Path "$desk\$now.lnk")) '移除後都不見了'
Move-Item -LiteralPath $cfg -Destination (Join-Path $env:RUNNER_TEMP ("HD2-upgrade-" + [guid]::NewGuid()))
Write-Host "結束，沒過 $script:bad 項"
exit $script:bad
