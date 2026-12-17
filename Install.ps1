[CmdletBinding()]
param(
    [switch]$NoStart,
    [switch]$NoAutoStart,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$appName = '无线设备电量'
$exeName = 'WirelessBatteryTray.exe'
$version = '2.4.0'
$sourceDir = $PSScriptRoot
$sourceExe = Join-Path $sourceDir $exeName
$sourceConfig = $sourceExe + '.config'

if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "找不到 $exeName。请先把压缩包完整解压，再运行 安装.cmd。"
}
if (-not (Test-Path -LiteralPath $sourceConfig)) {
    throw "找不到 $exeName.config。请先把压缩包完整解压，再运行 安装.cmd。"
}

$installDir = Join-Path $env:LOCALAPPDATA 'Programs\WirelessBatteryTray'
$installParent = Split-Path -Parent $installDir
$destExe = Join-Path $installDir $exeName
$startMenuDir = [Environment]::GetFolderPath('Programs')
$shortcut = Join-Path $startMenuDir ($appName + '.lnk')
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WirelessBatteryTray'
$valueName = 'WirelessBatteryTray'

# Detect the current installation so an upgrade is an in-place replacement, not a second copy.
$oldVersion = $null
if (Test-Path -LiteralPath $destExe) {
    try { $oldVersion = (Get-Item -LiteralPath $destExe).VersionInfo.FileVersion.Trim() } catch { }
}
if (-not $oldVersion) {
    try { $oldVersion = (Get-ItemProperty -LiteralPath $uninstallKey -ErrorAction Stop).DisplayVersion } catch { }
}
$oldShort = if ($oldVersion) { $oldVersion -replace '\.0$', '' } else { $null }

if (-not $Quiet) {
    if ($oldVersion) {
        if ($oldShort -eq $version) {
            Write-Host "检测到已安装 $appName $oldShort，将重新安装并替换现有文件（保留设置和缓存）..."
        } else {
            Write-Host "检测到旧版本 $oldVersion，将替换安装为 $version（保留设置和缓存）..."
        }
    } else {
        Write-Host "正在安装 $appName $version ..."
    }
}

try {
    $release = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction Stop).Release
} catch { $release = 0 }
if ($release -lt 394802) {
    throw '需要 .NET Framework 4.6.2 或更高版本（推荐 4.8）。请先安装：https://dotnet.microsoft.com/download/dotnet-framework/net48'
}

$token = [guid]::NewGuid().ToString('N').Substring(0, 10)
$stageDir = Join-Path $installParent ('.WirelessBatteryTray.stage-' + $token)
$backupDir = $null

