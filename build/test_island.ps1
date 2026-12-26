# 浮岛动画肉眼验证：唤起托盘气泡 -> 给按钮发 WM_LBUTTONDOWN -> 连拍几帧
param(
  [string]$Button = '测试声音',
  [string]$OutDir = '',
  [int]$Frames = 18,
  [int]$StepMs = 22
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sig = @'
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic;
public class Isl {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  public delegate bool EnumProc(IntPtr h, IntPtr p);

  public static List<IntPtr> TopLevel(uint pid) {
    List<IntPtr> list = new List<IntPtr>();
    EnumWindows(delegate(IntPtr h, IntPtr p) { uint id; GetWindowThreadProcessId(h, out id); if (id == pid) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  public static List<IntPtr> Children(IntPtr parent) {
    List<IntPtr> list = new List<IntPtr>();
    EnumChildWindows(parent, delegate(IntPtr h, IntPtr p) { list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  public static string Text(IntPtr h) { StringBuilder sb = new StringBuilder(256); GetWindowTextW(h, sb, 256); return sb.ToString(); }
  public static string Cls(IntPtr h) { StringBuilder sb = new StringBuilder(256); GetClassNameW(h, sb, 256); return sb.ToString(); }
}
'@
Add-Type -TypeDefinition $sig
[void][Isl]::SetProcessDPIAware()

if (-not $OutDir) { $OutDir = Join-Path $env:TEMP ('island_' + [Guid]::NewGuid().ToString('N').Substring(0,6)) }
New-Item -ItemType Directory -Force $OutDir | Out-Null

$p = Get-Process Keyworld -ErrorAction Stop
for ($try = 0; $try -lt 3; $try++) { foreach ($pt in 8761, 8762) { try { Invoke-WebRequest "http://127.0.0.1:$pt/bubble" -UseBasicParsing -TimeoutSec 3 | Out-Null; break } catch { } }; Start-Sleep -Milliseconds 800; $found = $false; foreach ($h in [Isl]::TopLevel([uint32]$p.Id)) { $r0 = New-Object Isl+RECT; [void][Isl]::GetWindowRect($h, [ref]$r0); if (($r0.R - $r0.L) -lt 300) { continue }; foreach ($c in [Isl]::Children($h)) { if ([Isl]::Text($c) -eq $Button) { $found = $true; break } }; if ($found) { break } }; if ($found) { break } }
$shots = @()

# 找气泡窗口：属于本进程、尺寸约 704x760（200% DPI），且能找到一个同名按钮
$bubble = [IntPtr]::Zero; $btn = [IntPtr]::Zero
foreach ($h in [Isl]::TopLevel([uint32]$p.Id)) {
  $r = New-Object Isl+RECT; [void][Isl]::GetWindowRect($h, [ref]$r)
  $w = $r.R - $r.L; $hh = $r.B - $r.T
  if ($w -lt 300 -or $hh -lt 300) { continue }
  foreach ($c in [Isl]::Children($h)) {
    if ([Isl]::Text($c) -eq $Button) { $bubble = $h; $btn = $c; break }
  }
  if ($bubble -ne [IntPtr]::Zero) { break }
}
if ($bubble -eq [IntPtr]::Zero) {
  foreach ($h in [Isl]::TopLevel([uint32]$p.Id)) { $r = New-Object Isl+RECT; [void][Isl]::GetWindowRect($h, [ref]$r); "-- win $h $($r.R-$r.L)x$($r.B-$r.T) cls=$([Isl]::Cls($h)) text=$([Isl]::Text($h))"; foreach ($c in [Isl]::Children($h)) { "     child cls=$([Isl]::Cls($c)) text=$([Isl]::Text($c))" } }
  throw "没找到带「$Button」按钮的气泡窗口" }

$br = New-Object Isl+RECT; [void][Isl]::GetWindowRect($bubble, [ref]$br)
$bw = $br.R - $br.L; $bh = $br.B - $br.T
$crc = New-Object Isl+RECT; [void][Isl]::GetWindowRect($btn, [ref]$crc)
"bubble=$bubble ${bw}x${bh} at $($br.L),$($br.T); button at $($crc.L),$($crc.T) $($crc.R-$crc.L)x$($crc.B-$crc.T)"

$cw = $crc.R - $crc.L; $ch = $crc.B - $crc.T
$mx = 70
$capX = $crc.L - $mx; $capY = $crc.T - $mx; $capW = $cw + $mx * 2; $capH = $ch + $mx * 2
$lp = [IntPtr]([int](($ch / 2) -shl 16) -bor [int]($cw / 2))

[void][Isl]::PostMessage($btn, 0x0201, [IntPtr]1, $lp)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
for ($i = 0; $i -lt $Frames; $i++) {
  $bmp = New-Object System.Drawing.Bitmap $capW, $capH
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($capX, $capY, 0, 0, (New-Object System.Drawing.Size $capW, $capH))
  $g.Dispose()
  $ms = [int]$sw.ElapsedMilliseconds
  $file = Join-Path $OutDir ("f{0:d2}_{1}ms.png" -f $i, $ms)
  $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  $shots += @{ file = $file; ms = $ms }
  if ($i -eq 3) { [void][Isl]::PostMessage($btn, 0x0202, [IntPtr]0, $lp) }
  Start-Sleep -Milliseconds $StepMs
}
"frames: $($shots.Count) in $OutDir"
$shots | ForEach-Object { "{0} ms -> {1}" -f $_.ms, (Split-Path $_.file -Leaf) }



