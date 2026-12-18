# Shared diagnostic report writer used by Install.ps1 and SetupWizard.ps1.
# It never throws: reporting must not hide the original installation error.

function Get-WirelessErrorReportDirectory {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'WirelessBatteryTray\logs'),
        (Join-Path $env:TEMP 'WirelessBatteryTray\logs')
    )
    foreach ($dir in $candidates) {
        try {
            [void][IO.Directory]::CreateDirectory($dir)
            return $dir
        } catch { }
    }
    return $env:TEMP
}

function Write-WirelessErrorReport {
    [CmdletBinding()]
    param(
        [string]$Context = 'error',
        [System.Management.Automation.ErrorRecord]$ErrorRecord = $null,
        [string]$Message = '',
        [hashtable]$Details = @{}
    )
    try {
        $dir = Get-WirelessErrorReportDirectory
        $safeContext = ($Context -replace '[^A-Za-z0-9_-]', '-')
        if ([string]::IsNullOrWhiteSpace($safeContext)) { $safeContext = 'error' }
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $path = Join-Path $dir ("WBT-error-$safeContext-$stamp-" + [guid]::NewGuid().ToString('N').Substring(0, 4) + '.log')
        $sb = New-Object System.Text.StringBuilder

        [void]$sb.AppendLine('WirelessBatteryTray error report')
        [void]$sb.AppendLine('time: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz'))
        [void]$sb.AppendLine('context: ' + $Context)
        [void]$sb.AppendLine('app version: 2.7.1')
        [void]$sb.AppendLine('OS: ' + [Environment]::OSVersion.VersionString)
        [void]$sb.AppendLine('PowerShell: ' + $PSVersionTable.PSVersion.ToString())
        [void]$sb.AppendLine('user: ' + [Environment]::UserName)
        [void]$sb.AppendLine('current directory: ' + [Environment]::CurrentDirectory)
        [void]$sb.AppendLine('command line: ' + [Environment]::CommandLine)
        foreach ($key in $Details.Keys) {
            [void]$sb.AppendLine(([string]$key) + ': ' + ([string]$Details[$key]))
        }

        if (-not [string]::IsNullOrWhiteSpace($Message)) {
            [void]$sb.AppendLine('')
            [void]$sb.AppendLine('--- message ---')
            [void]$sb.AppendLine($Message)
        }
        if ($ErrorRecord) {
            [void]$sb.AppendLine('')
            [void]$sb.AppendLine('--- error record ---')
            [void]$sb.AppendLine('fullyQualifiedErrorId: ' + [string]$ErrorRecord.FullyQualifiedErrorId)
            [void]$sb.AppendLine('category: ' + [string]$ErrorRecord.CategoryInfo.Category)
            if ($ErrorRecord.InvocationInfo) {
                [void]$sb.AppendLine('invocation: ' + [string]$ErrorRecord.InvocationInfo.InvocationName)
                [void]$sb.AppendLine('position: ' + [string]$ErrorRecord.InvocationInfo.PositionMessage)
            }
            [void]$sb.AppendLine('')
            [void]$sb.AppendLine('--- exception ---')
            [void]$sb.AppendLine($ErrorRecord.Exception.ToString())
            if ($ErrorRecord.ScriptStackTrace) {
                [void]$sb.AppendLine('')
                [void]$sb.AppendLine('--- script stack trace ---')
                [void]$sb.AppendLine($ErrorRecord.ScriptStackTrace)
            }
        }

        # The app log is small and capped at about 1 MB; the last 80 lines are usually enough
        # to connect an installer failure with the running copy's scan/stop sequence.
        try {
            $appLog = Join-Path $env:LOCALAPPDATA 'WirelessBatteryTray\app.log'
            if (Test-Path -LiteralPath $appLog) {
                $tail = @(Get-Content -LiteralPath $appLog -Encoding UTF8 -Tail 80 -ErrorAction SilentlyContinue)
                if ($tail.Count -gt 0) {
                    [void]$sb.AppendLine('')
                    [void]$sb.AppendLine('--- app.log (last ' + $tail.Count + ' lines) ---')
                    foreach ($line in $tail) { [void]$sb.AppendLine([string]$line) }
                }
            }
        } catch { }

        [IO.File]::WriteAllText($path, $sb.ToString(), (New-Object System.Text.UTF8Encoding($true)))
        return $path
    } catch {
        return $null
    }
}
