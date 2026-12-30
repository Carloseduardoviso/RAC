[CmdletBinding()]
param(
    [string]$BackupDirectory = '',
    [string]$BackupTaskName = 'RAC-SQL-Backup-Daily',
    [ValidateRange(1,168)][int]$MaxBackupAgeHours = 30
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($BackupDirectory)) { $BackupDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'backups' }
$monitorLog = Join-Path $BackupDirectory 'backup-monitor.log'
$backupLog = Join-Path $BackupDirectory 'backup.log'
function Write-MonitorLog([string]$Level,[string]$Message) {
    Add-Content -LiteralPath $monitorLog -Value "$(Get-Date -Format o) $Level $Message" -Encoding UTF8
}
try {
    $task = Get-ScheduledTask -TaskName $BackupTaskName -ErrorAction Stop
    if ([string]$task.State -eq 'Disabled') { throw 'Backup task is disabled' }
    $info = Get-ScheduledTaskInfo -TaskName $BackupTaskName -ErrorAction Stop
    if ($info.LastTaskResult -ne 0) { throw "Backup task result is $($info.LastTaskResult)" }
    $now = [DateTime]::UtcNow
    $lastRun = $info.LastRunTime.ToUniversalTime()
    if ($lastRun -gt $now.AddMinutes(5)) { throw 'Backup task last run is in the future' }
    if ($lastRun -lt $now.AddHours(-$MaxBackupAgeHours)) { throw 'Backup task last run is stale' }
    $latest = Get-ChildItem -LiteralPath $BackupDirectory -Filter 'RAC-RAC_Isolated-*.bak.enc' -File |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $latest) { throw 'No RAC SQL backup file found' }
    if ($latest.LastWriteTimeUtc -gt $now.AddMinutes(5)) { throw 'Latest backup timestamp is in the future' }
    if ($latest.LastWriteTimeUtc -lt $now.AddHours(-$MaxBackupAgeHours)) { throw "Latest backup is older than $MaxBackupAgeHours hours: $($latest.Name)" }
    if ($latest.Length -le 0) { throw "Backup file is empty: $($latest.Name)" }
    $hashFile = "$($latest.FullName).sha256"
    if (-not (Test-Path -LiteralPath $hashFile)) { throw "SHA-256 sidecar missing: $hashFile" }
    $sidecar = Get-Item -LiteralPath $hashFile -ErrorAction Stop
    if ($sidecar.PSIsContainer -or $sidecar.Length -le 0 -or $sidecar.Length -gt 256) { throw 'Invalid SHA-256 sidecar size or type' }
    $expected = (Get-Content -LiteralPath $hashFile -Raw).Trim()
    if ($expected -notmatch '\A[0-9a-fA-F]{64}\z') { throw 'Invalid SHA-256 sidecar format' }
    # Stream the same SHA-256 via the platform crypto API; independent of optional PowerShell commands.
    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($latest.FullName)
        try { $actual = ([System.BitConverter]::ToString($sha256.ComputeHash($stream))).Replace('-', '') }
        finally { $stream.Dispose() }
    }
    finally { $sha256.Dispose() }
    if ($actual -ne $expected) { throw "SHA-256 mismatch: $($latest.Name)" }
    Import-Module (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1') -Force
    $null = Test-RacBackupEncryptedFile -Path $latest.FullName -OriginalSha256 ''
    Write-MonitorLog 'SUCCESS' "cryptographic_validation=HMAC_AND_AES_DECRYPTION"
    Write-MonitorLog 'SUCCESS' "task=$BackupTaskName result=$($info.LastTaskResult) file=$($latest.Name) bytes=$($latest.Length) sha256=$actual"
    Write-Output "MONITOR=SUCCESS FILE=$($latest.Name) BYTES=$($latest.Length) SHA256=$actual"
}
catch {
    $message = $_.Exception.Message
    Write-MonitorLog 'ERROR' $message
    Add-Content -LiteralPath $backupLog -Value "$(Get-Date -Format o) MONITOR_ERROR $message" -Encoding UTF8
    Write-Error $message
    exit 1
}