try {
    if (-not (Test-Path -LiteralPath $installParent)) {
        New-Item -ItemType Directory -Force -Path $installParent | Out-Null
    }

    # Build the complete new version in a sibling staging folder before touching the old files.
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
    Copy-Item -LiteralPath $sourceExe -Destination (Join-Path $stageDir $exeName) -Force
    Copy-Item -LiteralPath $sourceConfig -Destination (Join-Path $stageDir ($exeName + '.config')) -Force
    foreach ($name in @('Uninstall.ps1', 'README.md', 'LICENSE', 'LICENSES.md')) {
        $candidate = Join-Path $sourceDir $name
        if (Test-Path -LiteralPath $candidate) {
            Copy-Item -LiteralPath $candidate -Destination (Join-Path $stageDir $name) -Force
        }
    }
    $sourceShots = Join-Path $sourceDir 'screenshots'
    if (Test-Path -LiteralPath $sourceShots) {
        $stagedShots = Join-Path $stageDir 'screenshots'
        New-Item -ItemType Directory -Force -Path $stagedShots | Out-Null
        foreach ($shot in @('preview-live.png', 'tray-actual.png')) {
            $candidate = Join-Path $sourceShots $shot
            if (Test-Path -LiteralPath $candidate) {
                Copy-Item -LiteralPath $candidate -Destination (Join-Path $stagedShots $shot) -Force
            }
        }
    }

    # An installation may contain a data\ fallback folder. Preserve it just like %LOCALAPPDATA%\WirelessBatteryTray.
    $oldLocalData = Join-Path $installDir 'data'
    if (Test-Path -LiteralPath $oldLocalData) {
        Copy-Item -LiteralPath $oldLocalData -Destination (Join-Path $stageDir 'data') -Recurse -Force
    }

    $sourceHash = (Get-FileHash -LiteralPath $sourceExe -Algorithm SHA256).Hash
    $stagedHash = (Get-FileHash -LiteralPath (Join-Path $stageDir $exeName) -Algorithm SHA256).Hash
    if ($sourceHash -ne $stagedHash) {
        throw '复制新版本校验失败，安装已中止，旧版本未被替换。'
    }

    # Stop the old copy so its files can be replaced. This is our own process name.
    $old = @(Get-Process -Name 'WirelessBatteryTray' -ErrorAction SilentlyContinue)
    if ($old.Count -gt 0) {
        if (-not $Quiet) { Write-Host '正在关闭旧版本...' }
        foreach ($proc in $old) {
            try { if (-not $proc.HasExited) { $proc.CloseMainWindow() | Out-Null } } catch { }
        }
        Start-Sleep -Milliseconds 250
        Get-Process -Name 'WirelessBatteryTray' -ErrorAction SilentlyContinue |
            Stop-Process -Force -ErrorAction SilentlyContinue
        $deadline = (Get-Date).AddSeconds(5)
        while ((@(Get-Process -Name 'WirelessBatteryTray' -ErrorAction SilentlyContinue)).Count -gt 0 -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 150
        }
        if ((@(Get-Process -Name 'WirelessBatteryTray' -ErrorAction SilentlyContinue)).Count -gt 0) {
            throw '旧版本仍在运行，无法完成替换安装。请在托盘图标右键菜单选择“退出”后重新运行安装程序。'
        }
    }

    # Swap folders: keep a backup until the new version is in place, then delete it.
    if (Test-Path -LiteralPath $installDir) {
        $backupDir = Join-Path $installParent ('.WirelessBatteryTray.backup-' + $token)
        try {
            Move-Item -LiteralPath $installDir -Destination $backupDir -ErrorAction Stop
        } catch {
            throw ('无法替换旧版本目录（可能仍有文件被占用）。请重新运行安装程序；旧版本未被修改。' + $_.Exception.Message)
        }
    }
    try {
        Move-Item -LiteralPath $stageDir -Destination $installDir -ErrorAction Stop
    } catch {
        # Roll back to the old version if the new folder could not be put in place.
        if ($backupDir -and (Test-Path -LiteralPath $backupDir) -and -not (Test-Path -LiteralPath $installDir)) {
            try { Move-Item -LiteralPath $backupDir -Destination $installDir -ErrorAction Stop } catch { }
        }
        throw
    }
} catch {
    if (Test-Path -LiteralPath $stageDir) {
        try { Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
    throw
}

# Best-effort cleanup of the old version folder; a leftover backup never affects the installed app.
$backupLeft = $false
if ($backupDir -and (Test-Path -LiteralPath $backupDir)) {
    try {
        Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction Stop
    } catch {
        $backupLeft = $true
    }
}

# Recreate the shortcut so it points at the replaced executable.
try {
    if (-not (Test-Path -LiteralPath $startMenuDir)) {
        New-Item -ItemType Directory -Force -Path $startMenuDir | Out-Null
    }
    $wsh = New-Object -ComObject WScript.Shell
    $lnk = $wsh.CreateShortcut($shortcut)
    $lnk.TargetPath = $destExe
    $lnk.WorkingDirectory = $installDir
    $lnk.Description = '在任务栏通知区域查看 2.4G 无线设备电量'
    $lnk.IconLocation = $destExe + ',0'
    $lnk.Save()
} catch {
    Write-Host ('创建开始菜单快捷方式失败（不影响使用）：' + $_.Exception.Message) -ForegroundColor Yellow
}

# Let Settings > Apps list the program and point its Uninstall button at our script.
New-Item -Path $uninstallKey -Force | Out-Null
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$uninstallString = '"' + $psExe + '" -NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $installDir 'Uninstall.ps1') + '"'
Set-ItemProperty -LiteralPath $uninstallKey -Name DisplayName -Value $appName
Set-ItemProperty -LiteralPath $uninstallKey -Name DisplayVersion -Value $version
Set-ItemProperty -LiteralPath $uninstallKey -Name Publisher -Value 'Local'
Set-ItemProperty -LiteralPath $uninstallKey -Name DisplayIcon -Value ($destExe + ',0')
Set-ItemProperty -LiteralPath $uninstallKey -Name InstallLocation -Value $installDir
Set-ItemProperty -LiteralPath $uninstallKey -Name UninstallString -Value $uninstallString
Set-ItemProperty -LiteralPath $uninstallKey -Name QuietUninstallString -Value ($uninstallString + ' -Quiet')
New-ItemProperty -LiteralPath $uninstallKey -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -LiteralPath $uninstallKey -Name NoRepair -Value 1 -PropertyType DWord -Force | Out-Null
$installedBytes = (Get-ChildItem -LiteralPath $installDir -Recurse -File -ErrorAction SilentlyContinue |
    Measure-Object -Property Length -Sum).Sum
$estimatedKb = if ($installedBytes) { [int][math]::Ceiling($installedBytes / 1KB) } else { 500 }
New-ItemProperty -LiteralPath $uninstallKey -Name EstimatedSize -Value $estimatedKb -PropertyType DWord -Force | Out-Null

if (-not $NoAutoStart) {
    New-Item -Path $runKey -Force | Out-Null
    Set-ItemProperty -LiteralPath $runKey -Name $valueName -Value ('"' + $destExe + '" --startup')
}

if (-not $NoStart) {
    Start-Process -FilePath $destExe -WorkingDirectory $installDir | Out-Null
}

if (-not $Quiet) {
    Write-Host ''
    if ($oldVersion) {
        Write-Host ("已从 $oldVersion 替换升级为 $version，设置与缓存已保留。") -ForegroundColor Green
    } else {
        Write-Host '安装完成！' -ForegroundColor Green
    }
    Write-Host ('程序位置：' + $installDir)
    if (-not $NoAutoStart) { Write-Host '开机自动启动：已启用（可在托盘图标右键菜单中关闭）' }
    if ($backupLeft) {
        Write-Host '旧版本备份文件夹暂时未能删除，不影响使用；下次运行安装程序时可手动清理。' -ForegroundColor Yellow
    }
    Write-Host ''
    Write-Host '重要提示：Windows 11 可能把新图标收进任务栏右下角的 ^ 中。' -ForegroundColor Cyan
    Write-Host '  请打开：设置 → 个性化 → 任务栏 → 其他系统托盘图标，'
    Write-Host '  找到「无线设备电量」并打开开关；或点开 ^，把图标拖到任务栏。'
    Write-Host ''
    Write-Host '卸载：设置 → 应用 → 已安装的应用 → 无线设备电量 → 卸载，'
    Write-Host '      或运行本安装包中的「卸载.cmd」。'
}
