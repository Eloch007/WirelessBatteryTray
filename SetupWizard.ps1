#requires -Version 5.1

# Graphic installer for WirelessBatteryTray. It collects an install folder (and two checkboxes)
# and then delegates the actual file work to Install.ps1 -InstallDir.

$ErrorActionPreference = 'Stop'
$appName = '无线设备电量'
$sourceDir = $PSScriptRoot
$installScript = Join-Path $sourceDir 'Install.ps1'
$exeName = 'WirelessBatteryTray.exe'
$version = '2.8.0'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WirelessBatteryTray'
$defaultPath = Join-Path $env:LOCALAPPDATA 'Programs\WirelessBatteryTray'
$reportHelper = Join-Path $sourceDir 'ErrorReport.ps1'
if (Test-Path -LiteralPath $reportHelper) {
    try { . $reportHelper } catch { }
}
$script:lastChildReport = $null

if (-not (Test-Path -LiteralPath $installScript)) {
    $missingMessage = '找不到 Install.ps1。请先把压缩包完整解压，再运行 安装.cmd。'
    $missingReport = $null
    if (Get-Command Write-WirelessErrorReport -ErrorAction SilentlyContinue) {
        try { $missingReport = Write-WirelessErrorReport -Context 'setup-wizard' -Message $missingMessage -Details @{ 'source directory' = $sourceDir } } catch { }
    }
    if ($missingReport) { $missingMessage += "`r`n`r`n错误报告：" + $missingReport }
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show($missingMessage,
        $appName, 'OK', 'Error') | Out-Null
    exit 1
}
if (-not (Test-Path -LiteralPath (Join-Path $sourceDir $exeName))) {
    $missingMessage = "找不到 $exeName。请先把压缩包完整解压，再运行 安装.cmd。"
    $missingReport = $null
    if (Get-Command Write-WirelessErrorReport -ErrorAction SilentlyContinue) {
        try { $missingReport = Write-WirelessErrorReport -Context 'setup-wizard' -Message $missingMessage -Details @{ 'source directory' = $sourceDir } } catch { }
    }
    if ($missingReport) { $missingMessage += "`r`n`r`n错误报告：" + $missingReport }
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show($missingMessage,
        $appName, 'OK', 'Error') | Out-Null
    exit 1
}

