param([Parameter(Mandatory=$true)][string]$Source, [Parameter(Mandatory=$true)][string]$Out)

# 把待安装的文件打成一个极简容器，安装器自己解析，不依赖 zip 库：
#   "KWPACK01" | int32 文件数 | 每项: int32 名称字节数, 名称(UTF8, 用 / 分隔), int64 数据长度, 数据
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path -LiteralPath $Source).Path.TrimEnd('\')
$files = Get-ChildItem -LiteralPath $src -Recurse -File | Sort-Object FullName
if ($files.Count -eq 0) { throw "没有可打包的文件：$src" }

$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
  $bw.Write([System.Text.Encoding]::ASCII.GetBytes('KWPACK01'))
  $bw.Write([int32]$files.Count)
  foreach ($f in $files) {
    $rel = $f.FullName.Substring($src.Length).TrimStart('\').Replace('\', '/')
    $nameBytes = [System.Text.Encoding]::UTF8.GetBytes($rel)
    $bw.Write([int32]$nameBytes.Length)
    $bw.Write($nameBytes)
    $bw.Write([int64]$f.Length)
    $bw.Write([System.IO.File]::ReadAllBytes($f.FullName))
  }
}
finally {
  $bw.Flush()
  $bw.Close()
}

$len = (Get-Item -LiteralPath $Out).Length
"payload: $($files.Count) 个文件, $len 字节 -> $Out"
