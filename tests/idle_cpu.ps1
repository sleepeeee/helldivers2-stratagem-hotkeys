# 遊戲不在最前面時，量程式 60 秒用掉多少處理器時間和多少記憶體。不跳視窗。用法：idle_cpu.ps1 執行檔 已設定好的資料夾
param($exe, $data)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$p = Start-Process $exe "--tray --data `"$data`"" -PassThru
Start-Sleep 15
if ($p.HasExited) { throw '量測前程式已退出' }
$p.Refresh(); $a = $p.TotalProcessorTime.TotalMilliseconds
$w = [Diagnostics.Stopwatch]::StartNew()
Start-Sleep 60
if ($p.HasExited) { throw '量測期間程式已退出' }
$p.Refresh(); $b = $p.TotalProcessorTime.TotalMilliseconds
"縮在右下角：{0:F0} 秒用掉 {1:F1} 毫秒處理器時間；開啟到現在共 {2:F0} 毫秒；工作集 {3:F0} MB，私有 {4:F0} MB" -f $w.Elapsed.TotalSeconds, ($b-$a), $b, ($p.WorkingSet64/1MB), ($p.PrivateMemorySize64/1MB)
Start-Process $exe "--quit" -Wait
