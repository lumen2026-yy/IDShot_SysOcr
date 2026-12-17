$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src  = Join-Path $PSScriptRoot 'IDShot_SysOCR.cs'
$outDir = Join-Path $root 'IDShot_SysOCR'
$out  = Join-Path $outDir 'IDShot.exe'
$icon = Join-Path $PSScriptRoot 'app.ico'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$winrt = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll'
if (-not (Test-Path -LiteralPath $csc)) { throw "missing $csc" }
if (-not (Test-Path -LiteralPath $icon)) { throw "missing $icon" }
if (-not (Test-Path -LiteralPath $winrt)) { throw "missing $winrt" }
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Force }
$cargs = @(
    '/nologo', '/target:winexe', '/optimize+',
    ('/out:' + $out),
    ('/win32icon:' + $icon),
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Web.Extensions.dll',
    ('/reference:' + $winrt),
    $src
)
& $csc @cargs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
Write-Output "built: $out"
Get-Item -LiteralPath $out | Select-Object Length, LastWriteTime
