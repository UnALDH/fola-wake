# ==============================================================================
# FolaWake 零依赖一键构建脚本（兼容 Windows PowerShell 5.1 与 PowerShell 7+）
# 无需 Visual Studio 或 .NET SDK，直接调用 Windows 10/11 内置的 .NET 4.x csc.exe
# 产出：dist\FolaWake.exe（单文件无黑框托盘程序） + dist\config.json
# ==============================================================================

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
$distDir = Join-Path $root 'dist'
$icoPath = Join-Path $root 'assets\fola-wake.ico'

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
$speechDll = Resolve-FrameworkDll @(
    (Join-Path $gacRoot 'System.Speech\v4.0_4.0.0.0__31bf3856ad364e35\System.Speech.dll'),
    (Join-Path $fwDir 'System.Speech.dll'),
    (Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\System.Speech.dll'),
    (Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2\System.Speech.dll')
) 'System.Speech.dll'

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

$outExe = Join-Path $distDir 'FolaWake.exe'
$sources = Get-ChildItem -Path $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/debug-',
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

foreach ($s in $sources) {
    $cscArgs += "`"$s`""
}

$rspFile = Join-Path $distDir '.build.rsp'
[System.IO.File]::WriteAllLines($rspFile, $cscArgs, [System.Text.UTF8Encoding]::new($true))

Write-Host "[Build] 正在编译 FolaWake.exe ..." -ForegroundColor Cyan
try {
    & $csc /noconfig "@$rspFile"
    if ($LASTEXITCODE -ne 0) {
        throw "编译失败，退出码: $LASTEXITCODE"
    }
} finally {
    if (Test-Path $rspFile) { Remove-Item -LiteralPath $rspFile -Force -ErrorAction SilentlyContinue }
}

Copy-Item -Path (Join-Path $root 'config.json') -Destination (Join-Path $distDir 'config.json') -Force

$item = Get-Item $outExe
Write-Host "[Done] 编译成功: $($item.FullName) ($([Math]::Round($item.Length / 1KB, 1)) KB)" -ForegroundColor Green
