# 验证：程序自己开的窗口，点 × 关闭后外壳是否接管并重开播放流
$ErrorActionPreference = 'Continue'
Add-Type -MemberDefinition @'
[DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint flags, UIntPtr extra);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
'@ -Name KW2 -Namespace KWTest2 -PassThru | Out-Null

function Diag { (Invoke-WebRequest 'http://127.0.0.1:8761/diag' -UseBasicParsing -TimeoutSec 8).Content | ConvertFrom-Json }
function Tap { [KWTest2.KW2]::keybd_event(0x41,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [KWTest2.KW2]::keybd_event(0x41,0,2,[UIntPtr]::Zero); Start-Sleep -Milliseconds 500 }

Get-Process Keyworld -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process msedge -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -like '*Keyworld*' } | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 3
Start-Process -FilePath "D:\360MoveData\Users\储\Desktop\Keyworld-Windows\Keyworld.exe"
Start-Sleep -Seconds 8

$win = Get-Process msedge -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -like '*Keyworld*' } | Select-Object -First 1
"窗口: $($win.MainWindowTitle) hwnd=$($win.MainWindowHandle)"
$a = Diag
"启动后: keys=$($a.keys) plays=$($a.plays) event='$($a.audioEvent)'"

# 模拟点 × （WM_CLOSE 等价于标题栏关闭按钮）
if ($win) { [KWTest2.KW2]::PostMessage($win.MainWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
Start-Sleep -Seconds 5
$still = Get-Process msedge -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -like '*Keyworld*' }
"关窗后还有 Keyworld 窗口: $([bool]$still)"

$b = Diag
"关窗后: keys=$($b.keys) plays=$($b.plays) event='$($b.audioEvent)' device='$($b.device)'"
Tap
$c = Diag
"托盘打字后: plays $($b.plays) -> $($c.plays)（外壳发声: $([bool]($c.plays -gt $b.plays))）"