try {
    $registration = Get-ItemProperty -LiteralPath $uninstallKey -ErrorAction Stop
    if ($registration.InstallLocation) { $defaultPath = $registration.InstallLocation }
} catch { }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
[System.Windows.Forms.Application]::SetCompatibleTextRenderingDefault($false)
if (-not ('WirelessSetupDpi' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class WirelessSetupDpi {
    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
"@
}
try { [WirelessSetupDpi]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null } catch { }

function Get-PathProblem([string]$pathText) {
    if ([string]::IsNullOrWhiteSpace($pathText)) { return '请填写安装路径。' }
    $raw = $pathText.Trim().Trim('"')
    if ($raw -notmatch '^[A-Za-z]:[\\/]' -and $raw -notmatch '^\\\\') {
        return '请填写完整路径，例如 D:\Apps\WirelessBatteryTray。'
    }
    try { $full = [IO.Path]::GetFullPath($raw).TrimEnd('\') } catch { return '路径格式无效，请检查后重试。' }
    $root = [IO.Path]::GetPathRoot($full)
    if ([string]::IsNullOrWhiteSpace($full) -or $full -eq $root.TrimEnd('\')) {
        return '不能直接安装到磁盘根目录，请选择磁盘下的一个子文件夹。'
    }
    if ($full -eq [IO.Path]::GetFullPath($sourceDir).TrimEnd('\')) {
        return '不能使用安装包所在的文件夹，请选择其他文件夹。'
    }
    if ($full.StartsWith(([IO.Path]::GetFullPath($sourceDir).TrimEnd('\') + '\'), [StringComparison]::OrdinalIgnoreCase)) {
        return '不能把程序安装到安装包内部的文件夹，请选择其他文件夹。'
    }
    try {
        $drive = New-Object IO.DriveInfo([IO.Path]::GetPathRoot($full))
        if (-not $drive.IsReady) { return '路径所在磁盘当前不可用，请检查后重试。' }
    } catch { return '路径所在磁盘不存在，请检查后重试。' }
    if (Test-Path -LiteralPath $full -PathType Leaf) { return '这个路径是一个文件，请选择文件夹。' }
    if (Test-Path -LiteralPath $full -PathType Container) {
        $items = @(Get-ChildItem -LiteralPath $full -Force -ErrorAction Stop)
        if ($items.Count -gt 0 -and
            -not (Test-Path -LiteralPath (Join-Path $full $exeName)) -and
            -not (Test-Path -LiteralPath (Join-Path $full 'Uninstall.ps1'))) {
            return '该文件夹不是空的，也不是旧版本目录。请选择空文件夹或新建子文件夹。'
        }
    }
    return $null
}

$form = New-Object System.Windows.Forms.Form
$form.Text = "安装 $appName"
$form.AutoScaleDimensions = New-Object System.Drawing.SizeF(96.0, 96.0)
$form.AutoScaleMode = [System.Windows.Forms.AutoScaleMode]::Dpi
$form.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterScreen
$form.ClientSize = New-Object System.Drawing.Size(660, 500)
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::FixedDialog
$form.MaximizeBox = $false
$form.MinimizeBox = $false
$form.BackColor = [System.Drawing.Color]::FromArgb(244, 247, 252)
$form.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 9.5)
$form.TopMost = $false

$exePath = Join-Path $sourceDir $exeName
try { $form.Icon = [System.Drawing.Icon]::ExtractAssociatedIcon($exePath) } catch { }

$header = New-Object System.Windows.Forms.Panel
$header.Location = New-Object System.Drawing.Point(0, 0)
$header.Size = New-Object System.Drawing.Size(660, 108)
$header.BackColor = [System.Drawing.Color]::FromArgb(36, 99, 235)
$header.Add_Paint({
    param($sender, $paintEvent)
    $g = $paintEvent.Graphics
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $rect = New-Object System.Drawing.Rectangle(0, 0, $sender.Width, $sender.Height)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(31, 81, 214),
        [System.Drawing.Color]::FromArgb(10, 146, 143),
        0.0)
    $g.FillRectangle($brush, $rect)
    $brush.Dispose()
    $ring = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(28, 255, 255, 255), 2)
    $g.DrawEllipse($ring, $sender.Width - 180, -95, 280, 280)
    $g.DrawEllipse($ring, $sender.Width - 125, -22, 160, 160)
    $ring.Dispose()
})
$form.Controls.Add($header)

$iconPath = Join-Path $sourceDir 'assets\app.png'
if (Test-Path -LiteralPath $iconPath) {
    $picture = New-Object System.Windows.Forms.PictureBox
    $picture.Location = New-Object System.Drawing.Point(28, 22)
    $picture.Size = New-Object System.Drawing.Size(64, 64)
    $picture.BackColor = [System.Drawing.Color]::Transparent
    $picture.SizeMode = [System.Windows.Forms.PictureBoxSizeMode]::Zoom
    $picture.Image = [System.Drawing.Image]::FromFile($iconPath)
    $header.Controls.Add($picture)
}

$titleLabel = New-Object System.Windows.Forms.Label
$titleLabel.AutoSize = $true
$titleLabel.BackColor = [System.Drawing.Color]::Transparent
$titleLabel.ForeColor = [System.Drawing.Color]::White
$titleLabel.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 21)
$titleLabel.Text = '安装 无线设备电量'
$titleLabel.Location = New-Object System.Drawing.Point(108, 22)
$header.Controls.Add($titleLabel)

$subtitleLabel = New-Object System.Windows.Forms.Label
$subtitleLabel.AutoSize = $true
$subtitleLabel.BackColor = [System.Drawing.Color]::Transparent
$subtitleLabel.ForeColor = [System.Drawing.Color]::FromArgb(225, 237, 255)
$subtitleLabel.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 10)
$subtitleLabel.Text = '选择安装位置，几秒钟即可完成'
$subtitleLabel.Location = New-Object System.Drawing.Point(110, 66)
$header.Controls.Add($subtitleLabel)

$card = New-Object System.Windows.Forms.Panel
$card.Location = New-Object System.Drawing.Point(24, 126)
$card.Size = New-Object System.Drawing.Size(612, 250)
$card.BackColor = [System.Drawing.Color]::White
$card.Add_Paint({
    param($sender, $paintEvent)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(219, 228, 242), 1)
    $paintEvent.Graphics.DrawRectangle($pen, 0, 0, $sender.Width - 1, $sender.Height - 1)
    $pen.Dispose()
})
$form.Controls.Add($card)

$pathTitle = New-Object System.Windows.Forms.Label
$pathTitle.AutoSize = $true
$pathTitle.Text = '安装位置'
$pathTitle.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 11)
$pathTitle.ForeColor = [System.Drawing.Color]::FromArgb(23, 43, 77)
$pathTitle.Location = New-Object System.Drawing.Point(20, 16)
$card.Controls.Add($pathTitle)

$pathHint = New-Object System.Windows.Forms.Label
$pathHint.AutoSize = $true
$pathHint.Text = '选择一个空文件夹或已有旧版本的安装目录；旧版本会在这里被替换。'
$pathHint.ForeColor = [System.Drawing.Color]::FromArgb(102, 112, 133)
$pathHint.Location = New-Object System.Drawing.Point(20, 47)
$card.Controls.Add($pathHint)

$pathBox = New-Object System.Windows.Forms.TextBox
$pathBox.Location = New-Object System.Drawing.Point(20, 78)
$pathBox.Size = New-Object System.Drawing.Size(456, 36)
$pathBox.AutoSize = $false
$pathBox.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 10.5)
$pathBox.BorderStyle = [System.Windows.Forms.BorderStyle]::FixedSingle
$pathBox.BackColor = [System.Drawing.Color]::FromArgb(249, 251, 255)
$pathBox.ForeColor = [System.Drawing.Color]::FromArgb(23, 43, 77)
$pathBox.Text = $defaultPath
$card.Controls.Add($pathBox)

$browseButton = New-Object System.Windows.Forms.Button
$browseButton.Location = New-Object System.Drawing.Point(484, 78)
$browseButton.Size = New-Object System.Drawing.Size(108, 36)
$browseButton.Text = '浏览...'
$browseButton.FlatStyle = [System.Windows.Forms.FlatStyle]::Flat
$browseButton.FlatAppearance.BorderSize = 0
$browseButton.BackColor = [System.Drawing.Color]::FromArgb(233, 240, 253)
$browseButton.ForeColor = [System.Drawing.Color]::FromArgb(36, 99, 235)
$browseButton.Cursor = [System.Windows.Forms.Cursors]::Hand
$card.Controls.Add($browseButton)

$startCheck = New-Object System.Windows.Forms.CheckBox
$startCheck.AutoSize = $true
$startCheck.Text = '安装完成后启动程序'
$startCheck.Checked = $true
$startCheck.Location = New-Object System.Drawing.Point(20, 130)
$startCheck.ForeColor = [System.Drawing.Color]::FromArgb(23, 43, 77)
$card.Controls.Add($startCheck)

$autoCheck = New-Object System.Windows.Forms.CheckBox
$autoCheck.AutoSize = $true
$autoCheck.Text = '随 Windows 自动启动'
$autoCheck.Checked = $true
$autoCheck.Location = New-Object System.Drawing.Point(264, 130)
$autoCheck.ForeColor = [System.Drawing.Color]::FromArgb(23, 43, 77)
$card.Controls.Add($autoCheck)

$instruction = New-Object System.Windows.Forms.Label
$instruction.Text = "安装包会写入 WirelessBatteryTray.exe、安装/卸载脚本和 README。`r`n如果选择的是旧版本目录，会保留设置和缓存，并移除旧版残留文件。"
$instruction.ForeColor = [System.Drawing.Color]::FromArgb(102, 112, 133)
$instruction.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 9)
$instruction.Location = New-Object System.Drawing.Point(20, 170)
$instruction.Size = New-Object System.Drawing.Size(572, 60)
$card.Controls.Add($instruction)

