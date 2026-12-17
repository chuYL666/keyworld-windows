# 打包便携版 dist\Keyworld-Windows.zip
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'dist\Keyworld-Windows.zip'
$stage = Join-Path $env:TEMP 'kwzip_stage'

Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $out -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $stage | Out-Null

Copy-Item (Join-Path $root 'Keyworld.exe') $stage -Force
Copy-Item (Join-Path $root 'app.ico') $stage -Force
Copy-Item (Join-Path $root 'app') $stage -Recurse -Force
foreach ($f in '使用说明.txt', 'README.md') {
  $p = Join-Path $root $f
  if (Test-Path $p) { Copy-Item $p $stage -Force }
}

Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $out -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
Get-Item $out | Select-Object Name, Length, LastWriteTime
