$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src  = Join-Path $PSScriptRoot 'IDShot_SysOCR.cs'
$outDir = Join-Path $root 'IDShot_SysOCR'
$out  = Join-Path $outDir 'IDShot.exe'
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Force }
$winrt = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll'
if (-not (Test-Path -LiteralPath $winrt)) { throw "missing $winrt" }
Add-Type -Path $src -ReferencedAssemblies @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll',$winrt) -OutputAssembly $out -OutputType WindowsApplication
Write-Output "built: $out"
Get-Item -LiteralPath $out | Select-Object Length, LastWriteTime
