 [CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Backup)
$ErrorActionPreference='Stop'
$Backup=(Resolve-Path -LiteralPath $Backup).Path
if(!$Backup.EndsWith('.bak.enc')){throw 'Expected encrypted backup'}
if((Get-FileHash -LiteralPath $Backup).Hash -ne (Get-Content -LiteralPath ($Backup+'.sha256') -Raw).Trim()){throw 'Hash mismatch'}
Import-Module (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1') -Force
$id=[guid]::NewGuid().ToString('N')
$db="RAC_RestoreDrill_$id"
$tmp=Join-Path $env:TEMP "RAC-restore-$id.bak"
$remote="/var/opt/mssql/data/RAC-restore-$id.bak"
function Invoke-DrillSql([string]$sql){
 $sh='export SQLCMDPASSWORD=$MSSQL_SA_PASSWORD; /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -d master -b -Q "'+$sql+'"'
 $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($sh))
 docker exec rac-isolated-sql-1 sh -c "echo $encoded | base64 -d | sh"
 if($LASTEXITCODE){throw 'SQL drill failed'}
}
try{
 $hash=Test-RacBackupEncryptedFile -Path $Backup -OriginalSha256 '' -RestoreDestination $tmp
 if((Get-FileHash -LiteralPath $tmp).Hash -ne $hash){throw 'Plaintext hash mismatch'}
 docker cp $tmp "rac-isolated-sql-1:${remote}"
 if($LASTEXITCODE){throw 'Copy failed'}
 Invoke-DrillSql "RESTORE VERIFYONLY FROM DISK=N'$remote' WITH CHECKSUM; IF DB_ID(N'$db') IS NOT NULL THROW 50001,'Database already exists',1; RESTORE DATABASE [$db] FROM DISK=N'$remote' WITH CHECKSUM, MOVE N'RAC_Isolated' TO N'/var/opt/mssql/data/$db.mdf', MOVE N'RAC_Isolated_log' TO N'/var/opt/mssql/data/$db.ldf';"
 Invoke-DrillSql "DBCC CHECKDB ([$db]) WITH NO_INFOMSGS, ALL_ERRORMSGS; SELECT COUNT(*) AS RestoredOrders FROM [$db].rac.Orders; SELECT COUNT(*) AS RestoredTestnetOrders FROM [$db].rac.TestnetOrders; SELECT COUNT(*) AS RestoredTables FROM [$db].sys.tables;"
}finally{
 if(Test-Path -LiteralPath $tmp){Remove-Item -LiteralPath $tmp -Force}
 docker exec rac-isolated-sql-1 rm -f $remote
 if($LASTEXITCODE){Write-Warning 'Container temporary file cleanup failed'}
 Invoke-DrillSql "IF DB_ID(N'$db') IS NOT NULL DROP DATABASE [$db]; SELECT DB_ID(N'$db') AS DrillDatabaseAfterCleanup;"
}
Write-Output 'RESTORE_DRILL_OK'
