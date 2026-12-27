# 安裝、開啟、更新、移除各測一次。全程安靜模式，不搶畫面。
# 模擬乾淨電腦：執行時 PATH 只留 Windows 自己的，臨時資料夾是空的，並檢查程式載入的檔案有沒有來自開發工具。這是模擬，不是真的乾淨電腦。
# 原本裝好的和設定：先把設定搬到旁邊，測完搬回來、裝回新版；本來開著的話會重新打開。測試中產生的設定搬到暫存資料夾。
# -Quiet：使用者正在玩遊戲時用。先放好一份設定（觸發鍵改成 F16~F24，不會碰到遊戲），程式就不會跳出第一次的說明視窗。不量待機用量。
param([switch]$Quiet)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path $PSScriptRoot
$setup = (Get-ChildItem "$root\dist\*.exe")[0].FullName
$app = "$env:LOCALAPPDATA\Programs\HD2Hotkeys"
$cfg = "$env:APPDATA\HD2Hotkeys"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{7C1B0B0E-52C5-4E0B-9B53-2B7F6E0A5D21}_is1'
$out = "$root\tests\private\install_result.txt"
$script:bad = 0
Set-Content $out "開始 $(Get-Date)" -Encoding UTF8
function Say($ok, $t) { if (-not $ok) { $script:bad++ }; $l = $(if ($ok) { '過　' } else { '★沒過 ' }) + $t; Write-Host $l; Add-Content $out $l -Encoding UTF8 }

