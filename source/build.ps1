$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src  = Join-Path $PSScriptRoot 'IDShot.cs'
$out  = Join-Path $root 'IDShot\IDShot.exe'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Force }
Add-Type -Path $src -ReferencedAssemblies @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll') -OutputAssembly $out -OutputType WindowsApplication
Write-Output "built: $out"
Get-Item -LiteralPath $out | Select-Object Length, LastWriteTime
