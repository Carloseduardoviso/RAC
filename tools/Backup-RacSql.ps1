[CmdletBinding()]
param(
    [ValidatePattern('\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z')][string]$Container = 'rac-isolated-sql-1',
    [ValidatePattern('\A[A-Za-z0-9_]{1,128}\z')][string]$Database = 'RAC_Isolated',
    [string]$BackupDirectory = '',
    [ValidateRange(1,3650)][int]$RetentionDays = 14,
    [switch]$ValidateOnly
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($BackupDirectory)) { $BackupDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'backups' }
$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$operationId = [guid]::NewGuid().ToString('N')
$fileName = "RAC-$Database-$timestamp-$operationId.bak"
$containerPath = "/var/opt/mssql/data/$fileName"
$plainDestination = Join-Path $BackupDirectory $fileName
$destination = "$plainDestination.enc"
$logPath = Join-Path $BackupDirectory 'backup.log'
if ($ValidateOnly) {
    [pscustomobject]@{ Database = $Database; Container = $Container; FileName = $fileName; BackupDirectory = $BackupDirectory; Executed = $false } | ConvertTo-Json -Compress
    return
}
New-Item -ItemType Directory -Path $BackupDirectory -Force | Out-Null
function Write-Log([string]$Message) { Add-Content -LiteralPath $logPath -Value "$(Get-Date -Format o) $Message" -Encoding UTF8 }
try {
    $sql = "BACKUP DATABASE [$Database] TO DISK=N'$containerPath' WITH COPY_ONLY, CHECKSUM, COMPRESSION, INIT; RESTORE VERIFYONLY FROM DISK=N'$containerPath' WITH CHECKSUM;"
    $script = "set -eu`nexport SQLCMDPASSWORD=`$MSSQL_SA_PASSWORD`n/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -d master -b -Q `"$sql`""
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($script))
    docker exec $Container sh -c "echo $encoded | base64 -d | sh"
    if ($LASTEXITCODE -ne 0) { throw 'SQL BACKUP or RESTORE VERIFYONLY failed' }
    docker cp "${Container}:$containerPath" $plainDestination
    if ($LASTEXITCODE -ne 0) { throw 'Could not copy backup from SQL container' }
    $plainHash = (Get-FileHash -LiteralPath $plainDestination -Algorithm SHA256).Hash
    Import-Module (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1') -Force
    Protect-RacBackupFile -Source $plainDestination -Destination $destination
    $roundTripHash = Test-RacBackupEncryptedFile -Path $destination -OriginalSha256 $plainHash
    if ($roundTripHash -ne $plainHash) { throw 'Encrypted backup round-trip verification failed' }
    $hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
    Set-Content -LiteralPath "$destination.sha256" -Value $hash -Encoding ASCII
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $hash) { throw 'Encrypted SHA-256 verification failed' }
    $size = (Get-Item -LiteralPath $destination).Length
    if ($size -le 0) { throw 'Encrypted backup file is empty' }
    Remove-Item -LiteralPath $plainDestination -Force
    docker exec $Container rm -f $containerPath
    if ($LASTEXITCODE -ne 0) { Write-Log 'WARNING: temporary container backup could not be removed' }
    $cutoff = (Get-Date).AddDays(-$RetentionDays)
    Get-ChildItem -LiteralPath $BackupDirectory -Filter "RAC-$Database-*.bak.enc" -File | Where-Object { $_.LastWriteTime -lt $cutoff } | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force
        if (Test-Path "$($_.FullName).sha256") { Remove-Item -LiteralPath "$($_.FullName).sha256" -Force }
    }
    Write-Log "SUCCESS database=$Database file=$fileName.enc bytes=$size sha256=$hash encryption=AES256-CBC-HMACSHA256 key=DPAPI-CurrentUser retention_days=$RetentionDays"
    Write-Output "Encrypted backup: $destination"
    Write-Output "Bytes: $size"
    Write-Output "SHA256: $hash"
    Write-Output "Retention: $RetentionDays days"
}
catch {
    Write-Log "ERROR database=$Database message=$($_.Exception.Message)"
    if (Test-Path $destination) { Remove-Item -LiteralPath $destination -Force }
    if (Test-Path "$destination.sha256") { Remove-Item -LiteralPath "$destination.sha256" -Force }
    if (Test-Path $plainDestination) { Remove-Item -LiteralPath $plainDestination -Force }
    throw
}
