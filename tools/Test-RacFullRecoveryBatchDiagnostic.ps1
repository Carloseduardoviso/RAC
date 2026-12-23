#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Execute)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(!$Execute){[pscustomobject]@{Mode='PLAN_ONLY';Instance='(localdb)\MSSQLLocalDB';Database='RAC_DRILL_DIAG_GUID';Schema='54CB37AC899683417CC1372CDE0207918C99F52135B67B1FFE6847A69CA725D6'};return}
Import-Module (Join-Path $PSScriptRoot 'RacFullRecoveryBatchDiagnostic.psm1') -Force
$p=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Worktrees\Stage02-FullRecoverySchema-30d8e9a\rac-drill-schema.sql'
$item=Get-Item -LiteralPath $p
if($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or
 ($item.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or
 (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne '54CB37AC899683417CC1372CDE0207918C99F52135B67B1FFE6847A69CA725D6'){throw 'Pinned schema rejected.'}
$batches=@(Get-RacPinnedMigrationBatches ([IO.File]::ReadAllText($p)))
function Guard {
 $cpu=(Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
 $mem=(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
 "CPU=$cpu FREE_KB=$mem"
 if($null -eq $cpu -or $null -eq $mem -or $cpu -ge 80 -or $mem -lt 5242880){throw 'Resource guard.'}
}
Guard;Start-Sleep -Seconds 2;Guard
$run=[guid]::NewGuid().ToString('N')
$db="RAC_DRILL_DIAG_$run"
if($db -notmatch '^RAC_DRILL_DIAG_[a-f0-9]{32}$'){throw 'GUID DB guard.'}
$conn=[System.Data.SqlClient.SqlConnection]::new('Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=master;Integrated Security=True;Pooling=False;Connect Timeout=10;Encrypt=True;TrustServerCertificate=True;Application Name=RAC-Synthetic-Batch-Diagnostic')
$created=$false;$marked=$false;$identity=$null;$phase='CONNECT';$completed=0;$failure=$null;$cleanup=$false
function Invoke-Scalar([string]$sql){
 $cmd=$conn.CreateCommand()
 try{$cmd.CommandText=$sql;$cmd.CommandTimeout=60;return $cmd.ExecuteScalar()}finally{$cmd.Dispose()}
}
function Invoke-NonQuery([string]$sql){
 $cmd=$conn.CreateCommand()
 try{$cmd.CommandText=$sql;$cmd.CommandTimeout=90;[void]$cmd.ExecuteNonQuery()}finally{$cmd.Dispose()}
}
function Assert-LocalDb {
 if([int](Invoke-Scalar "SELECT CAST(SERVERPROPERTY('IsLocalDB') AS int);") -ne 1){throw 'Not LocalDB.'}
}
function Assert-OwnedDb {
 if((Invoke-Scalar 'SELECT DB_NAME();') -ne $db -or [int](Invoke-Scalar 'SELECT DB_ID();') -ne $identity -or
  (Invoke-Scalar "SELECT CONVERT(nvarchar(64),value) FROM sys.extended_properties WHERE class=0 AND name=N'RacDrillOwner';") -cne $run){throw 'GUID DB identity/marker mismatch.'}
}
try {
 $conn.Open()
 Assert-LocalDb
 $phase='CREATE_GUID_DB'
 if((Invoke-Scalar "SELECT DB_ID(N'$db');") -isnot [DBNull]){throw 'GUID database collision.'}
 Invoke-NonQuery "CREATE DATABASE [$db];"
 $created=$true
 $identity=[int](Invoke-Scalar "SELECT DB_ID(N'$db');")
 if($identity -le 4){throw 'Unexpected database identity.'}
 $conn.ChangeDatabase($db)
 if((Invoke-Scalar 'SELECT DB_NAME();') -ne $db -or [int](Invoke-Scalar 'SELECT DB_ID();') -ne $identity -or
  [int](Invoke-Scalar 'SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;') -ne 0){throw 'Expected empty GUID database.'}
 Invoke-NonQuery "EXEC sys.sp_addextendedproperty @name=N'RacDrillOwner',@value=N'$run';"
 $marked=$true
 Assert-OwnedDb
 foreach($batch in $batches){
  $phase='APPLY_BATCH'
  Assert-OwnedDb
  try {
   Invoke-NonQuery $batch.Text
   $completed++
   "BATCH_OK ordinal=$($batch.Ordinal) migration=$($batch.MigrationId)"
  }catch{
   $ex=$_.Exception
   while($null -ne $ex -and $ex -isnot [System.Data.SqlClient.SqlException]){$ex=$ex.InnerException}
   if($null -eq $ex){$failure=[pscustomobject]@{Ordinal=$batch.Ordinal;MigrationId=$batch.MigrationId;Number=0;LineNumber=0;GlobalLine=0;Category='NON_SQL_EXCEPTION'};break}
   $err=@($ex.Errors | Where-Object {$_.Class -ge 11} | Select-Object -First 1)
   if($err.Count -eq 0){$err=@($ex.Errors | Select-Object -First 1)}
   $number=if($err.Count -eq 1){[int]$err[0].Number}else{[int]$ex.Number}
   $line=if($err.Count -eq 1){[int]$err[0].LineNumber}else{[int]$ex.LineNumber}
   $failure=[pscustomobject]@{Ordinal=$batch.Ordinal;MigrationId=$batch.MigrationId;Number=$number;LineNumber=$line;GlobalLine=($batch.StartLine+$line-1);Category='SQL_ERROR'}
   break
  }
 }
 if($null -eq $failure){
  $phase='VERIFY_HISTORY'
  Assert-OwnedDb
  if([int](Invoke-Scalar 'SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;') -ne 38){throw 'History count mismatch.'}
 }
}catch{
 $failure=[pscustomobject]@{Ordinal=0;MigrationId='NONE';Number=0;LineNumber=0;GlobalLine=0;Category="GUARD_OR_FAILURE_$phase"}
}finally{
 if($created){
  try{
   if(!$marked){throw 'Ownership marker not established; cleanup must be reviewed.'}
   if($conn.State -ne [Data.ConnectionState]::Open){$conn.Open();Assert-LocalDb;$conn.ChangeDatabase($db)}
   Invoke-NonQuery 'IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;'
   Assert-OwnedDb
   $conn.ChangeDatabase('master')
   Assert-LocalDb
   if([int](Invoke-Scalar "SELECT DB_ID(N'$db');") -ne $identity){throw 'DB cleanup identity mismatch.'}
   Invoke-NonQuery "DROP DATABASE [$db];"
   if((Invoke-Scalar "SELECT DB_ID(N'$db');") -isnot [DBNull]){throw 'GUID DB still exists.'}
   $cleanup=$true
  }catch{ "CLEANUP_BLOCKED run=$run" }
 }else{$cleanup=$true}
 $conn.Dispose()
}
if($null -ne $failure){
 [pscustomobject]@{Status='DIAGNOSTIC_FAILED';Run=$run;Completed=$completed;Ordinal=$failure.Ordinal;MigrationId=$failure.MigrationId;Number=$failure.Number;LineNumber=$failure.LineNumber;GlobalLine=$failure.GlobalLine;Category=$failure.Category;CleanupVerified=$cleanup}
}else{
 [pscustomobject]@{Status='DIAGNOSTIC_PASSED_LOCALDB_ONLY';Run=$run;Completed=$completed;CleanupVerified=$cleanup}
}
