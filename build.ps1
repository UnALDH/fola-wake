# ==============================================================================
# FolaWake 零依赖一键构建脚本（兼容 Windows PowerShell 5.1 与 PowerShell 7+）
# 无需 Visual Studio 或 .NET SDK，直接调用 Windows 10/11 内置的 .NET 4.x csc.exe
# 产出：dist\FolaWake.exe（单文件无黑框托盘程序） + dist\config.json（保留已有用户配置）
# ==============================================================================

param(
    [switch]$StopExisting
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
$distDir = Join-Path $root 'dist'
$icoPath = Join-Path $root 'assets\fola-wake.ico'
$manifestPath = Join-Path $root 'assets\FolaWake.exe.manifest'

# 1. 校验 AssemblyInfo.cs 与 plugin.json 版本一致性
$asmInfoPath = Join-Path $srcDir 'AssemblyInfo.cs'
$pluginJsonPath = Join-Path $root 'plugin.json'
if ((Test-Path $asmInfoPath) -and (Test-Path $pluginJsonPath)) {
    $asmText = Get-Content -LiteralPath $asmInfoPath -Raw -Encoding UTF8
    $pluginObj = Get-Content -LiteralPath $pluginJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $asmVerMatch = [System.Text.RegularExpressions.Regex]::Match($asmText, 'AssemblyVersion\("([0-9]+\.[0-9]+\.[0-9]+)(?:\.[0-9]+)?"\)')
    $fileVerMatch = [System.Text.RegularExpressions.Regex]::Match($asmText, 'AssemblyFileVersion\("([0-9]+\.[0-9]+\.[0-9]+)(?:\.[0-9]+)?"\)')
    if (-not $asmVerMatch.Success -or -not $fileVerMatch.Success) {
        throw "无法从 src\AssemblyInfo.cs 解析 AssemblyVersion / AssemblyFileVersion。"
    }
    $asmVer3 = $asmVerMatch.Groups[1].Value
    $fileVer3 = $fileVerMatch.Groups[1].Value
    $pluginVer = [string]$pluginObj.version
    if (($asmVer3 -ne $pluginVer) -or ($fileVer3 -ne $pluginVer)) {
        throw "版本不一致！plugin.json=$($pluginVer), AssemblyVersion=$($asmVer3), AssemblyFileVersion=$($fileVer3)。请同步后再构建。"
    }
    Write-Host "[Check] 版本一致性校验通过: v$pluginVer" -ForegroundColor DarkGray
}

# 2. 检查输出目标是否被运行中的 FolaWake.exe 占用
$outExe = Join-Path $distDir 'FolaWake.exe'
$runningProcs = @(Get-Process -Name 'FolaWake' -ErrorAction SilentlyContinue)
if ($runningProcs.Count -gt 0) {
    $lockingProcs = @()
    foreach ($p in $runningProcs) {
        $procPath = $null
        try { $procPath = $p.MainModule.FileName } catch { }
        if ((-not $procPath) -or ($procPath -ieq $outExe)) {
            $lockingProcs += $p
        }
    }
    if ($lockingProcs.Count -gt 0) {
        $pids = ($lockingProcs | ForEach-Object { $_.Id }) -join ', '
        if ($StopExisting) {
            Write-Host "[Build] 正在停止占用中的 FolaWake 进程 (PID: $pids) ..." -ForegroundColor Yellow
            foreach ($p in $lockingProcs) {
                try {
                    Stop-Process -Id $p.Id -Force -ErrorAction Stop
                } catch {
                    throw "无法停止 FolaWake 进程 (PID $($p.Id)): $($_.Exception.Message)"
                }
            }
            Start-Sleep -Milliseconds 600
        } else {
            throw "检测到正在运行的 FolaWake.exe (PID: $pids) 正在占用输出文件。请先从系统托盘退出 FolaWake，或运行 .\build.ps1 -StopExisting 自动停止后再编译。"
        }
    }
}

# 3. 定位 Windows 内置 .NET Framework 4.x csc.exe
$fwDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fwDir 'csc.exe'))) {
    $fwDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $fwDir 'csc.exe'
if (-not (Test-Path $csc)) {
    throw "未找到 Windows 内置的 csc.exe (.NET Framework 4.x)。"
}

function Resolve-FrameworkDll {
    param([string[]]$Candidates, [string]$Label)
    foreach ($p in $Candidates) {
        if ($p -and (Test-Path $p)) { return $p }
    }
    throw "未找到必需的 .NET Framework 程序集: $Label"
}

$gacRoot = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
$speechCandidates = @(
    (Join-Path $gacRoot 'System.Speech\v4.0_4.0.0.0__31bf3856ad364e35\System.Speech.dll'),
    (Join-Path $fwDir 'System.Speech.dll')
)
# 兼容 32 位 Windows：ProgramFiles(x86) 可能为空，安全跳过防 Join-Path 崩溃
$pf86 = ${env:ProgramFiles(x86)}
if (-not [string]::IsNullOrWhiteSpace($pf86)) {
    $speechCandidates += (Join-Path $pf86 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\System.Speech.dll')
    $speechCandidates += (Join-Path $pf86 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2\System.Speech.dll')
}
$speechDll = Resolve-FrameworkDll $speechCandidates 'System.Speech.dll'

$wpfDir = Join-Path $fwDir 'WPF'
$uiaClientDll = Resolve-FrameworkDll @(
    (Join-Path $wpfDir 'UIAutomationClient.dll'),
    (Join-Path $gacRoot 'UIAutomationClient\v4.0_4.0.0.0__31bf3856ad364e35\UIAutomationClient.dll')
) 'UIAutomationClient.dll'

$uiaTypesDll = Resolve-FrameworkDll @(
    (Join-Path $wpfDir 'UIAutomationTypes.dll'),
    (Join-Path $gacRoot 'UIAutomationTypes\v4.0_4.0.0.0__31bf3856ad364e35\UIAutomationTypes.dll')
) 'UIAutomationTypes.dll'

$winBaseDll = Resolve-FrameworkDll @(
    (Join-Path $wpfDir 'WindowsBase.dll'),
    (Join-Path $gacRoot 'WindowsBase\v4.0_4.0.0.0__31bf3856ad364e35\WindowsBase.dll')
) 'WindowsBase.dll'

$webExtDll = Resolve-FrameworkDll @(
    (Join-Path $fwDir 'System.Web.Extensions.dll'),
    (Join-Path $gacRoot 'System.Web.Extensions\v4.0_4.0.0.0__31bf3856ad364e35\System.Web.Extensions.dll')
) 'System.Web.Extensions.dll'

if (-not (Test-Path $distDir)) {
    New-Item -ItemType Directory -Path $distDir | Out-Null
}

$sources = Get-ChildItem -Path $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/debug-',
    '/warn:4',
    '/warnaserror',
    '/codepage:65001',
    '/utf8output',
    "`"/out:$outExe`"",
    "`"/r:$(Join-Path $fwDir 'System.dll')`"",
    "`"/r:$(Join-Path $fwDir 'System.Core.dll')`"",
    "`"/r:$(Join-Path $fwDir 'System.Drawing.dll')`"",
    "`"/r:$(Join-Path $fwDir 'System.Windows.Forms.dll')`"",
    "`"/r:$speechDll`"",
    "`"/r:$uiaClientDll`"",
    "`"/r:$uiaTypesDll`"",
    "`"/r:$winBaseDll`"",
    "`"/r:$webExtDll`""
)

if (Test-Path $icoPath) {
    $cscArgs += "`"/win32icon:$icoPath`""
}

if (Test-Path $manifestPath) {
    $cscArgs += "`"/win32manifest:$manifestPath`""
}

foreach ($s in $sources) {
    $cscArgs += "`"$s`""
}

$rspFile = Join-Path $distDir '.build.rsp'
[System.IO.File]::WriteAllLines($rspFile, $cscArgs, (New-Object System.Text.UTF8Encoding($true)))

Write-Host "[Build] 正在严格模式 (/warn:4 /warnaserror) 编译 FolaWake.exe ..." -ForegroundColor Cyan
try {
    & $csc /noconfig "@$rspFile"
    if ($LASTEXITCODE -ne 0) {
        throw "编译失败，退出码: $LASTEXITCODE"
    }
} finally {
    if (Test-Path $rspFile) { Remove-Item -LiteralPath $rspFile -Force -ErrorAction SilentlyContinue }
}

# 保留用户已有的 dist\config.json，仅在不存在时从根目录模板复制
$distConfig = Join-Path $distDir 'config.json'
if (-not (Test-Path $distConfig)) {
    Copy-Item -Path (Join-Path $root 'config.json') -Destination $distConfig -Force
}

$item = Get-Item $outExe
Write-Host "[Done] 编译成功 (0 错误 0 警告): $($item.FullName) ($([Math]::Round($item.Length / 1KB, 1)) KB)" -ForegroundColor Green