$was = @(Get-Process HD2Hotkeys -ErrorAction SilentlyContinue).Count -gt 0
$had = Test-Path $app
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Read-BootValue {
    if (-not (Test-Path -LiteralPath $run -ErrorAction Stop)) { return $null }
    $item = Get-Item -LiteralPath $run -ErrorAction Stop
    try { return $item.GetValue('HD2Hotkeys') } finally { $item.Dispose() }
}
$boot = Read-BootValue
$keep = "$cfg.測試前"
if (Test-Path $keep) { Say $false "上次測試沒還原，請先看 $keep"; exit 1 }
if ($had) { Start-Process "$app\HD2Hotkeys.exe" '--quit' -Wait; Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait; Start-Sleep 3 }
if (Test-Path $cfg) { Move-Item $cfg $keep }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')
$fresh = -not (Test-Path $cfg)
$oldPath = $env:PATH
$env:PATH = "$env:SystemRoot\System32;$env:SystemRoot"
$env:DOTNET_ROOT = ''; $env:PYTHONPATH = ''
$t = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Say ($p.ExitCode -eq 0 -and (Test-Path "$app\HD2Hotkeys.exe")) "安裝：代號 $($p.ExitCode)，$([int]$t.Elapsed.TotalSeconds) 秒，管理員身分：$admin"
Say (Test-Path $key) "Windows「已安裝的應用程式」看得到"
Say (@(Get-ChildItem $app -Recurse -File).Count -ge 6) "檔案：$((Get-ChildItem $app -Recurse -File | ForEach-Object Name) -join '、')"
Say (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\絕地自動戰備快捷鍵\絕地自動戰備快捷鍵.lnk") "開始功能表有捷徑"

if ($Quiet) {
    New-Item -ItemType Directory $cfg | Out-Null
    $script:n = 0x107E
    $j = [regex]::Replace([IO.File]::ReadAllText("$keep\設定.json"), '"On": "[^"]*"', { $script:n++; '"On": "0:' + $script:n.ToString('X') + '"' })
    [IO.File]::WriteAllText("$cfg\設定.json", $j)
}
$q = Start-Process "$app\HD2Hotkeys.exe" '--tray' -PassThru -WorkingDirectory $env:SystemRoot
Start-Sleep 4
$q.Refresh()
Say (-not $q.HasExited) "開啟：有在跑，工作集 $([int]($q.WorkingSet64/1MB)) MB"
$mods = @($q.Modules | ForEach-Object FileName | Where-Object { $_ -notlike "$env:SystemRoot\*" -and $_ -notlike "$app\*" })
Say (@($mods | Where-Object { $_ -match 'dotnet|python|nuget' -or $_ -like "$(Split-Path $root)\*" }).Count -eq 0) "沒有用到開發工具的檔案。其他來源：$($mods -join '、')"
$net = @(Get-NetTCPConnection -OwningProcess $q.Id -ErrorAction SilentlyContinue) + @(Get-NetUDPEndpoint -OwningProcess $q.Id -ErrorAction SilentlyContinue)
Say ($net.Count -eq 0) "沒有任何網路連線"
Say (Test-Path "$cfg\紀錄.txt") "設定資料夾有建立（測試前沒有舊設定：$fresh，先放好設定：$Quiet）"

# 更新：裝第二次，設定要還在，正在跑的要自動關掉
Set-Content "$cfg\更新測試.txt" 'x'
if (Test-Path "$cfg\設定.json") { $before = (Get-FileHash "$cfg\設定.json").Hash }
$p = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Start-Sleep 1
Say ($p.ExitCode -eq 0 -and $q.HasExited) "更新：程式開著也能裝，舊的自動關掉"
Say ((Test-Path "$cfg\設定.json") -and (Test-Path "$cfg\更新測試.txt") -and (-not $before -or $before -eq (Get-FileHash "$cfg\設定.json").Hash)) "更新後設定還在"

# 移除：開著的時候移除
$q = Start-Process "$app\HD2Hotkeys.exe" '--tray' -PassThru
Start-Sleep 3
# 乾淨帳戶可能連 Run 都沒有。先確認測試值真的存在，才能驗證移除。
$bootWritten = $false
try {
    if (-not (Test-Path -LiteralPath $run -ErrorAction Stop)) {
        New-Item -Path $run -ErrorAction Stop | Out-Null
    }
    $command = "`"$app\HD2Hotkeys.exe`" --tray"
    Set-ItemProperty -LiteralPath $run -Name HD2Hotkeys -Value $command -ErrorAction Stop
    $bootWritten = (Read-BootValue) -ceq $command
    Say $bootWritten "移除前已讀回正確的開機啟動指令"
} catch { Say $false "建立開機啟動測試值失敗，$($_.Exception.Message)" }
$p = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Start-Sleep 3
$q.Refresh()
Say ($q.HasExited) "移除：開著的程式會先關掉"
Say (-not (Test-Path $app) -and -not (Test-Path $key)) "移除後程式資料夾和安裝紀錄都不見了"
Say (-not (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\絕地自動戰備快捷鍵")) "開始功能表的捷徑不見了"
try {
    $after = Read-BootValue
    Say ($bootWritten -and $p.ExitCode -eq 0 -and $null -eq $after) "開機啟動的紀錄清掉了"
} catch { Say $false "移除後讀取開機啟動值失敗，$($_.Exception.Message)" }
Say (Test-Path "$cfg\設定.json") "安靜移除時，設定有留著（一般移除會問）"
$env:PATH = $oldPath

# 還原使用者原本的樣子
if (Test-Path $cfg) { Move-Item $cfg "$env:TEMP\HD2Hotkeys_test_$(Get-Date -Format yyyyMMdd_HHmmss)" }
if (Test-Path $keep) { Move-Item $keep $cfg }
if ($had) {
    $p = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
    if ($null -ne $boot) { Set-ItemProperty -LiteralPath $run -Name HD2Hotkeys -Value $boot -ErrorAction Stop }
    Say ($p.ExitCode -eq 0 -and (Test-Path "$cfg\設定.json")) "裝回新版，原本的設定放回來了"
    if (-not $Quiet) { & "$PSScriptRoot\idle_cpu.ps1" "$app\HD2Hotkeys.exe" $cfg | ForEach-Object { Write-Host $_; Add-Content $out $_ -Encoding UTF8 } }
    if ($was) { Start-Process "$app\HD2Hotkeys.exe" '--tray' }
}
$l = "結束，沒過 $script:bad 項"; Write-Host $l; Add-Content $out $l -Encoding UTF8
