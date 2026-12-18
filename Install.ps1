[CmdletBinding()]
param(
    [string]$InstallDir = '',
    [switch]$NoStart,
    [switch]$NoAutoStart,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'

# Load the shared report writer and catch failures anywhere below (including early validation
# errors). The report path is printed on stderr for the setup wizard and quiet installs.
$reportHelper = Join-Path $PSScriptRoot 'ErrorReport.ps1'
if (Test-Path -LiteralPath $reportHelper) {
    try { . $reportHelper } catch { }
}
trap {
    $caught = $_
    $errorReportPath = $null
    try {
        if (Get-Command Write-WirelessErrorReport -ErrorAction SilentlyContinue) {
            $errorReportPath = Write-WirelessErrorReport -Context 'install' -ErrorRecord $caught -Details @{
                'script version' = $version
                'source directory' = $sourceDir
                'requested install directory' = $InstallDir
                'quiet' = [string]$Quiet
                'NoStart' = [string]$NoStart
                'NoAutoStart' = [string]$NoAutoStart
            }
        }
    } catch { }
    $failureText = '安装失败：' + [Environment]::NewLine + [Environment]::NewLine + [string]$caught.Exception.Message
    if ($errorReportPath) {
        $failureText += [Environment]::NewLine + [Environment]::NewLine + '错误报告已保存：' + [Environment]::NewLine + $errorReportPath
        [Console]::Error.WriteLine('ERROR_REPORT=' + $errorReportPath)
    }
    [Console]::Error.WriteLine($failureText)
    if (-not $Quiet) { Write-Host $failureText -ForegroundColor Red }
    exit 1
}

function Get-Sha256Hex([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($path)
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
    } finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

$appName = '无线设备电量'
$exeName = 'WirelessBatteryTray.exe'
$version = '2.7.1'
$sourceDir = $PSScriptRoot
$sourceExe = Join-Path $sourceDir $exeName
$sourceConfig = $sourceExe + '.config'

if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "找不到 $exeName。请先把压缩包完整解压，再运行 安装.cmd。"
}
if (-not (Test-Path -LiteralPath $sourceConfig)) {
    throw "找不到 $exeName.config。请先把压缩包完整解压，再运行 安装.cmd。"
}

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\WirelessBatteryTray'
}
$InstallDir = $InstallDir.Trim().Trim('"')
if ([string]::IsNullOrWhiteSpace($InstallDir) -or -not [IO.Path]::IsPathRooted($InstallDir)) {
    throw '请填写完整的安装路径（例如 D:\Apps\WirelessBatteryTray）。'
}
try {
    $installDir = [IO.Path]::GetFullPath($InstallDir)
} catch {
    throw ('安装路径无效：' + $InstallDir)
}
$installDir = $installDir.TrimEnd('\')
$pathRoot = [IO.Path]::GetPathRoot($installDir)
if ([string]::IsNullOrWhiteSpace($installDir) -or $installDir -eq $pathRoot.TrimEnd('\')) {
    throw '不能直接安装到磁盘根目录，请选择磁盘下的一个子文件夹。'
}
if ($installDir -eq ([IO.Path]::GetFullPath($sourceDir).TrimEnd('\'))) {
    throw '不能把安装包所在的文件夹作为安装目录，请选择其他文件夹。'
}
if ($installDir.StartsWith(([IO.Path]::GetFullPath($sourceDir).TrimEnd('\') + '\'), [StringComparison]::OrdinalIgnoreCase)) {
    throw '不能把程序安装到安装包内部的文件夹，请选择其他文件夹。'
}
$installParent = Split-Path -Parent $installDir
$destExe = Join-Path $installDir $exeName
$startMenuDir = [Environment]::GetFolderPath('Programs')
$shortcut = Join-Path $startMenuDir ($appName + '.lnk')
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WirelessBatteryTray'
$valueName = 'WirelessBatteryTray'

# Remember where a previous installation lived, so a custom-path install can remove the old
# copy (if it is ours) rather than leaving two installations behind.
$previousInstallDir = $null
try {
    $existingRegistration = Get-ItemProperty -LiteralPath $uninstallKey -ErrorAction Stop
    if ($existingRegistration.InstallLocation) {
        $previousInstallDir = [IO.Path]::GetFullPath($existingRegistration.InstallLocation.Trim()).TrimEnd('\')
    }
} catch { }

# Detect the current installation so an upgrade is an in-place replacement, not a second copy.
$oldVersion = $null
if (Test-Path -LiteralPath $destExe) {
    try { $oldVersion = (Get-Item -LiteralPath $destExe).VersionInfo.FileVersion.Trim() } catch { }
}
if (-not $oldVersion -and $previousInstallDir -and $previousInstallDir -ne $installDir) {
    $previousExe = Join-Path $previousInstallDir $exeName
    if (Test-Path -LiteralPath $previousExe) {
        try { $oldVersion = (Get-Item -LiteralPath $previousExe).VersionInfo.FileVersion.Trim() } catch { }
    }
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

# Never replace an unrelated non-empty folder. An existing folder is accepted only when it is
# empty or looks like one of our installations (contains our exe or uninstaller).
if (Test-Path -LiteralPath $installDir -PathType Leaf) {
    throw '所选的安装路径是一个文件，请选择一个文件夹。'
}
if (Test-Path -LiteralPath $installDir -PathType Container) {
    $existingItems = @(Get-ChildItem -LiteralPath $installDir -Force -ErrorAction Stop)
    if ($existingItems.Count -gt 0) {
        $looksLikeOurs = (Test-Path -LiteralPath (Join-Path $installDir $exeName)) -or
            (Test-Path -LiteralPath (Join-Path $installDir 'Uninstall.ps1'))
        if (-not $looksLikeOurs) {
            throw '目标文件夹不是空的，也不是旧版本的安装目录。请选择空文件夹或新建一个子文件夹（不会删除其中的其他文件）。'
        }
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
    foreach ($name in @('Install.ps1', 'SetupWizard.ps1', 'Uninstall.ps1', 'ErrorReport.ps1', 'README.md', 'LICENSE', 'LICENSES.md')) {
        $candidate = Join-Path $sourceDir $name
        if (Test-Path -LiteralPath $candidate) {
            Copy-Item -LiteralPath $candidate -Destination (Join-Path $stageDir $name) -Force
        }
    }
    $sourceAsset = Join-Path $sourceDir 'assets\app.png'
    if (Test-Path -LiteralPath $sourceAsset) {
        $stagedAssets = Join-Path $stageDir 'assets'
        New-Item -ItemType Directory -Force -Path $stagedAssets | Out-Null
        Copy-Item -LiteralPath $sourceAsset -Destination (Join-Path $stagedAssets 'app.png') -Force
    }
    $sourceShots = Join-Path $sourceDir 'screenshots'
    if (Test-Path -LiteralPath $sourceShots) {
        $stagedShots = Join-Path $stageDir 'screenshots'
        New-Item -ItemType Directory -Force -Path $stagedShots | Out-Null
        foreach ($shot in @('preview-live.png', 'tray-actual.png', 'tray-device-icons.png', 'tray-menu.png', 'setup-wizard.png')) {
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
    if ($previousInstallDir -and $previousInstallDir -ne $installDir -and
        -not (Test-Path -LiteralPath (Join-Path $stageDir 'data'))) {
        $previousData = Join-Path $previousInstallDir 'data'
        if (Test-Path -LiteralPath $previousData) {
            Copy-Item -LiteralPath $previousData -Destination (Join-Path $stageDir 'data') -Recurse -Force
        }
    }

    $sourceHash = Get-Sha256Hex $sourceExe
    $stagedHash = Get-Sha256Hex (Join-Path $stageDir $exeName)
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

# A previous installation in a different folder is removed only after the new one is safely in
# place. Never touch an unrelated directory, and never allow a nested install to delete the new one.
$previousCleanupLeft = $false
if ($previousInstallDir -and $previousInstallDir -ne $installDir -and
    (Test-Path -LiteralPath $previousInstallDir -PathType Container)) {
    $oldPrefix = $previousInstallDir.TrimEnd('\') + '\'
    $newPrefix = $installDir.TrimEnd('\') + '\'
    $nested = $installDir.StartsWith($oldPrefix, [StringComparison]::OrdinalIgnoreCase) -or
        $previousInstallDir.StartsWith($newPrefix, [StringComparison]::OrdinalIgnoreCase)
    $looksOld = (Test-Path -LiteralPath (Join-Path $previousInstallDir $exeName)) -or
        (Test-Path -LiteralPath (Join-Path $previousInstallDir 'Uninstall.ps1'))
    if (-not $nested -and $looksOld) {
        try {
            Remove-Item -LiteralPath $previousInstallDir -Recurse -Force -ErrorAction Stop
        } catch {
            $previousCleanupLeft = $true
        }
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

$autoStartDone = $false
$autoStartViaRun = $false
$autoStartIssue = ''
if (-not $NoAutoStart) {
    $startupFolder = [Environment]::GetFolderPath('Startup')
    $startupLink = if ($startupFolder) { Join-Path $startupFolder 'WirelessBatteryTray.lnk' } else { $null }
    # Do not use New-Item -Path HKCU:\...\Run -Force here. On some machines that provider
    # command throws IOException even though the Run key exists and is writable; this was
    # reported as an install failure only when the auto-start checkbox was checked.
    try {
        $run = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run', $true)
        if ($null -eq $run) {
            $run = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
        }
        if ($null -eq $run) { throw '无法打开当前用户的 Run 启动项。' }
        try { $run.SetValue($valueName, ('"' + $destExe + '" --startup'), [Microsoft.Win32.RegistryValueKind]::String) }
        finally { $run.Close() }
        $autoStartDone = $true
        $autoStartViaRun = $true
    } catch {
        $autoStartIssue = $_.Exception.Message
    }
    if (-not $autoStartDone -and $startupLink) {
        try {
            if (-not (Test-Path -LiteralPath $startupFolder)) {
                New-Item -ItemType Directory -Path $startupFolder -Force -ErrorAction Stop | Out-Null
            }
            $wsh = New-Object -ComObject WScript.Shell
            $shortcut = $wsh.CreateShortcut($startupLink)
            $shortcut.TargetPath = $destExe
            $shortcut.Arguments = '--startup'
            $shortcut.WorkingDirectory = $installDir
            $shortcut.IconLocation = $destExe + ',0'
            $shortcut.Description = '在任务栏通知区域查看无线设备电量'
            $shortcut.Save()
            if (Test-Path -LiteralPath $startupLink) { $autoStartDone = $true }
        } catch {
            if ($autoStartIssue) { $autoStartIssue += '；' }
            $autoStartIssue += $_.Exception.Message
        }
    }
    if ($autoStartDone -and $autoStartViaRun -and $startupLink -and (Test-Path -LiteralPath $startupLink)) {
        try { Remove-Item -LiteralPath $startupLink -Force -ErrorAction Stop } catch { }
    }
    if (-not $autoStartDone) {
        Write-Host ('开机自动启动设置失败（不影响程序使用，可在托盘菜单稍后开启）：' + $autoStartIssue) -ForegroundColor Yellow
    }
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
    if (-not $NoAutoStart) {
        if ($autoStartDone) {
            $via = if ($autoStartViaRun) { 'Run 注册表项' } else { '当前用户启动文件夹快捷方式' }
            Write-Host ('开机自动启动：已启用（' + $via + '，可在托盘图标右键菜单中关闭）')
        } else {
            Write-Host '开机自动启动：未启用（设置失败，可在托盘图标右键菜单中重试）' -ForegroundColor Yellow
        }
    }
    if ($backupLeft) {
        Write-Host '旧版本备份文件夹暂时未能删除，不影响使用；下次运行安装程序时可手动清理。' -ForegroundColor Yellow
    }
    if ($previousCleanupLeft) {
        Write-Host '旧位置的安装目录暂时未能删除；当前版本已安装到新位置。可稍后手动删除旧目录。' -ForegroundColor Yellow
    }
    Write-Host ''
    Write-Host '重要提示：Windows 11 可能把新图标收进任务栏右下角的 ^ 中。' -ForegroundColor Cyan
    Write-Host '  请打开：设置 → 个性化 → 任务栏 → 其他系统托盘图标，'
    Write-Host '  找到「无线设备电量」并打开开关；或点开 ^，把图标拖到任务栏。'
    Write-Host ''
    Write-Host '卸载：设置 → 应用 → 已安装的应用 → 无线设备电量 → 卸载，'
    Write-Host '      或运行本安装包中的「卸载.cmd」。'
}
