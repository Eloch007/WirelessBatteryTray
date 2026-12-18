[CmdletBinding()]
param(
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$version = '2.8.0'
$release = Join-Path $root 'release'
$stageRoot = Join-Path $root 'build\_package'

if (-not $SkipBuild) {
    & (Join-Path $root 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw '构建失败，未生成安装包。' }
}

foreach ($dir in @($release, $stageRoot)) {
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
}
New-Item -ItemType Directory -Force -Path $release, $stageRoot | Out-Null

$installStage = Join-Path $stageRoot 'install\无线设备电量'
New-Item -ItemType Directory -Force -Path (Join-Path $installStage 'screenshots'), (Join-Path $installStage 'assets') | Out-Null
$dist = Join-Path $root 'dist'
foreach ($name in @('WirelessBatteryTray.exe', 'WirelessBatteryTray.exe.config', 'Install.ps1', 'Uninstall.ps1',
        'SetupWizard.ps1', 'ErrorReport.ps1', '安装.cmd', '卸载.cmd', 'README.md', 'LICENSE', 'LICENSES.md')) {
    $source = Join-Path $dist $name
    if (-not (Test-Path -LiteralPath $source)) { throw "dist 缺少文件：$name" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $installStage $name) -Force
}
Copy-Item -LiteralPath (Join-Path $root 'assets\app.png') -Destination (Join-Path $installStage 'assets\app.png') -Force
foreach ($shot in @('preview-live.png', 'tray-actual.png', 'tray-device-icons.png', 'tray-menu.png', 'setup-wizard.png')) {
    Copy-Item -LiteralPath (Join-Path $root ('screenshots\' + $shot)) `
        -Destination (Join-Path $installStage ('screenshots\' + $shot)) -Force
}
$installZip = Join-Path $release ('WirelessBatteryTray-Setup-v' + $version + '.zip')
Compress-Archive -Path (Join-Path $stageRoot 'install\*') -DestinationPath $installZip -CompressionLevel Optimal

$sourceStage = Join-Path $stageRoot ('source\WirelessBatteryTray-' + $version)
New-Item -ItemType Directory -Force -Path $sourceStage, (Join-Path $sourceStage 'src'), (Join-Path $sourceStage 'tests'),
    (Join-Path $sourceStage 'tools'), (Join-Path $sourceStage 'assets'), (Join-Path $sourceStage 'screenshots') | Out-Null
foreach ($name in @('README.md', 'LICENSE', 'LICENSES.md', 'build.ps1', 'package.ps1', 'Install.ps1', 'Uninstall.ps1', 'SetupWizard.ps1', 'ErrorReport.ps1', '安装.cmd', '卸载.cmd')) {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination (Join-Path $sourceStage $name) -Force
}
foreach ($name in @('*.cs', 'app.manifest', 'app.config')) {
    Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter $name | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $sourceStage 'src') -Force
    }
}
Copy-Item -LiteralPath (Join-Path $root 'tests\DriverTests.cs') -Destination (Join-Path $sourceStage 'tests') -Force
Copy-Item -LiteralPath (Join-Path $root 'tools\make_icon.py') -Destination (Join-Path $sourceStage 'tools') -Force
foreach ($name in @('app.ico', 'app.png')) {
    Copy-Item -LiteralPath (Join-Path $root ('assets\' + $name)) -Destination (Join-Path $sourceStage 'assets') -Force
}
foreach ($shot in @('preview-live.png', 'tray-actual.png', 'tray-device-icons.png', 'tray-menu.png', 'setup-wizard.png')) {
    $candidate = Join-Path $root ('screenshots\' + $shot)
    if (Test-Path -LiteralPath $candidate) {
        Copy-Item -LiteralPath $candidate -Destination (Join-Path $sourceStage 'screenshots') -Force
    }
}
$sourceZip = Join-Path $release ('WirelessBatteryTray-Source-v' + $version + '.zip')
Compress-Archive -Path (Join-Path $stageRoot 'source\*') -DestinationPath $sourceZip -CompressionLevel Optimal

$hashLines = foreach ($zip in @($installZip, $sourceZip)) {
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $hash + '  ' + [System.IO.Path]::GetFileName($zip)
}
$hashLines | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding UTF8

Write-Host ''
Write-Host '打包完成：'
Get-ChildItem -LiteralPath $release | Select-Object Name, Length | Format-Table -AutoSize
Get-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt')