$statusLabel = New-Object System.Windows.Forms.Label
$statusLabel.AutoSize = $false
$statusLabel.Location = New-Object System.Drawing.Point(28, 390)
$statusLabel.Size = New-Object System.Drawing.Size(604, 30)
$statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(102, 112, 133)
$statusLabel.Text = '默认安装到当前用户目录，也可以修改为其他文件夹。'
$form.Controls.Add($statusLabel)

$versionLabel = New-Object System.Windows.Forms.Label
$versionLabel.AutoSize = $true
$versionLabel.Text = "版本 $version  ·  无需管理员权限"
$versionLabel.ForeColor = [System.Drawing.Color]::FromArgb(134, 144, 162)
$versionLabel.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 8.5)
$versionLabel.Location = New-Object System.Drawing.Point(30, 450)
$form.Controls.Add($versionLabel)

$cancelButton = New-Object System.Windows.Forms.Button
$cancelButton.Location = New-Object System.Drawing.Point(432, 434)
$cancelButton.Size = New-Object System.Drawing.Size(96, 38)
$cancelButton.Text = '取消'
$cancelButton.FlatStyle = [System.Windows.Forms.FlatStyle]::Flat
$cancelButton.FlatAppearance.BorderSize = 0
$cancelButton.BackColor = [System.Drawing.Color]::FromArgb(230, 236, 246)
$cancelButton.ForeColor = [System.Drawing.Color]::FromArgb(47, 64, 90)
$cancelButton.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 10)
$form.Controls.Add($cancelButton)

