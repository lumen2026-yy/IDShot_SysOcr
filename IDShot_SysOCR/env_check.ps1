param(
    [switch]$Pause,
    [switch]$SimMissing,
    [int]$SimBuild = 0,
    [string]$SimArch = ""
)
# ============================================================
# 身份证截图（系统 OCR 版）· 运行环境检测脚本
# 作用：检测本机是否具备 Windows 自带中文 OCR；若没有，提示
#       应下载哪个版本（架构 / 系统版本）的离线 OCR 语言包。
# 无需管理员也可运行；以管理员运行可额外读取能力安装状态。
# ============================================================
# ============================================================
# 桌面路径拦截：本脚本及其所在目录禁止出现在桌面（含任意名为 Desktop / 桌面 的目录）
# 命中时仅打印警告并退出，不生成任何文件。
# ============================================================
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
    Write-Host "警告，禁止当前路径启动。"
    if ($Pause) { Write-Host ""; try { Read-Host "按回车键关闭窗口" | Out-Null } catch { } }
    exit 1
}

$ErrorActionPreference = 'SilentlyContinue'
$lines = New-Object System.Collections.ArrayList
function Say([string]$t = "") { [void]$lines.Add($t); Write-Host $t }

Say "======================================================================"
Say " 身份证截图（系统 OCR 版）· 运行环境检测"
Say (" 检测时间：" + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
Say "======================================================================"
Say ""

# ---------- 1. 系统基本信息 ----------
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

$realBuild = $build
if ($SimBuild -gt 0) { $build = $SimBuild; $arch = $SimArch }
elseif ($SimArch -ne "") { $arch = $SimArch }

$winName = $buildNames[[int]$build]
if (-not $winName) {
    if ($build -ge 22000) { $winName = "Windows 11（未知版本，Build $build）" }
    else { $winName = "Windows 10（未知版本，Build $build）" }
}

$isAdmin = $false
try {
    $wi = [Security.Principal.WindowsIdentity]::GetCurrent()
    $wp = New-Object Security.Principal.WindowsPrincipal($wi)
    $isAdmin = $wp.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
} catch { }

Say "【一、系统信息】"
Say ("  操作系统    ：" + $winName + "（DisplayVersion=" + $dispVer + "，Build " + $build + "." + $ubr + "）")
Say ("  系统架构    ：" + $archNote + "（" + $rawArch + "）")
Say ("  界面语言    ：" + (Get-UICulture).Name + "    区域格式：" + (Get-WinSystemLocale).Name)
Say ("  当前权限    ：" + $(if ($isAdmin) { "管理员" } else { "普通用户（能力状态查询会跳过，不影响结论）" }))
if ($SimBuild -gt 0 -or $SimArch -ne "") { Say ("  [调试] 使用了模拟参数：Build=" + $build + "，架构=" + $arch) }
Say ""

# ---------- 2. 系统 OCR 现状 ----------
Say "【二、系统 OCR 现状】"
$langs = @()
$ocrApiOk = $true
try {
    [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime] | Out-Null
    $langs = @([Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | ForEach-Object { [string]$_.LanguageTag })
} catch { $ocrApiOk = $false }

if (-not $ocrApiOk) {
    Say "  Windows.Media.Ocr 接口不可用（系统过旧？本程序需要 Windows 10 1507 及以上）。"
} else {
    $zhLangs = @($langs | Where-Object { $_ -like 'zh*' })
    if ($langs.Count -eq 0) { Say "  已安装的 OCR 识别语言：（无）" }
    else { Say ("  已安装的 OCR 识别语言：" + ($langs -join "、")) }
    Say ("  中文 OCR（zh-Hans-CN）：" + $(if ($zhLangs.Count -gt 0) { "已可用" } else { "不可用" }))
}
$hasZh = $false
if ($ocrApiOk -and (@($langs | Where-Object { $_ -like 'zh*' }).Count -gt 0)) { $hasZh = $true }
if ($SimMissing) { $hasZh = $false; Say "  [调试] 已强制按「缺少中文 OCR 语言包」处理" }

$capOcrState = ""
$capBasicState = ""
if ($isAdmin) {
    try {
        $capOcr = Get-WindowsCapability -Online -Name 'Language.OCR~~~zh-CN~0.0.1.0' | Select-Object -First 1
        if ($capOcr) { $capOcrState = [string]$capOcr.State } else { $capOcrState = "未找到该能力项" }
        $capBasic = Get-WindowsCapability -Online -Name 'Language.Basic~~~zh-CN~0.0.1.0' | Select-Object -First 1
        if ($capBasic) { $capBasicState = [string]$capBasic.State } else { $capBasicState = "未找到该能力项" }
        Say ("  能力 Language.OCR~~~zh-CN~0.0.1.0   ：" + $capOcrState)
        Say ("  能力 Language.Basic~~~zh-CN~0.0.1.0 ：" + $capBasicState)
    } catch {
        Say "  能力状态查询失败（不影响结论）。"
    }
} else {
    Say "  能力项安装状态：需管理员权限才能查询（不影响结论）。"
}
Say ""

# ---------- 3. 结论与下载指引 ----------
Say "【三、结论】"
if ($hasZh) {
    Say "  本机已具备系统中文 OCR（zh-Hans-CN），无需下载离线包。"
    Say "  直接双击同目录下的 IDShot.exe 使用即可。"
} else {
    Say "  本机缺少中文 OCR 识别组件，需要离线安装后才能按姓名保存文件。"
    Say ""
    Say "  ── 需要下载的离线 OCR 包 ──────────────────────────────────────────"
    Say ("   组件名称   ：Language Features (OCR) — 中文(简体) / zh-CN")
    Say ("   对应系统   ：" + $winName + "（Build " + $build + "）")
    Say ("   架构       ：" + $arch)
    Say ("   文件名形如 ：Microsoft-Windows-LanguageFeatures-OCR-zh-cn-Package~31bf3856ad364e35~" + $arch + "~~.cab")
    Say ""
    Say "   获取途径 A（推荐）：打开 Microsoft Update Catalog"
    Say "       https://www.catalog.update.microsoft.com"
    Say "       搜索「Language Features OCR zh-cn」，在结果中选："
    Say ("       · 产品/系统匹配「" + $winName + "」")
    Say ("       · 架构为 " + $arch + " 的那一条 .cab 下载")
    Say "   获取途径 B：Windows 企业版/教育版【Features on Demand（按需功能）ISO】"
    Say "       解压 ISO 后进入「Languages and Optional Features」目录，"
    Say "       取文件名与上面一致的 .cab（以及依赖包，见下）"
    Say "   ─────────────────────────────────────────────────────────────────"
    if ($capBasicState -and ($capBasicState -ne "Installed")) {
        Say ""
        Say "   ⚠ 额外依赖：系统尚未安装中文基础语言包（Language.Basic~~~zh-CN 状态为 " + $capBasicState + "）。"
        Say ("     请同时下载：Microsoft-Windows-LanguageFeatures-Basic-zh-cn-Package~31bf3856ad364e35~" + $arch + "~~.cab")
        Say "     （缺失它时单独装 OCR 会报依赖不满足）。"
    }
    Say ""
    Say "  ── 安装步骤（以管理员身份打开命令提示符）──────────────────────────"
    Say "   1. 把下载到的 .cab 文件【不要解压】复制到同一目录，例如 D:\ocrpkg"
    Say "   2. 执行："
    Say "      DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\ocrpkg /LimitAccess"
    Say "      （若同时下载了基础语言包，也放在 D:\ocrpkg 里一起安装）"
    Say "   3. 重新运行本检测脚本，看到「中文 OCR（zh-Hans-CN）：已可用」后即可使用 IDShot.exe"
    Say ""
    Say "   备选：若目标机可临时联网，无需下载，直接（管理员）执行："
    Say "      DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0"
}
Say ""
Say "======================================================================"

# ---------- 4. 保存报告 ----------
$reportPath = ""
try {
    $dir = $PSScriptRoot
    if (-not $dir) { $dir = Split-Path -Parent $MyInvocation.MyCommand.Path }
    if (-not $dir) { $dir = $env:TEMP }
    $reportPath = Join-Path $dir "环境检测报告.txt"
    $lines | Out-File -FilePath $reportPath -Encoding UTF8 -Force
} catch {
    try {
        $reportPath = Join-Path $env:TEMP "环境检测报告.txt"
        $lines | Out-File -FilePath $reportPath -Encoding UTF8 -Force
    } catch { $reportPath = "" }
}
if ($reportPath) { Write-Host ("检测报告已保存：" + $reportPath) }

if ($Pause) {
    Write-Host ""
    try { Read-Host "按回车键关闭窗口" | Out-Null } catch { }
}
