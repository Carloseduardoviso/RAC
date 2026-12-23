#Requires -Version 5.1
[CmdletBinding()]
param(
 [switch]$Execute,
 [string]$SchemaSqlPath,
 [string]$SchemaSha256
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$PinnedApi='sha256:1ab07043a5b8a32ca3f9fbfcc6d68ac71be38583821fc1550b77ce7b8aa6ddc7'
$PinnedWeb='sha256:0e1e0095bb5a72054dd2a88bf0e9c35e0c8be76f2f816e3d3b10f2f6690c9ff1'
$PinnedSql='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'
$PinnedSchema='30d8e9ab0c19d1fde29be2692b26fd3c9d674b00'
$PinnedSchemaSha256='54CB37AC899683417CC1372CDE0207918C99F52135B67B1FFE6847A69CA725D6'
if (!$Execute) {
 [pscustomobject]@{Mode='PLAN_ONLY';Api=$PinnedApi;Web=$PinnedWeb;Sql=$PinnedSql;Schema=$PinnedSchema;
 Worker='RacPaperMonitoringWorker in API';Network='internal only, no published ports';RealOrders=$false;TestnetOrders=$false}
 return
}
# Require a separately reviewed pinned-commit EF-generated script and hash.
if (!$SchemaSqlPath -or $SchemaSha256 -notmatch '^[A-Fa-f0-9]{64}$') { throw 'Reviewed schema file and SHA256 are required.' }
$schema=Get-Item -LiteralPath $SchemaSqlPath
if ($schema.PSIsContainer -or $schema.Length -lt 1000 -or $schema.Length -gt 30MB -or
    ($schema.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or
    (Get-FileHash -LiteralPath $schema.FullName -Algorithm SHA256).Hash -ne $SchemaSha256) {throw 'Schema file rejected.'}
# A migration script is not an interactive sqlcmd program. Explicitly refuse meta-commands.
if (Select-String -LiteralPath $schema.FullName -Pattern '^\s*(:|!!)' -Quiet) {throw 'Schema contains sqlcmd meta-command.'}
if($SchemaSha256 -ne $PinnedSchemaSha256){throw 'Schema digest is not the reviewed pinned artifact.'}
$expectedSchema=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Worktrees\Stage02-FullRecoverySchema-30d8e9a\rac-drill-schema.sql'
if($schema.FullName -ne $expectedSchema -or ($schema.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Expected generated schema in pinned checkout.'}
Import-Module (Join-Path $PSScriptRoot 'RacFullRecoverySchemaGuard.psm1') -Force
Assert-RacSchemaTriggerBatches ([IO.File]::ReadAllText($schema.FullName))
$script:operationStage='PREFLIGHT'
function Set-DrillStage([ValidateSet('PREFLIGHT','ORIGINAL_SNAPSHOT','ISOLATION_SETUP','SQL_PRIMARY_READY','CREATE_DB','ASSERT_EMPTY_DB','SCHEMA_APPLY','RUNTIME_BOOTSTRAP','API_WEB_PRIMARY','PRIMARY_BASELINE','BACKUP_VERIFY','LOSS_SIMULATION','SQL_RESTORE_READY','RESTORE_VERIFY','DBCC_CHECKDB','RUNTIME_RESTORE','API_WEB_RESTORE','WORKER_MONITOR','CLEANUP')][string]$stage){
 $script:operationStage=$stage
 Write-Host "STAGE=$stage"
}
function Get-SafeDockerFailure([string]$operation,[int]$exitCode,[string[]]$output,[string]$stage){
 $joined=$output -join [char]10
 $numbers=@([regex]::Matches($joined,'(?im)^Msg\s+(\d{1,6}),\s+Level\s+\d{1,2}') | ForEach-Object {$_.Groups[1].Value} | Select-Object -Unique -First 5)
 $category=if($numbers.Count -gt 0){'SQL_MESSAGE'}elseif($joined -match '(?im)^Sqlcmd: Error:'){'SQL_CLIENT'}else{'DOCKER'}
 return "Docker operation failed: $operation stage=$stage exit=$exitCode category=$category sqlMsg=$($numbers -join ',')"
}
function Test-Resources {
 $cpu=(Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
 $mem=(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
 if ($null -eq $cpu -or $null -eq $mem -or $cpu -ge 80 -or $mem -lt 8388608) {throw 'Resource guard: CPU <80%, RAM >=8GiB required.'}
 Write-Host "GUARD cpu=$cpu freeKiB=$mem"
}
Test-Resources; Start-Sleep -Seconds 2; Test-Resources
function Invoke-Docker([string[]]$Arguments) {
 # All arguments are test-generated; secrets carried only by process environment or synthetic file.
 $priorPreference=$ErrorActionPreference
 try { $ErrorActionPreference="Continue"; $output=@(& docker @Arguments 2>&1); $exit=$LASTEXITCODE }
 finally { $ErrorActionPreference=$priorPreference }
 if ($exit -ne 0) {throw (Get-SafeDockerFailure $Arguments[0] $exit @($output | ForEach-Object {$_.ToString()}) $script:operationStage)}
 return ($output -join "`n").Trim()
}
# Never act on a remotely selected Docker daemon or a context with a TCP endpoint.
$dockerContext=Invoke-Docker @('context','show')
$dockerEndpoint=Invoke-Docker @('context','inspect','--format','{{.Endpoints.docker.Host}}',$dockerContext)
$localPipe='^npipe:////\./pipe/(docker_engine|dockerDesktopLinuxEngine)$'
if($dockerEndpoint -notmatch $localPipe -or ($env:DOCKER_HOST -and $env:DOCKER_HOST -notmatch $localPipe) -or
   (Invoke-Docker @('info','--format','{{.OSType}}')) -ne 'linux'){throw 'Expected local Docker Desktop Linux daemon.'}
foreach ($image in @($PinnedApi,$PinnedWeb,$PinnedSql)) {
 if ((Invoke-Docker @('image','inspect','--format','{{.Id}}',$image)) -ne $image) {throw 'Pinned local image missing.'}
}
$run=[guid]::NewGuid().ToString('N')
$prefix="rac-drill-$run"
$label="rac.drill.id=$run"
$db="RAC_DRILL_$run"
$network="$prefix-net"
$containers=[Collections.Generic.List[object]]::new()
$volumes=[Collections.Generic.List[string]]::new()
$networkMade=$false
$cleanupFailures=[Collections.Generic.List[string]]::new()
$auditParent=Get-Item -LiteralPath (Join-Path $env:LOCALAPPDATA 'RAC-Viso-Audit')
if(!$auditParent.PSIsContainer -or ($auditParent.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Unexpected artifact parent.'}
$dir=Join-Path $auditParent.FullName $prefix
if (Test-Path -LiteralPath $dir) {throw 'Artifact collision.'}
New-Item -ItemType Directory -Path $dir | Out-Null
if (((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Unexpected artifact directory."}
$sa="Drill!$([guid]::NewGuid().ToString('N'))aA1"
$runtime="Drill!$([guid]::NewGuid().ToString('N'))aA1"
$env:MSSQL_SA_PASSWORD=$sa
$env:SQLCMDPASSWORD=$sa
$env:RAC_SQLSERVER_CONNECTION="Server=sql,1433;Database=$db;User Id=rac_drill_runtime;Password=$runtime;Encrypt=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
function Assert-DrillLabel([string]$json,[string]$expectedRun) {
 # Windows PowerShell 5 strips nested quotes in native arguments. Fetch JSON
 # labels separately; never interpolate a label key into a Docker Go template.
 $labels=$json | ConvertFrom-Json
 if($null -eq $labels -or $labels.'rac.drill.id' -ne $expectedRun){throw 'Resource ownership label mismatch.'}
}
function Assert-OwnedNetwork {
 $actual=Invoke-Docker @('network','inspect','--format','{{.ID}} {{.Name}} {{.Internal}}',$network)
 if($actual -ne "$networkId $network true"){throw 'Network identity/internal mismatch.'}
 Assert-DrillLabel (Invoke-Docker @('network','inspect','--format','{{json .Labels}}',$network)) $run
}
function Assert-OwnedVolume([string]$volume) {
 if((Invoke-Docker @('volume','inspect','--format','{{.Name}}',$volume)) -ne $volume){throw 'Volume identity mismatch.'}
 Assert-DrillLabel (Invoke-Docker @('volume','inspect','--format','{{json .Labels}}',$volume)) $run
}
function Assert-OwnedContainer($item) {
 $actual=Invoke-Docker @('container','inspect','--format','{{.Id}} {{.Name}}',$item.Id)
 if ($actual -ne "$($item.Id) /$($item.Name)") {throw 'Container ownership mismatch.'}
 Assert-DrillLabel (Invoke-Docker @('container','inspect','--format','{{json .Config.Labels}}',$item.Id)) $run
}
function Assert-Isolated($item) {
 Assert-OwnedContainer $item
 $actual=Invoke-Docker @('container','inspect','--format','{{len .NetworkSettings.Networks}} {{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{end}} {{if .HostConfig.PortBindings}}{{len .HostConfig.PortBindings}}{{else}}0{{end}} {{if .HostConfig.Binds}}{{len .HostConfig.Binds}}{{else}}0{{end}}',$item.Id)
 if ($actual -ne "1 $network 0 0") {throw "Container network/bind isolation mismatch."}
 $mounts=Invoke-Docker @('container','inspect','--format','{{range .Mounts}}{{.Type}}:{{.Name}}:{{.Destination}};{{end}}',$item.Id)
 $expectedMount=if($item.Volume){"volume:$($item.Volume):/var/opt/mssql;"}else{''}
 if($mounts -ne $expectedMount){throw 'Unexpected mount; no execution authorized.'}
 $dns=Invoke-Docker @('container','inspect','--format','{{json .HostConfig.Dns}}',$item.Id)
 if($dns -ne '["127.0.0.1"]'){throw 'DNS isolation mismatch.'}
}
function New-Volume([string]$suffix) {
 $name="$prefix-$suffix"
 if ((Invoke-Docker @('volume','create','--label',$label,$name)) -ne $name) {throw 'Volume creation mismatch.'}
 Assert-OwnedVolume $name
 $volumes.Add($name)
 return $name
}
function New-Container([string]$suffix,[string[]]$extra,[string]$image,[string]$volume="") {
 $name="$prefix-$suffix"
 Assert-OwnedNetwork
 # docker create is reversible and inert: inspect ownership/network before start.
 $id=Invoke-Docker (@('create','--pull','never','--name',$name,'--label',$label,'--network',$network,
  '--dns','127.0.0.1','--restart','no')+$extra+@($image))
 $item=[pscustomobject]@{Id=$id;Name=$name;Volume=$volume}
 $containers.Add($item)
 Assert-Isolated $item
 [void](Invoke-Docker @('start',$id))
 return $item
}
function Remove-OwnedContainer($item) {
 Assert-OwnedContainer $item
 [void](Invoke-Docker @('rm','-f',$item.Id))
 [void]$containers.Remove($item)
}
function Sql($item,[string]$database,[string]$query) {
 Assert-Isolated $item
 return Invoke-Docker @('exec','-e','SQLCMDPASSWORD',$item.Id,'/opt/mssql-tools18/bin/sqlcmd',
   '-S','127.0.0.1','-U','sa','-C','-b','-l','5','-t','90','-d',$database,'-h','-1','-W','-Q',$query)
}
function Wait-Ready([scriptblock]$probe,[int]$seconds) {
 $sw=[Diagnostics.Stopwatch]::StartNew()
 do {
   try { if (& $probe) { return } } catch {}
   Start-Sleep -Seconds 2
 } while ($sw.Elapsed.TotalSeconds -lt $seconds)
 throw "Readiness timeout stage=$script:operationStage."
}
function Copy-Sql($item,[string]$file,[string]$target,[string]$database,[string]$expectedHash="") {
 Assert-Isolated $item
 if($expectedHash -and (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expectedHash){throw 'Schema artifact changed before copy.'}
 [void](Invoke-Docker @('cp',$file,"$($item.Id):$target"))
 if($expectedHash){
  $containerHash=Invoke-Docker @('exec',$item.Id,'sha256sum',$target)
  if(($containerHash -split '\s+')[0] -ne $expectedHash){throw 'Copied schema digest mismatch.'}
 }
 [void](Invoke-Docker @('exec','-e','SQLCMDPASSWORD',$item.Id,'/opt/mssql-tools18/bin/sqlcmd','-S','127.0.0.1',
   '-U','sa','-C','-b','-l','5','-t','120','-d',$database,'-i',$target))
}
function Start-Sql([string]$suffix,[string]$volume) {
 $item=New-Container $suffix @('--network-alias','sql','--cpus','2','--memory','3g','-e','ACCEPT_EULA=Y',
    '-e','MSSQL_PID=Developer','-e','MSSQL_SA_PASSWORD','--mount',"type=volume,src=$volume,dst=/var/opt/mssql") $PinnedSql $volume
 Wait-Ready { (Sql $item 'master' 'SET NOCOUNT ON; SELECT 1;') -eq '1' } 120
 return $item
}
function Start-Api([string]$suffix) {
 return New-Container $suffix @('--network-alias','api','--cpus','1','--memory','768m',
   '-e','RAC_SQLSERVER_CONNECTION','-e','ASPNETCORE_ENVIRONMENT=Production','-e','Rac__MarketData__Enabled=false',
   '-e','RealOrdersEnabled=false','-e','TestnetOrdersEnabled=false','-e','Specialists__Daniel__Enabled=false',
   '-e','Specialists__Gabriel__Enabled=false','-e','Specialists__Rafael__Enabled=false','-e','Specialists__Samuel__Enabled=false',
   '-e','Specialists__Miguel__Enabled=false','-e','Specialists__Lucas__Enabled=false') $PinnedApi
}
function Start-Web([string]$suffix) {
 return New-Container $suffix @('--cpus','1','--memory','512m','-e','RacApi__BaseUrl=http://api:8080',
   '-e','ASPNETCORE_ENVIRONMENT=Production') $PinnedWeb
}
function Read-HealthById([string]$id) {
 $shell="exec 3<>/dev/tcp/127.0.0.1/8080; printf 'GET /api/health HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3; cat <&3"
 $response=Invoke-Docker @('exec',$id,'timeout','8','bash','-ec',$shell)
 return ($response -match '^HTTP/1\.1 200 ' -and $response -match '"status"\s*:\s*"ok"' -and $response -match '"project"\s*:\s*"RAC"' -and $response -match '"environment"\s*:\s*"SIMULACAO_LOCAL"' -and $response -match '"realOrdersEnabled"\s*:\s*false' -and
    $response -match '"testnetOrderEnabled"\s*:\s*false')
}
function Health($item) {
 Assert-Isolated $item
 return Read-HealthById $item.Id
}
function Original-Snapshot {
 $lines=@()
 foreach($name in @('rac-isolated-sql-1','rac-isolated-api-1','rac-isolated-web-1')){
  $state=Invoke-Docker @('container','inspect','--format','{{.Id}} {{.Name}} {{.State.Running}}',$name)
  if($state -notmatch ('^[0-9a-f]{64} /'+[regex]::Escape($name)+' true$')){throw 'Original service identity/running check failed.'}
  $lines+=$state
 }
 $originalApiId=($lines[1] -split ' ')[0]
 if(!(Read-HealthById $originalApiId)){throw 'Original API health/false flags not verified.'}
 return ($lines -join ';')
}
$operationalBefore=$null
try {
 Set-DrillStage ORIGINAL_SNAPSHOT
 $operationalBefore=Original-Snapshot
 Set-DrillStage ISOLATION_SETUP
 # The GUID is new; do not attach to any preexisting network, container, or volume.
 $networkId=Invoke-Docker @('network','create','--driver','bridge','--internal','--label',$label,$network)
 $networkMade=$true
 Assert-OwnedNetwork
 $primaryVolume=New-Volume 'primary'
 $restoredVolume=New-Volume 'restored'
 Set-DrillStage SQL_PRIMARY_READY
 $sql=Start-Sql 'sql-primary' $primaryVolume
 Set-DrillStage CREATE_DB
 [void](Sql $sql 'master' "CREATE DATABASE [$db];")
 Set-DrillStage ASSERT_EMPTY_DB
 if((Sql $sql $db "SET NOCOUNT ON; SELECT CASE WHEN DB_NAME()='$db' AND NOT EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0) THEN 1 ELSE 0 END;") -ne '1'){throw 'Fresh GUID database is not empty.'}
 Set-DrillStage SCHEMA_APPLY
 Copy-Sql $sql $schema.FullName '/tmp/rac-drill-schema.sql' $db $PinnedSchemaSha256
 if((Sql $sql $db "SET NOCOUNT ON; SELECT CONCAT(COUNT(*),':',MAX(MigrationId)) FROM dbo.__EFMigrationsHistory;") -ne '38:20261203170315_HumanScientificDecisionAudit'){throw 'Pinned migration history mismatch.'}
 if((Sql $sql $db "SET NOCOUNT ON; SELECT COUNT(*) FROM sys.triggers WHERE is_ms_shipped=0 AND is_disabled=0;") -ne '7'){throw 'Pinned trigger inventory mismatch.'}
 Set-DrillStage RUNTIME_BOOTSTRAP
 # Only this synthetic SQL instance receives a new runtime identity.
 # The pinned old image uses this older runtime profile, not the HEAD profile.
 $bootstrap=Join-Path $dir 'bootstrap.sql'
 @"
SET NOCOUNT ON;
IF DB_NAME() <> '$db' THROW 51000,'Wrong drill database',1;
CREATE LOGIN rac_drill_runtime WITH PASSWORD='$runtime';
CREATE USER rac_drill_runtime FOR LOGIN rac_drill_runtime;
CREATE ROLE rac_runtime AUTHORIZATION dbo;
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::rac TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.IndependentResearchFreezes TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.IndependentResearchEvidence TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.OrganizationLifecycle TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.CollectiveMemoryReviews TO rac_runtime;
IF OBJECT_ID('dbo.__EFMigrationsHistory') IS NOT NULL GRANT SELECT ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
ALTER ROLE rac_runtime ADD MEMBER rac_drill_runtime;
EXEC('CREATE SCHEMA racdrill AUTHORIZATION dbo;');
CREATE TABLE racdrill.Checkpoints (Id int NOT NULL PRIMARY KEY, RecordedUtc datetimeoffset NOT NULL, ValueHash char(64) NOT NULL);
"@ | Set-Content -LiteralPath $bootstrap -Encoding utf8
 Copy-Sql $sql $bootstrap '/tmp/rac-drill-bootstrap.sql' $db
 Set-DrillStage API_WEB_PRIMARY
 $api=Start-Api 'api-primary'; $web=Start-Web 'web-primary'
 Wait-Ready { Health $api } 90
 Wait-Ready { Health $web } 90
 Set-DrillStage PRIMARY_BASELINE
 $safeState="SET NOCOUNT ON; SELECT CASE WHEN EXISTS(SELECT 1 FROM rac.PaperAccounts WHERE Id=1 AND Running=0) AND NOT EXISTS(SELECT 1 FROM rac.Orders) AND NOT EXISTS(SELECT 1 FROM rac.Positions) AND NOT EXISTS(SELECT 1 FROM rac.PaperPositions) AND NOT EXISTS(SELECT 1 FROM rac.PaperFills) AND NOT EXISTS(SELECT 1 FROM rac.TestnetOrders) AND NOT EXISTS(SELECT 1 FROM rac.TestnetExecutionStates WHERE Enabled=1) THEN 1 ELSE 0 END;"
 Wait-Ready { (Sql $sql $db $safeState) -eq '1' } 90
 $sampleQuery="SET NOCOUNT ON; SELECT COALESCE(MAX(Id),0) FROM rac.PaperMonitorSamples WHERE Running=0;"
 Wait-Ready { [long](Sql $sql $db $sampleQuery) -gt 0 } 90
 $oldSample=[long](Sql $sql $db $sampleQuery)
 $checkpointQuery="SET NOCOUNT ON; SELECT CONCAT(Tick,':',CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),StateJson)),2)) FROM rac.SimulationCheckpoints WHERE Id=1;"
 $oldCheckpoint=Sql $sql $db $checkpointQuery
 if ($oldCheckpoint -notmatch '^0:[0-9A-F]{64}$') {throw 'Expected paused synthetic simulation checkpoint.'}
 $hash1=('A'*64);$hash2=('B'*64)
 [void](Sql $sql $db "SET NOCOUNT ON; INSERT racdrill.Checkpoints VALUES(1,SYSUTCDATETIME(),'$hash1');")
 $clock1=Sql $sql $db "SET NOCOUNT ON; SELECT CONVERT(varchar(40),RecordedUtc,127) FROM racdrill.Checkpoints WHERE Id=1;"
 if ((Sql $sql $db $safeState) -ne "1") {throw "Pre-backup no-order invariant failed."}
 Set-DrillStage BACKUP_VERIFY
 $backupTimer=[Diagnostics.Stopwatch]::StartNew()
 $backupPath='/var/opt/mssql/data/rac-drill.bak'
 [void](Sql $sql 'master' "BACKUP DATABASE [$db] TO DISK='$backupPath' WITH INIT,CHECKSUM; RESTORE VERIFYONLY FROM DISK='$backupPath' WITH CHECKSUM;")
 $backupTimer.Stop()
 $backupFile=Join-Path $dir 'recovery.bak'
 [void](Invoke-Docker @('cp',"$($sql.Id):$backupPath",$backupFile))
 $backupDigest=(Get-FileHash -LiteralPath $backupFile -Algorithm SHA256).Hash
 [void](Sql $sql $db "SET NOCOUNT ON; INSERT racdrill.Checkpoints VALUES(2,SYSUTCDATETIME(),'$hash2');")
 $clock2=Sql $sql $db "SET NOCOUNT ON; SELECT CONVERT(varchar(40),RecordedUtc,127) FROM racdrill.Checkpoints WHERE Id=2;"
 $lostCount=Sql $sql $db "SET NOCOUNT ON; SELECT COUNT(*) FROM racdrill.Checkpoints;"
 if ($lostCount -ne '2') {throw 'Second checkpoint not committed.'}
 $rpoMs=([DateTimeOffset]::Parse($clock2)-[DateTimeOffset]::Parse($clock1)).TotalMilliseconds
 if ($rpoMs -lt 0) {throw 'Invalid checkpoint clocks.'}
 Set-DrillStage LOSS_SIMULATION
 $recovery=[Diagnostics.Stopwatch]::StartNew()
 # Destruction is limited to exact disposable containers; no volume or live service removed here.
 Remove-OwnedContainer $web; Remove-OwnedContainer $api; Remove-OwnedContainer $sql
 Set-DrillStage SQL_RESTORE_READY
 $restored=Start-Sql 'sql-restored' $restoredVolume
 if ((Get-FileHash -LiteralPath $backupFile -Algorithm SHA256).Hash -ne $backupDigest) {throw 'Backup digest changed.'}
 [void](Invoke-Docker @('cp',$backupFile,"$($restored.Id):/tmp/rac-drill.bak"))
 Set-DrillStage RESTORE_VERIFY
 [void](Sql $restored 'master' "RESTORE VERIFYONLY FROM DISK='/tmp/rac-drill.bak' WITH CHECKSUM; RESTORE DATABASE [$db] FROM DISK='/tmp/rac-drill.bak' WITH CHECKSUM,RECOVERY;")
 $got=Sql $restored $db "SET NOCOUNT ON; SELECT CONCAT(Id,':',ValueHash) FROM racdrill.Checkpoints ORDER BY Id;"
 if ($got -ne "1:$hash1" -or (Sql $restored $db $checkpointQuery) -ne $oldCheckpoint) {throw 'Restored checkpoint evidence mismatch.'}
 Set-DrillStage DBCC_CHECKDB
 [void](Sql $restored $db "DBCC CHECKDB ([$db]) WITH NO_INFOMSGS;")
 if((Sql $restored $db $safeState) -ne '1'){throw 'Restored DB no-order invariant failed.'}
 $restoredBaselineSample=[long](Sql $restored $db $sampleQuery)
 if($restoredBaselineSample -lt $oldSample){throw 'Restored worker baseline missing.'}
 $freshSampleQuery="SET NOCOUNT ON; SELECT COALESCE(MAX(Id),0) FROM rac.PaperMonitorSamples WHERE Running=0 AND RecordedUtc >= DATEADD(second,-120,SYSUTCDATETIME());"
 Set-DrillStage RUNTIME_RESTORE
 $identity=Join-Path $dir 'runtime-restore.sql'
 @"
IF DB_NAME() <> '$db' THROW 51000,'Wrong drill database',1;
CREATE LOGIN rac_drill_runtime WITH PASSWORD='$runtime';
ALTER USER rac_drill_runtime WITH LOGIN=rac_drill_runtime;
"@ | Set-Content -LiteralPath $identity -Encoding utf8
 Copy-Sql $restored $identity '/tmp/runtime-restore.sql' $db
 $sqlMs=$recovery.ElapsedMilliseconds
 Set-DrillStage API_WEB_RESTORE
 $api2=Start-Api 'api-restored'
 Wait-Ready { Health $api2 } 90
 $apiMs=$recovery.ElapsedMilliseconds
 $web2=Start-Web 'web-restored'
 Wait-Ready { Health $web2 } 90
 $webMs=$recovery.ElapsedMilliseconds
 # A monitor sample committed AFTER the restored baseline proves the in-process monitoring
 # worker executed; the main paused simulation worker has no observable tick heartbeat.
 Set-DrillStage WORKER_MONITOR
 Wait-Ready { [long](Sql $restored $db $freshSampleQuery) -gt $restoredBaselineSample } 110
 if ((Sql $restored $db $safeState) -ne '1' -or (Sql $restored $db $checkpointQuery) -ne $oldCheckpoint) {throw 'Post-recovery paused/no-order invariant failed.'}
 $recovery.Stop()
 $result=[pscustomobject]@{Status='TECHNICAL_DRILL_PASSED';Run=$run;Schema=$PinnedSchema;
  Api=$PinnedApi;Web=$PinnedWeb;Sql=$PinnedSql;BackupSha256=$backupDigest;BackupMs=$backupTimer.ElapsedMilliseconds;
  RpoMs=$rpoMs;RtoSqlMs=$sqlMs;RtoApiMs=$apiMs;RtoWebMs=$webMs;RtoMonitoringWorkerMs=$recovery.ElapsedMilliseconds;
  Worker='PAPER monitoring in-process only';MainTickWorker='NOT_OBSERVED';RealOrders=$false;TestnetOrders=$false;OriginalIdsAndHealthUnchanged=$false;CleanupVerified=$false}
}
finally {
 Set-DrillStage CLEANUP
 # Fail closed on ownership mismatch: never force-remove unverified resources.
 foreach($item in @($containers.ToArray())) {
  try { Remove-OwnedContainer $item } catch { $cleanupFailures.Add($item.Name); Write-Warning "Cleanup blocked: $($item.Name)" }
 }
 foreach($volume in $volumes) {
  try {
   Assert-OwnedVolume $volume
   [void](Invoke-Docker @('volume','rm',$volume))
  }catch{ $cleanupFailures.Add($volume); Write-Warning "Cleanup blocked: $volume" }
 }
 if ($networkMade) {
  try {
   Assert-OwnedNetwork
   [void](Invoke-Docker @('network','rm',$networkId))
  }catch{$cleanupFailures.Add($network); Write-Warning "Cleanup blocked: $network"}
 }
 try {
  foreach($query in @(@('ps','-aq','--filter',"label=$label"),@('volume','ls','-q','--filter',"label=$label"),@('network','ls','-q','--filter',"label=$label"))){
   if(![string]::IsNullOrWhiteSpace((Invoke-Docker $query))){throw 'GUID-labeled resources remain.'}
  }
 } catch {$cleanupFailures.Add('GUID-absence');Write-Warning 'GUID-labeled resource absence not verified.'}
 if($null -ne $operationalBefore){
  try {
   if((Original-Snapshot) -ne $operationalBefore){throw 'Original service identity changed.'}
  }catch{$cleanupFailures.Add('original-health');Write-Warning 'Original service identity/health unchanged not verified.'}
 }
 Remove-Item Env:MSSQL_SA_PASSWORD,Env:SQLCMDPASSWORD,Env:RAC_SQLSERVER_CONNECTION -ErrorAction SilentlyContinue
 # Only known synthetic artifacts, no recursive deletion or wildcard.
 foreach($fileName in @('bootstrap.sql','runtime-restore.sql','recovery.bak')) {
  $path=Join-Path $dir $fileName
  if(Test-Path -LiteralPath $path){
   $artifact=Get-Item -LiteralPath $path
   if($artifact.PSIsContainer -or ($artifact.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){
    $cleanupFailures.Add($fileName);Write-Warning 'Synthetic artifact ownership invalid.'
   }else{Remove-Item -LiteralPath $path -Force}
  }
 }
 if ((Test-Path -LiteralPath $dir) -and @(Get-ChildItem -LiteralPath $dir -Force).Count -eq 0) {Remove-Item -LiteralPath $dir}
}

if($cleanupFailures.Count -gt 0){throw 'Drill cleanup incomplete; no pass claimed.'}
$result.OriginalIdsAndHealthUnchanged=$true
$result.CleanupVerified=$true
$result
