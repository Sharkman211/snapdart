#requires -Version 5.1
<#
.SYNOPSIS
  Build SnapDart.exe with the C# compiler that ships with .NET Framework 4.x.
  No SDK, NuGet package or network access is needed.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$candidates = @(
  (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
  (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$csc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) { throw '找不到 .NET Framework 4.x 的 csc.exe（Windows 10/11 默认自带）。' }

$srcDir = Join-Path $root 'src'
$outDir = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$out = Join-Path $outDir 'SnapDart.exe'
$icon = Join-Path $root 'assets\icon.ico'
$manifest = Join-Path $root 'app.manifest'
$sources = Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
$libDir = Join-Path $root 'lib'
$sharpRefs = Get-ChildItem -LiteralPath $libDir -Filter 'SharpDX*.dll' | Sort-Object Name | ForEach-Object { "/r:$($_.FullName)" }

$cscArgs = @(
  '/nologo',
  '/target:winexe',
  '/platform:anycpu',
  '/optimize+',
  '/debug-',
  '/codepage:65001',
  '/utf8output',
  '/r:System.dll',
  '/r:System.Core.dll',
  '/r:System.Drawing.dll',
  '/r:System.Windows.Forms.dll',
  '/r:System.Web.Extensions.dll',
  "/win32icon:$icon",
  "/win32manifest:$manifest",
  "/out:$out"
) + $sharpRefs + $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc.exe 编译失败（exit $LASTEXITCODE）" }
Copy-Item -Path (Join-Path $libDir 'SharpDX*.dll') -Destination $outDir -Force

$hash = (Get-FileHash -LiteralPath $out -Algorithm SHA256).Hash
Write-Host ("built: {0}  ({1:N0} bytes)" -f $out, (Get-Item -LiteralPath $out).Length)
Write-Host ("sha256: {0}" -f $hash)
