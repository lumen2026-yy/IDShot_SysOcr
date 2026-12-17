param(
    [switch]$Pause,
    [switch]$SimMissing,
    [int]$SimBuild = 0,
    [string]$SimArch = ""
)
# IDShot (System OCR edition) environment check: system OCR and offline language pack requirements
# Desktop path guard: exit if located in a Desktop directory or a path containing a Desktop/桌面 segment
function Test-DesktopNamedPath([string]$p) {
    if ([string]::IsNullOrEmpty($p)) { return $false }
    foreach ($seg in ($p -split '[\\/]+')) {
        $t = $seg.Trim().TrimEnd('.', ' ')
        if ($t -eq '') { continue }
        if ($t -ieq 'Desktop' -or $t -eq '桌面') { return $true }
    }
    return $false
}
$scriptDir = $PSScriptRoot
if (-not $scriptDir) { try { $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path } catch { } }
$scriptBlocked = Test-DesktopNamedPath $scriptDir
if (-not $scriptBlocked) {
    foreach ($d in @([Environment]::GetFolderPath('DesktopDirectory'), [Environment]::GetFolderPath('CommonDesktopDirectory'))) {
        if ([string]::IsNullOrEmpty($d) -or [string]::IsNullOrEmpty($scriptDir)) { continue }
        $dd = $d.TrimEnd('\', '/'); $sd = $scriptDir.TrimEnd('\', '/')
        if ($sd -ieq $dd -or $sd.StartsWith($dd + '\', [StringComparison]::OrdinalIgnoreCase)) { $scriptBlocked = $true; break }
    }
}
if ($scriptBlocked) {
    Write-Host "ILLEGAL PATH - Launching from this path is disabled." -ForegroundColor Red
    if ($Pause) { Write-Host ""; try { Read-Host "Press Enter to close this window" | Out-Null } catch { } }
    exit 1
}

$ErrorActionPreference = 'SilentlyContinue'
$lines = New-Object System.Collections.ArrayList
function Say([string]$t = "") { [void]$lines.Add($t); Write-Host $t }

Say "======================================================================"
Say " IDShot (System OCR edition) - Environment Check"
Say (" Time: " + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
Say "======================================================================"
Say ""

# ---------- 1. System information ----------
$cv = $null
try { $cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' } catch { }
$build = 0
if ($cv -and $cv.CurrentBuild) { $build = [int]$cv.CurrentBuild }
$ubr = 0
if ($cv -and $cv.UBR) { $ubr = [int]$cv.UBR }
$dispVer = ""
if ($cv) {
    if ($cv.DisplayVersion) { $dispVer = [string]$cv.DisplayVersion }
    elseif ($cv.ReleaseId) { $dispVer = [string]$cv.ReleaseId }
}

$buildNames = @{
    10240 = 'Windows 10 1507'; 10586 = 'Windows 10 1511'; 14393 = 'Windows 10 1607'; 15063 = 'Windows 10 1703';
    16299 = 'Windows 10 1709'; 17134 = 'Windows 10 1803'; 17763 = 'Windows 10 1809 / LTSC 2019'; 18362 = 'Windows 10 1903';
    18363 = 'Windows 10 1909'; 19041 = 'Windows 10 2004'; 19042 = 'Windows 10 20H2'; 19043 = 'Windows 10 21H1';
    19044 = 'Windows 10 21H2 / LTSC 2021'; 19045 = 'Windows 10 22H2';
    22000 = 'Windows 11 21H2'; 22621 = 'Windows 11 22H2'; 22631 = 'Windows 11 23H2'; 26100 = 'Windows 11 24H2'; 26200 = 'Windows 11 25H2'
}

$rawArch = $env:PROCESSOR_ARCHITECTURE
if (($rawArch -eq 'x86') -and $env:PROCESSOR_ARCHITEW6432) { $rawArch = $env:PROCESSOR_ARCHITEW6432 }
$arch = switch ($rawArch.ToUpperInvariant()) {
    'AMD64' { 'amd64' }
    'ARM64' { 'arm64' }
    'X86'   { 'x86' }
    default { ([string]$rawArch).ToLowerInvariant() }
}
$archNote = $arch

if ($SimBuild -gt 0) { $build = $SimBuild; $arch = $SimArch }
elseif ($SimArch -ne "") { $arch = $SimArch }

$winName = $buildNames[[int]$build]
if (-not $winName) {
    if ($build -ge 22000) { $winName = "Windows 11 (unknown version, Build $build)" }
    else { $winName = "Windows 10 (unknown version, Build $build)" }
}

$isAdmin = $false
try {
    $wi = [Security.Principal.WindowsIdentity]::GetCurrent()
    $wp = New-Object Security.Principal.WindowsPrincipal($wi)
    $isAdmin = $wp.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
} catch { }

Say "[1] System"
Say ("  OS            : " + $winName + " (DisplayVersion=" + $dispVer + ", Build " + $build + "." + $ubr + ")")
Say ("  Architecture  : " + $archNote + " (" + $rawArch + ")")
Say ("  UI language   : " + (Get-UICulture).Name + "    Region: " + (Get-WinSystemLocale).Name)
Say ("  Privilege     : " + $(if ($isAdmin) { "Administrator" } else { "Standard user (capability query skipped, no impact on result)" }))
if ($SimBuild -gt 0 -or $SimArch -ne "") { Say ("  [debug] simulated: Build=" + $build + ", arch=" + $arch) }
Say ""

# ---------- 2. System OCR status ----------
Say "[2] System OCR"
$langs = @()
$ocrApiOk = $true
try {
    [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime] | Out-Null
    $langs = @([Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | ForEach-Object { [string]$_.LanguageTag })
} catch { $ocrApiOk = $false }

if (-not $ocrApiOk) {
    Say "  Windows.Media.Ocr API is not available (OS too old? Windows 10 1507 or later is required)."
} else {
    $zhLangs = @($langs | Where-Object { $_ -like 'zh*' })
    if ($langs.Count -eq 0) { Say "  Installed OCR languages: (none)" }
    else { Say ("  Installed OCR languages: " + ($langs -join ", ")) }
    Say ("  Chinese OCR (zh-Hans-CN): " + $(if ($zhLangs.Count -gt 0) { "available" } else { "not available" }))
}
$hasZh = $false
if ($ocrApiOk -and (@($langs | Where-Object { $_ -like 'zh*' }).Count -gt 0)) { $hasZh = $true }
if ($SimMissing) { $hasZh = $false; Say "  [debug] forced to treat Chinese OCR language pack as missing" }

$capOcrState = ""
$capBasicState = ""
if ($isAdmin) {
    try {
        $capOcr = Get-WindowsCapability -Online -Name 'Language.OCR~~~zh-CN~0.0.1.0' | Select-Object -First 1
        if ($capOcr) { $capOcrState = [string]$capOcr.State } else { $capOcrState = "capability not found" }
        $capBasic = Get-WindowsCapability -Online -Name 'Language.Basic~~~zh-CN~0.0.1.0' | Select-Object -First 1
        if ($capBasic) { $capBasicState = [string]$capBasic.State } else { $capBasicState = "capability not found" }
        Say ("  Capability Language.OCR~~~zh-CN~0.0.1.0   : " + $capOcrState)
        Say ("  Capability Language.Basic~~~zh-CN~0.0.1.0 : " + $capBasicState)
    } catch {
        Say "  Capability query failed (no impact on result)."
    }
} else {
    Say "  Capability state: requires Administrator to query (no impact on result)."
}
Say ""

# ---------- 3. Conclusion and download guidance ----------
Say "[3] Result"
if ($hasZh) {
    Say "  System Chinese OCR (zh-Hans-CN) is available. No offline package is needed."
    Say "  Run IDShot.exe in this folder to start."
} else {
    Say "  Chinese OCR is missing on this machine. Install the offline package before names can be recognized."
    Say ""
    Say "  -- Offline OCR package to download ----------------------------------"
    Say ("   Component    : Language Features (OCR) - Chinese (Simplified) / zh-CN")
    Say ("   Target OS    : " + $winName + " (Build " + $build + ")")
    Say ("   Architecture : " + $arch)
    Say ("   File name    : Microsoft-Windows-LanguageFeatures-OCR-zh-cn-Package~31bf3856ad364e35~" + $arch + "~~.cab")
    Say ""
    Say "   Option A (recommended): Microsoft Update Catalog"
    Say "       https://www.catalog.update.microsoft.com"
    Say "       Search for 'Language Features OCR zh-cn' and pick the entry whose:"
    Say ("       - product matches '" + $winName + "'")
    Say ("       - architecture is " + $arch)
    Say "   Option B: Windows Enterprise/Education Features on Demand (FoD) ISO"
    Say "       Extract the ISO, open 'Languages and Optional Features', and take the .cab"
    Say "       with the same file name (plus dependency packages if listed below)."
    Say "   ---------------------------------------------------------------------"
    if ($capBasicState -and ($capBasicState -ne "Installed")) {
        Say ""
        Say "   NOTE: Chinese base language pack is missing (Language.Basic~~~zh-CN state: " + $capBasicState + ")."
        Say ("   Also download: Microsoft-Windows-LanguageFeatures-Basic-zh-cn-Package~31bf3856ad364e35~" + $arch + "~~.cab")
        Say "   (Installing OCR alone will fail with unmet dependency without it.)"
    }
    Say ""
    Say "  -- Installation steps (run in an elevated Command Prompt) -----------"
    Say "   1. Copy the downloaded .cab files (do NOT extract) into one folder, e.g. D:\ocrpkg"
    Say "   2. Run:"
    Say "      DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\ocrpkg /LimitAccess"
    Say "      (put the base language pack, if downloaded, into D:\ocrpkg as well)"
    Say "   3. Run this check script again; once it shows 'Chinese OCR (zh-Hans-CN): available', start IDShot.exe"
    Say ""
    Say "   Alternative: if the machine can be online temporarily, skip the download and run:"
    Say "      DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0"
}
Say ""
Say "======================================================================"

# ---------- 4. Save report ----------
$reportPath = ""
try {
    $dir = $PSScriptRoot
    if (-not $dir) { $dir = Split-Path -Parent $MyInvocation.MyCommand.Path }
    if (-not $dir) { $dir = $env:TEMP }
    $reportPath = Join-Path $dir "env_check_report.txt"
    $lines | Out-File -FilePath $reportPath -Encoding UTF8 -Force
} catch {
    try {
        $reportPath = Join-Path $env:TEMP "env_check_report.txt"
        $lines | Out-File -FilePath $reportPath -Encoding UTF8 -Force
    } catch { $reportPath = "" }
}
if ($reportPath) { Write-Host ("Report saved to: " + $reportPath) }

if ($Pause) {
    Write-Host ""
    try { Read-Host "Press Enter to close this window" | Out-Null } catch { }
}
