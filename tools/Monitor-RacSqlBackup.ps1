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
    $info = Get-ScheduledTaskInfo -TaskName $BackupTaskName -ErrorAction Stop
    if ($info.LastTaskResult -ne 0) { throw "Backup task result is $($info.LastTaskResult)" }
    $latest = Get-ChildItem -LiteralPath $BackupDirectory -Filter 'RAC-RAC_Isolated-*.bak.enc' -File |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $latest) { throw 'No RAC SQL backup file found' }
    if ($latest.LastWriteTime -lt (Get-Date).AddHours(-$MaxBackupAgeHours)) { throw "Latest backup is older than $MaxBackupAgeHours hours: $($latest.Name)" }
    if ($latest.Length -le 0) { throw "Backup file is empty: $($latest.Name)" }
    $hashFile = "$($latest.FullName).sha256"
    if (-not (Test-Path -LiteralPath $hashFile)) { throw "SHA-256 sidecar missing: $hashFile" }
    $sidecar = Get-Item -LiteralPath $hashFile -ErrorAction Stop
    if ($sidecar.PSIsContainer -or $sidecar.Length -le 0 -or $sidecar.Length -gt 256) { throw 'Invalid SHA-256 sidecar size or type' }
    $expected = (Get-Content -LiteralPath $hashFile -Raw).Trim()
    if ($expected -notmatch '\A[0-9a-fA-F]{64}\z') { throw 'Invalid SHA-256 sidecar format' }
    $actual = (Get-FileHash -LiteralPath $latest.FullName -Algorithm SHA256).Hash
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
