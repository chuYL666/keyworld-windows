# 复现"开窗 → 点×关闭 → 托盘无声"：开窗、测发声路径、关窗、再测
$ErrorActionPreference = 'Continue'
Add-Type -MemberDefinition @'
[DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint flags, UIntPtr extra);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int c);
'@ -Name KW -Namespace KWTest -PassThru | Out-Null

function Diag { (Invoke-WebRequest 'http://127.0.0.1:8761/diag' -UseBasicParsing -TimeoutSec 8).Content | ConvertFrom-Json }
function Tap { [KWTest.KW]::keybd_event(0x41,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [KWTest.KW]::keybd_event(0x41,0,2,[UIntPtr]::Zero); Start-Sleep -Milliseconds 500 }

$edge = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
$prof = Join-Path $env:LOCALAPPDATA 'KeyworldWeb'
$p = Start-Process -FilePath $edge -ArgumentList "--app=http://127.0.0.1:8761/index.html","--user-data-dir=$prof","--no-first-run","--no-default-browser-check","--window-size=1260,920","--autoplay-policy=no-user-gesture-required" -PassThru
Start-Sleep -Seconds 6
$p.Refresh()
"edge pid=$($p.Id) exited=$($p.HasExited) hwnd=$($p.MainWindowHandle)"
if ($p.MainWindowHandle -ne [IntPtr]::Zero) { [KWTest.KW]::SetForegroundWindow($p.MainWindowHandle) | Out-Null }
Start-Sleep -Milliseconds 800
$sb = New-Object System.Text.StringBuilder 256
[KWTest.KW]::GetWindowText([KWTest.KW]::GetForegroundWindow(), $sb, 256) | Out-Null
"foreground: $($sb.ToString())"

$a = Diag
Tap
$b = Diag
"窗口开在前台: plays $($a.plays) -> $($b.plays) (外壳是否发声: $([bool]($b.plays -gt $a.plays)))"

# 模拟点 × ：给窗口发 WM_CLOSE
if ($p.MainWindowHandle -ne [IntPtr]::Zero) { [KWTest.KW]::PostMessage($p.MainWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
Start-Sleep -Seconds 4
$alive = (Get-Process -Id $p.Id -ErrorAction SilentlyContinue) -ne $null
"点×后 edge 进程还在: $alive"
$c = Diag
Tap
$d = Diag
"关窗后: plays $($c.plays) -> $($d.plays) (外壳是否发声: $([bool]($d.plays -gt $c.plays)))"
"diag: $($d | ConvertTo-Json -Compress)"
