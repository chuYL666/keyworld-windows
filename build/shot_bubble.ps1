param([string]$Out = 'bubble.png', [switch]$Press, [switch]$Screen, [int]$DelayMs = 160, [string]$Button = '测试声音')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic;
public class W2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  public delegate bool EnumProc(IntPtr h, IntPtr p);
  public static List<IntPtr> Top(uint pid) { List<IntPtr> l = new List<IntPtr>();
    EnumWindows(delegate(IntPtr h, IntPtr p) { uint id; GetWindowThreadProcessId(h, out id); if (id == pid) l.Add(h); return true; }, IntPtr.Zero); return l; }
  public static List<IntPtr> Kids(IntPtr parent) { List<IntPtr> l = new List<IntPtr>();
    EnumChildWindows(parent, delegate(IntPtr h, IntPtr p) { l.Add(h); return true; }, IntPtr.Zero); return l; }
  public static string Text(IntPtr h) { StringBuilder sb = new StringBuilder(256); GetWindowTextW(h, sb, 256); return sb.ToString(); }
}
'@
[void][W2]::SetProcessDPIAware()
$p = Get-Process Keyworld

function Find-Bubble() {
  $res = @([IntPtr]::Zero, [IntPtr]::Zero)
  foreach ($h in [W2]::Top([uint32]$p.Id)) {
    $r = New-Object W2+RECT; [void][W2]::GetWindowRect($h, [ref]$r)
    if (($r.R - $r.L) -lt 300) { continue }
    foreach ($c in [W2]::Kids($h)) { if ([W2]::Text($c) -eq $Button) { return @($h, $c) } }
  }
  return $res
}

$bubble = [IntPtr]::Zero; $btn = [IntPtr]::Zero
for ($try = 0; $try -lt 4; $try++) {
  foreach ($pt in 8761, 8762) { try { Invoke-WebRequest "http://127.0.0.1:$pt/bubble" -UseBasicParsing -TimeoutSec 3 | Out-Null; break } catch { } }
  Start-Sleep -Milliseconds 800
  $hit = Find-Bubble
  if ($hit[0] -ne [IntPtr]::Zero) { $bubble = $hit[0]; $btn = $hit[1]; break }
}
if ($bubble -eq [IntPtr]::Zero) { throw '没找到气泡' }

if ($Press) {
  $cr = New-Object W2+RECT; [void][W2]::GetWindowRect($btn, [ref]$cr)
  $cw = $cr.R - $cr.L; $ch = $cr.B - $cr.T
  $lp = [IntPtr]([int](($ch / 2) -shl 16) -bor [int]($cw / 2))
  [void][W2]::PostMessage($btn, 0x0201, [IntPtr]1, $lp)
  Start-Sleep -Milliseconds $DelayMs
}
$r2 = New-Object W2+RECT; [void][W2]::GetWindowRect($bubble, [ref]$r2)
$w = $r2.R - $r2.L; $h2 = $r2.B - $r2.T
$bmp = New-Object System.Drawing.Bitmap $w, $h2
$g = [System.Drawing.Graphics]::FromImage($bmp)
if ($Screen) { $g.CopyFromScreen($r2.L, $r2.T, 0, 0, (New-Object System.Drawing.Size $w, $h2)) }
else { $hdc = $g.GetHdc(); [void][W2]::PrintWindow($bubble, $hdc, 2); $g.ReleaseHdc($hdc) }
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
"saved ${w}x${h2} -> $Out"
