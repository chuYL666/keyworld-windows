# 构建单文件安装程序 dist\Keyworld-Setup.exe
# 组成：Setup.cs 编译出来的 WinForms 向导 + 内嵌 payload（Keyworld.exe + app + 使用说明.txt）
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw '找不到 csc.exe' }

$stage = Join-Path $env:TEMP 'kwsetup_payload'
$payload = Join-Path $env:TEMP 'kw_payload.bin'
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $payload -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $stage | Out-Null

Push-Location $root
try {
  Copy-Item Keyworld.exe $stage -Force
  Copy-Item app.ico $stage -Force          # 托盘/快捷方式图标，放在 exe 同目录
  Copy-Item app $stage -Recurse -Force
  if (Test-Path 使用说明.txt) { Copy-Item 使用说明.txt $stage -Force }

  & powershell -NoProfile -ExecutionPolicy Bypass -File "build\setup\payload.ps1" -Source $stage -Out $payload
  if ($LASTEXITCODE -ne 0) { throw "打包内嵌资源失败：$LASTEXITCODE" }

  if (-not (Test-Path dist)) { New-Item -ItemType Directory dist | Out-Null }

  $resArg = "/resource:$payload,payload.bin"

  & $csc /nologo /target:winexe /out:dist\Keyworld-Setup.exe /win32icon:app.ico `
    /win32manifest:build\app.manifest `
    $resArg `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll `
    build\setup\Setup.cs
  if ($LASTEXITCODE -ne 0) { throw "编译失败：$LASTEXITCODE" }

  Get-Item dist\Keyworld-Setup.exe | Select-Object Name, Length, LastWriteTime
}
finally { Pop-Location }