$installButton = New-Object System.Windows.Forms.Button
$installButton.Location = New-Object System.Drawing.Point(540, 434)
$installButton.Size = New-Object System.Drawing.Size(96, 38)
$installButton.Text = '安装'
$installButton.FlatStyle = [System.Windows.Forms.FlatStyle]::Flat
$installButton.FlatAppearance.BorderSize = 0
$installButton.BackColor = [System.Drawing.Color]::FromArgb(36, 99, 235)
$installButton.ForeColor = [System.Drawing.Color]::White
$installButton.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 10, [System.Drawing.FontStyle]::Bold)
$installButton.Cursor = [System.Windows.Forms.Cursors]::Hand
$form.Controls.Add($installButton)

$form.AcceptButton = $installButton
$form.CancelButton = $cancelButton

$script:busy = $false
$script:installing = $false

$setBusy = {
    param([bool]$busy)
    $script:busy = $busy
    $pathBox.Enabled = -not $busy
    $browseButton.Enabled = -not $busy
    $startCheck.Enabled = -not $busy
    $autoCheck.Enabled = -not $busy
    $installButton.Enabled = -not $busy
    $cancelButton.Enabled = -not $busy
    if ($busy) {
        $installButton.BackColor = [System.Drawing.Color]::FromArgb(162, 186, 238)
        $installButton.Text = '正在安装...'
    } else {
        $installButton.BackColor = [System.Drawing.Color]::FromArgb(36, 99, 235)
        $installButton.Text = '安装'
    }
}

$browseButton.Add_Click({
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = '选择安装 WirelessBatteryTray 的文件夹'
    $dlg.ShowNewFolderButton = $true
    if (Test-Path -LiteralPath $pathBox.Text -PathType Container) {
        $dlg.SelectedPath = $pathBox.Text
    }
    if ($dlg.ShowDialog($form) -eq [System.Windows.Forms.DialogResult]::OK) {
        $pathBox.Text = $dlg.SelectedPath
        $statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(102, 112, 133)
        $statusLabel.Text = '已选择安装文件夹。'
    }
    $dlg.Dispose()
})

$pathBox.Add_TextChanged({
    if (-not $script:busy) {
        $statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(102, 112, 133)
        $statusLabel.Text = '默认安装到当前用户目录，也可以修改为其他文件夹。'
    }
})

$cancelButton.Add_Click({ $form.Close() })

$form.Add_FormClosing({
    param($sender, $closingEvent)
    if ($script:busy) {
        $closingEvent.Cancel = $true
        $statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(182, 66, 49)
        $statusLabel.Text = '正在安装，请等待安装完成后再关闭。'
    }
})

