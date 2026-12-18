[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$assets = Join-Path $root 'assets'
$tests = Join-Path $root 'tests'

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $framework 'csc.exe'
if (-not (Test-Path $csc)) { throw '找不到 .NET Framework 4.x 自带的 C# 编译器 (csc.exe)。' }

New-Item -ItemType Directory -Force -Path $dist | Out-Null

$exe = Join-Path $dist 'WirelessBatteryTray.exe'
$icon = Join-Path $assets 'app.ico'
$manifest = Join-Path $src 'app.manifest'
$sourceFiles = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })

$common = @(
    '/nologo', '/noconfig', '/platform:anycpu', '/optimize+', '/codepage:65001', '/utf8output',
    '/r:mscorlib.dll', '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll'
)

$appArgs = $common + @(
    '/target:winexe',
    ('/out:' + $exe),
    ('/win32icon:' + $icon),
    ('/win32manifest:' + $manifest)
) + $sourceFiles

Write-Host '正在编译 WirelessBatteryTray.exe ...'
$buildOutput = & $csc @appArgs 2>&1
if ($LASTEXITCODE -ne 0) {
    $buildOutput | ForEach-Object { Write-Host $_ }
    throw '主程序编译失败。'
}
if ($buildOutput) { $buildOutput | ForEach-Object { Write-Host $_ } }
Copy-Item -LiteralPath (Join-Path $src 'app.config') -Destination ($exe + '.config') -Force

if (-not $SkipTests) {
    $testSource = Join-Path $tests 'DriverTests.cs'
    if (Test-Path -LiteralPath $testSource) {
        $testExe = Join-Path $root 'tests\DriverTests.exe'
        $testFiles = @(
            (Join-Path $src 'Models.cs'),
            (Join-Path $src 'Logger.cs'),
            (Join-Path $src 'Json.cs'),
            (Join-Path $src 'AppSettings.cs'),
            (Join-Path $src 'Native.cs'),
            (Join-Path $src 'LogitechDriver.cs'),
            (Join-Path $src 'GameSirDriver.cs'),
            (Join-Path $src 'UnsupportedDeviceTracker.cs'),
            (Join-Path $src 'CompXProducts.cs'),
            (Join-Path $src 'CompXDriver.cs'),
            (Join-Path $src 'AulaDriver.cs'),
            (Join-Path $src 'BatteryScanner.cs'),
            $testSource
        )
        $testArgs = $common + @('/target:exe', ('/out:' + $testExe), '/main:WirelessBatteryTray.Tests.DriverTests') + $testFiles
        Write-Host '正在编译驱动测试 ...'
        $testOutput = & $csc @testArgs 2>&1
        if ($LASTEXITCODE -ne 0) {
            $testOutput | ForEach-Object { Write-Host $_ }
            throw '测试程序编译失败。'
        }
        & $testExe
        if ($LASTEXITCODE -ne 0) { throw '驱动测试失败。' }
    }
}

function Copy-WithUtf8Bom([string]$Source, [string]$Destination) {
    $text = [System.IO.File]::ReadAllText($Source, [System.Text.Encoding]::UTF8)
    [System.IO.File]::WriteAllText($Destination, $text, (New-Object System.Text.UTF8Encoding($true)))
}

# Assemble the ready-to-run installation folder in dist\.
Copy-WithUtf8Bom -Source (Join-Path $root 'Install.ps1') -Destination (Join-Path $dist 'Install.ps1')
Copy-WithUtf8Bom -Source (Join-Path $root 'Uninstall.ps1') -Destination (Join-Path $dist 'Uninstall.ps1')
Copy-WithUtf8Bom -Source (Join-Path $root 'SetupWizard.ps1') -Destination (Join-Path $dist 'SetupWizard.ps1')
Copy-WithUtf8Bom -Source (Join-Path $root 'ErrorReport.ps1') -Destination (Join-Path $dist 'ErrorReport.ps1')
foreach ($name in @('安装.cmd', '卸载.cmd', 'README.md', 'LICENSE', 'LICENSES.md')) {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination (Join-Path $dist $name) -Force
}
$distShots = Join-Path $dist 'screenshots'
New-Item -ItemType Directory -Force -Path $distShots | Out-Null
foreach ($shot in @('preview-live.png', 'tray-actual.png', 'tray-device-icons.png', 'tray-menu.png', 'setup-wizard.png')) {
    $candidate = Join-Path $root ('screenshots\' + $shot)
    if (Test-Path -LiteralPath $candidate) {
        Copy-Item -LiteralPath $candidate -Destination (Join-Path $distShots $shot) -Force
    }
}
$distAssets = Join-Path $dist 'assets'
New-Item -ItemType Directory -Force -Path $distAssets | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'assets\app.png') -Destination (Join-Path $distAssets 'app.png') -Force

Write-Host ''
Write-Host ('构建完成：' + $exe)
Get-Item -LiteralPath $exe | Select-Object Name, Length, LastWriteTime | Format-List
