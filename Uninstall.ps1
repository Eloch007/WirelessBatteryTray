[CmdletBinding()]
param(
    [switch]$Quiet,
    [switch]$KeepData
)

$ErrorActionPreference = 'Continue'
$appName = '无线设备电量'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\WirelessBatteryTray'
$dataDir = Join-Path $env:LOCALAPPDATA 'WirelessBatteryTray'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) ($appName + '.lnk')
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WirelessBatteryTray'

if (-not $Quiet) {
    $answer = Read-Host "确定要卸载 $appName 吗？输入 Y 后按回车继续"
    if ($answer -notmatch '^[Yy]') {
        Write-Host '已取消卸载。'
        exit 0
    }
}

# Leave the folder before deleting it: a process cannot remove its current directory.
try { Set-Location -LiteralPath $env:TEMP } catch { }

$hardError = $false
$procs = @(Get-Process -Name 'WirelessBatteryTray' -ErrorAction SilentlyContinue)
if ($procs.Count -gt 0) {
    $procs | ForEach-Object { try { $_.CloseMainWindow() | Out-Null } catch { } }
    Start-Sleep -Milliseconds 400
    Get-Process -Name 'WirelessBatteryTray' -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}

try {
    if (Test-Path -LiteralPath $runKey) {
        Remove-ItemProperty -LiteralPath $runKey -Name 'WirelessBatteryTray' -ErrorAction SilentlyContinue
    }
} catch { $hardError = $true }

try {
    if (Test-Path -LiteralPath $shortcut) {
        Remove-Item -LiteralPath $shortcut -Force -ErrorAction Stop
    }
} catch { $hardError = $true }

try {
    if (Test-Path -LiteralPath $uninstallKey) {
        Remove-Item -LiteralPath $uninstallKey -Recurse -Force -ErrorAction Stop
    }
} catch { $hardError = $true }

if (-not $KeepData) {
    try {
        if (Test-Path -LiteralPath $dataDir) {
            Remove-Item -LiteralPath $dataDir -Recurse -Force -ErrorAction Stop
        }
    } catch { $hardError = $true }
}

try {
    if (Test-Path -LiteralPath $installDir) {
        Remove-Item -LiteralPath $installDir -Recurse -Force -ErrorAction Stop
    }
} catch {
    $hardError = $true
    # A file inside the folder (antivirus scan, Explorer preview) can keep it busy briefly.
    # Retry after two seconds in a hidden shell so the uninstaller can still finish now.
    try {
        $cmd = '/c ping -n 3 127.0.0.1 >nul & rmdir /s /q "' + $installDir + '"'
        Start-Process -FilePath $env:ComSpec -ArgumentList $cmd -WindowStyle Hidden | Out-Null
        $hardError = $false
    } catch { }
}

if (-not $Quiet) {
    if ($hardError) {
        Write-Host '卸载完成，但有少量文件或设置未能移除。你可以稍后再次运行卸载脚本。' -ForegroundColor Yellow
    } else {
        Write-Host '卸载完成。' -ForegroundColor Green
    }
}