$installButton.Add_Click({
    if ($script:busy) { return }
    $candidate = $pathBox.Text.Trim().Trim('"')
    $problem = Get-PathProblem $candidate
    if ($problem) {
        $statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(182, 66, 49)
        $statusLabel.Text = $problem
        [System.Windows.Forms.MessageBox]::Show($form, $problem, '无法安装', 'OK', 'Warning') | Out-Null
        $pathBox.Focus()
        return
    }
    $installPath = [IO.Path]::GetFullPath($candidate).TrimEnd('\')
    & $setBusy $true
    $statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(36, 99, 235)
    $statusLabel.Text = '正在安装，请稍候…'
    $form.Refresh()
    [System.Windows.Forms.Application]::DoEvents()
    $script:lastChildReport = $null
    try {
        $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $installScript + '"'),
            '-InstallDir', ('"' + $installPath + '"'), '-Quiet')
        if (-not $startCheck.Checked) { $argList += '-NoStart' }
        if (-not $autoCheck.Checked) { $argList += '-NoAutoStart' }
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $psExe
        $psi.Arguments = ($argList -join ' ')
        $psi.WorkingDirectory = $sourceDir
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $child = [System.Diagnostics.Process]::Start($psi)
        $stdout = $child.StandardOutput.ReadToEnd()
        $stderr = $child.StandardError.ReadToEnd()
        $child.WaitForExit()
        if ($child.ExitCode -ne 0) {
            $detail = ($stderr + "`r`n" + $stdout).Trim()
            $reportMatch = [regex]::Match($detail, '(?m)^ERROR_REPORT=(.+?)\r?$')
            if ($reportMatch.Success) {
                $script:lastChildReport = $reportMatch.Groups[1].Value.Trim()
                $detail = [regex]::Replace($detail, '(?m)^ERROR_REPORT=.*\r?\n?', '').Trim()
                $detail = [regex]::Replace($detail, '(?ms)\r?\n+错误报告已保存：\r?\n[^\r\n]+', '').Trim()
            }
            $detail = [regex]::Replace($detail, '^\s*安装失败：\s*', '')
            if (-not $detail) { $detail = '安装脚本返回错误，但没有提供详细信息。' }
            if ($detail.Length -gt 1600) { $detail = $detail.Substring(0, 1600) + '…' }
            throw $detail
        }
        $statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(14, 143, 110)
        $statusLabel.Text = '安装完成。'
        $message = "安装完成！`r`n`r`n程序位置：`r`n$installPath`r`n`r`n已创建开始菜单快捷方式和卸载项。"
        if (-not $autoCheck.Checked) { $message += "`r`n`r`n开机自动启动：未启用（可在程序的托盘菜单中开启）。" }
        [System.Windows.Forms.MessageBox]::Show($form, $message, '安装完成', 'OK', 'Information') | Out-Null
        & $setBusy $false
        $script:installing = $true
        $form.Close()
    } catch {
        & $setBusy $false
        $statusLabel.ForeColor = [System.Drawing.Color]::FromArgb(182, 66, 49)
        $statusLabel.Text = '安装失败，请检查提示信息并重试。'
        $reportPath = $script:lastChildReport
        if (-not $reportPath -and (Get-Command Write-WirelessErrorReport -ErrorAction SilentlyContinue)) {
            try {
                $reportPath = Write-WirelessErrorReport -Context 'setup-wizard' -ErrorRecord $_ -Details @{
                    'installer source' = $sourceDir
                    'installer script' = $installScript
                    'install directory' = if ($installPath) { $installPath } else { '' }
                }
            } catch { }
        }
        $failureMessage = "安装失败：`r`n`r`n" + $_.Exception.Message
        if ($reportPath) {
            $failureMessage += "`r`n`r`n错误报告已保存：`r`n" + $reportPath + "`r`n`r`n请把该文件发给开发者以帮助修复。"
        }
        [System.Windows.Forms.MessageBox]::Show($form, $failureMessage, '安装失败', 'OK', 'Error') | Out-Null
        $script:lastChildReport = $null
    }
})

$form.Add_Shown({
    $pathBox.Focus()
    $pathBox.SelectAll()
})

# WinForms needs the design-time DPI re-applied after all controls exist for
# AutoScaleMode.Dpi to take effect on the current monitor (168 DPI here).
$form.AutoScaleDimensions = New-Object System.Drawing.SizeF(96.0, 96.0)
$form.PerformAutoScale()

[void]$form.ShowDialog()
if ($form.Icon) { $form.Icon.Dispose() }
