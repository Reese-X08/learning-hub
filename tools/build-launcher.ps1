param([string]$Version = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Version) {
  $Version = (Get-Content (Join-Path $root 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json).version
}
if ($Version -notmatch '^(\d+\.\d+\.\d+)(?:[-+].*)?$') { throw "无法识别的版本号 $Version" }
$numeric = $Matches[1] + '.0'
$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw '需要 Windows 的 .NET Framework 4.x C# 编译器。' }
$exe = Join-Path $root '学习中心.exe'
$icon = Join-Path $root 'public\icon.ico'
$src = Join-Path $root 'windows\Launcher.cs'
$info = Join-Path $env:TEMP ("LearningHub-" + [guid]::NewGuid().ToString('N') + ".cs")
try {
  ('[assembly: System.Reflection.AssemblyVersion("' + $numeric + '")]') | Set-Content -LiteralPath $info -Encoding UTF8
  & $csc /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /warnaserror+ /reference:System.Windows.Forms.dll /reference:System.Runtime.Serialization.dll "/win32icon:$icon" "/out:$exe" $src $info
  if ($LASTEXITCODE -ne 0) { throw "编译学习中心.exe 失败 ($LASTEXITCODE)" }
  Write-Host "已生成 $exe (v$Version)"
} finally {
  Remove-Item -LiteralPath $info -Force -ErrorAction SilentlyContinue
}
