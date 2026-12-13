# 用系统自带 .NET Framework 编译器构建 Keyworld.exe，不需要 .NET SDK 或 Visual Studio。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw '找不到 csc.exe' }

Push-Location $root
try {
  & $csc /nologo /target:winexe /out:Keyworld.exe /win32icon:app.ico `
    /win32manifest:build\app.manifest `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    src\Keyworld.cs
  if ($LASTEXITCODE -ne 0) { throw "编译失败：$LASTEXITCODE" }
  Get-Item Keyworld.exe
}
finally { Pop-Location }
