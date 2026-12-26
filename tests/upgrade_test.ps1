# 從舊名字的 1.1.1 更新到新版：設定要留著，不可以裝成兩份，舊名字的捷徑要不見。只在 GitHub 的電腦跑。
param([Parameter(Mandatory)]$Old)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$app = "$env:LOCALAPPDATA\Programs\HD2Hotkeys"; $cfg = "$env:APPDATA\HD2Hotkeys"
if ((Test-Path $app) -or (Test-Path $cfg)) { Write-Host '★ 這台電腦已經裝過，不測'; exit 1 }
$new = (Get-ChildItem "$(Split-Path $PSScriptRoot)\dist\*.exe")[0].FullName
$was = '絕地戰備快捷鍵'; $now = '絕地自動戰備快捷鍵'
$menu = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs"; $desk = [Environment]::GetFolderPath('Desktop')
$script:bad = 0
function Say($ok, $t) { if (-not $ok) { $script:bad++ }; Write-Host ($(if ($ok) { '過　' } else { '★沒過 ' }) + $t) }
function Setup($f, $more) { (Start-Process $f "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $more" -Wait -PassThru).ExitCode }
function Listed { @(Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' | Get-ItemProperty | Where-Object { $_.DisplayName -like '絕地*快捷鍵' }) }

Say ((Setup $Old '/TASKS=desktop') -eq 0 -and (Test-Path "$menu\$was\$was.lnk") -and (Test-Path "$desk\$was.lnk")) "先裝 1.1.1，有開始功能表和桌面捷徑"
$personal = "$menu\$was\玩家筆記.txt"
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
Start-Process $exe '--quit' -Wait
Say ($first.Match([IO.File]::ReadAllText($file)).Value -eq '"On": "0:3B"' -and (Test-Path "$cfg\更新測試.txt")) "新版 $ver 開過以後，改過的按鍵還在"
Say ((Test-Path $personal) -and [IO.File]::ReadAllText($personal) -eq '保留我') '舊捷徑旁的玩家檔案仍在'
Say (@(Get-ChildItem "$menu\$was" -Filter '*.lnk').Count -eq 0 -and (Test-Path "$menu\$now\$now.lnk")) '開始功能表換成新名字，舊的不見了'
Say (-not (Test-Path "$desk\$was.lnk") -and (Test-Path "$desk\$now.lnk")) '桌面捷徑換成新名字，沒有兩個'
$p.Refresh(); Say $p.HasExited '更新時舊程式自動關掉'
$null = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Start-Sleep 3
Say (-not (Test-Path $app) -and @(Listed).Count -eq 0 -and -not (Test-Path "$menu\$now") -and -not (Test-Path "$desk\$now.lnk")) '移除後都不見了'
Remove-Item $cfg -Recurse
Write-Host "結束，沒過 $script:bad 項"
exit $script:bad
