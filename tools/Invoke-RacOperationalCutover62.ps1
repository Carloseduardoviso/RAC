#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('PlanOnly','Preflight','ExecuteSql')][string]$Mode='PlanOnly',
 [ValidatePattern('\A[a-f0-9]{32}\z')][string]$RunId,
 [ValidatePattern('\A[0-9a-f]{64}\z')][string]$TargetSqlContainerId,
 [ValidatePattern('\A[A-F0-9]{64}\z')][string]$ExpectedControllerSha,
 [switch]$ConfirmOperationalCutover)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$root='C:\Users\Carlos Eduardo\AppData\Local\RAC-Viso-Audit\Stage02-OperationalSql62'
$live='d1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07'
$image='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'
if($Mode -ceq 'PlanOnly'){
 if($ConfirmOperationalCutover){throw 'PlanOnly never accepts mutation confirmation.'}
 [pscustomobject]@{Mode='PLAN_ONLY';Target='RAC_Isolated';ExpectedOriginalMigrations=49;TargetMigrations=62;SqlContainerId=$live;Maintenance='Graceful stop of API and Web only';Backup='Encrypted fresh COPY_ONLY/CHECKSUM + private restore six digests';OnFailure='HOLD writers';OnSuccess='62 verified, HOLD for candidate startup';RealOrders=$false;Testnet=$false}
 return
}
if($env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or [IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne 'C:\Users\Carlos Eduardo\AppData\Local' -or (Split-Path -Parent $PSScriptRoot) -cne $root -or $TargetSqlContainerId -cne $live -or !$ExpectedControllerSha -or (Get-FileHash -LiteralPath $PSCommandPath).Hash -cne $ExpectedControllerSha){throw 'Host, target or controller pin refused.'}
if(($Mode -ceq 'ExecuteSql' -and (!$ConfirmOperationalCutover -or !$RunId)) -or ($Mode -ceq 'Preflight' -and $ConfirmOperationalCutover)){throw 'Explicit scoped confirmation required.'}
if(@(git -C $root status --porcelain).Count -or $LASTEXITCODE){throw 'Controller checkout not clean.'}
function Assert-Pin([string]$Path,[string]$Sha){
 $f=Get-Item -LiteralPath $Path
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $Path).Hash -cne $Sha){throw 'Controller dependency pin refused.'}
}
$harness=Join-Path $PSScriptRoot 'Test-RacOperationalSql62Fixture.ps1'
$compose=Join-Path $PSScriptRoot 'RacOperationalCutoverCompose.psm1'
$planModule=Join-Path $PSScriptRoot 'RacOperationalSql62Plan.psm1'
$cryptoHelper=Join-Path $PSScriptRoot 'Protect-RacOperationalBackup62.ps1'
$cryptoPin='A6E7E1D49D9047A655873C5BE5D9B831191F668DBD97764783A8CBB4181D3476'
Assert-Pin $harness '6C58F70BEB7197B237D202C53331C4D2EAD74E2E0D25D2B39520DA28EFF68724'
Assert-Pin $compose '5FF0EE8A73E3569CD80246C51A104591025E5301FA1C2D69FE0C934C6FF702C4'
Assert-Pin $planModule '386DA69CACDCD92514FC04939DBD3E137BB495898B068CF886B76FD71BFA66C0'
Assert-Pin $cryptoHelper $cryptoPin
Assert-Pin (Join-Path $root 'docs/ETAPA-02-17-STARTUP-CANDIDATO-62-EVIDENCIAS.md') '23AE2585E5DB7741B9DDF5F1295C08275808E5246C08678AFD0D073BB99F420E'
Import-Module $compose -Force;Import-Module $planModule -Force
$t=$null;$e=$null;$ast=[System.Management.Automation.Language.Parser]::ParseFile($harness,[ref]$t,[ref]$e)
if($e.Count){throw 'Pinned fixture parser refused.'}
foreach($n in @('Classify-CopyProcess','Read-GuardSample','Assert-IdleWorkers','Guard','Wait-FixtureResourceWindow','Invoke-CopyDocker','DockerText','Invoke-CopyShell','Assert-Regular','Assert-PrivateDir','New-PrivateDir','Assert-PrivateFile','Assert-Volume','Assert-OwnedContainer','Assert-Container','Original-Snapshot','Get-CopyReadyMarkerCommand','Classify-CopyReadyMarkerResult','Get-CopyReadyCommand','Classify-CopyReadyResult','Parse-Digests')){
 $f=@($ast.FindAll({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $n},$true))
 if($f.Count -ne 1){throw 'Pinned function anchor refused.'};. ([scriptblock]::Create($f[0].Extent.Text))
}
$run=if($RunId){$RunId}else{[guid]::NewGuid().ToString('N')}
$privateDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-Cutover-$run"
$currentSid=[Security.Principal.WindowsIdentity]::GetCurrent().User
$allowedSids=@(@($currentSid.Value,'S-1-5-18','S-1-5-32-544')|Select-Object -Unique)
$containerId=$null;$volumeMade=$false;$script:dirMade=$false
$labelKey='rac.operational.restoreproof.run';$label="$labelKey=$run";$name="rac-operational-restoreproof-$run";$volume="rac-operational-proof-data-$run"
$restoreCopy="RAC_UpgradeCopy_$run"
$script:stage='PREFLIGHT';$stopped=$false;$commitVerified=$false
function Stage([string]$s){$script:stage=$s;Write-Host "CUTOVER_STAGE=$s"}
function Assert-Tasks {
 $tasks=@(Get-ScheduledTask|Where-Object{$_.TaskName -like 'RAC-*'})
 $expected=@('RAC-Continuous-Ollama','RAC-Reviewed-Code-Executor','RAC-SQL-Backup-Daily','RAC-SQL-Backup-Monitor','RAC-Isolated-ContainerMetrics')
 if($tasks.Count -ne 5 -or @($tasks.TaskName|Select-Object -Unique).Count -ne 5 -or @($tasks|Where-Object{$_.TaskName -cnotin $expected}).Count){throw 'Unknown RAC task inventory.'}
 foreach($task in $tasks){
  $s=[string]$task.State
  if($task.TaskName -ceq 'RAC-Isolated-ContainerMetrics'){if($s -cne 'Disabled'){throw 'Unexpected metrics task enabled.'};continue}
  if($s -cne 'Ready'){throw 'RAC scheduled task active/unknown.'}
  $info=Get-ScheduledTaskInfo -InputObject $task
  $hasNext=$null -ne $info.NextRunTime -and [DateTime]$info.NextRunTime -gt [DateTime]::MinValue.AddDays(1)
  $trigger=@($task.Triggers|ForEach-Object{$_.CimClass.CimClassName})
  if($task.TaskName -cin @('RAC-Continuous-Ollama','RAC-Reviewed-Code-Executor')){
   if($trigger.Count -ne 1 -or $trigger[0] -cne 'MSFT_TaskLogonTrigger' -or $hasNext){throw 'Unexpected logon task schedule.'}
  }else{
   if($trigger.Count -ne 1 -or $trigger[0] -cne 'MSFT_TaskDailyTrigger' -or !$hasNext -or ([DateTimeOffset]$info.NextRunTime).ToUniversalTime() -le [DateTimeOffset]::UtcNow.AddMinutes(30)){throw 'RAC task due during maintenance.'}
  }
 }
}
function Assert-LiveSql {
 if((DockerText @('inspect','--format','{{.Id}}|{{.Image}}|{{.State.Running}}',$live)).Trim() -cne "$live|$image|true"){throw 'Original SQL identity drift.'}
}
function Stop-ExactWriter([string]$Id){
 if($Id -cnotmatch '\A[0-9a-f]{64}\z' -or (DockerText @('inspect','--format','{{.Id}}|{{.State.Running}}',$Id)).Trim() -cne "$Id|true"){throw 'Original writer identity/state refused.'}
 $docker='C:\Program Files\Docker\Docker\resources\bin\docker.exe'
 Assert-Pin $docker '4726A71DB9216B18CA4B7608DFCD49B9EF403C2F1C15E6F576D4C4A2DB2BAC1E'
 if((Get-Item -LiteralPath $docker).FullName -cne $docker){throw 'Docker executable path refused.'}
 $psi=[Diagnostics.ProcessStartInfo]::new($docker);$psi.UseShellExecute=$false;$psi.CreateNoWindow=$true;$psi.RedirectStandardOutput=$true;$psi.RedirectStandardError=$true
 foreach($a in @('--context','desktop-linux','stop','--time','-1',$Id)){$psi.ArgumentList.Add($a)}
 $proc=[Diagnostics.Process]::Start($psi)
 try{
  $out=$proc.StandardOutput.ReadToEndAsync();$err=$proc.StandardError.ReadToEndAsync()
  if(!$proc.WaitForExit(60000)){Write-Host "GRACEFUL_STOP_CLIENT_PENDING_PID=$($proc.Id)";throw 'Graceful stop pending; do not restart until resolved.'}
  if($proc.ExitCode -ne 0 -or (DockerText @('inspect','--format','{{.Id}}|{{.State.Running}}',$Id)).Trim() -cne "$Id|false"){throw 'Graceful stop proof refused.'}
 }finally{$proc.Dispose()}
}
function Save-PrivateJson([string]$Name,$Value){
 if($Name -cnotin @('baseline.json','preflight-receipt.json','transaction-launch.json','commit-result.json')){throw 'Receipt filename refused.'}
 Assert-PrivateDir;$marker=Join-Path $privateDir 'owner.marker';$null=Assert-PrivateFile $marker
 if([IO.File]::ReadAllText($marker) -cne "CUTOVER|$run|$live"){throw 'Receipt owner marker refused.'}
 $path=Join-Path $privateDir $Name
 $bytes=[Text.UTF8Encoding]::new($false).GetBytes((ConvertTo-Json -InputObject $Value -Depth 12 -Compress))
 $stream=[IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
 try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
 $null=Assert-PrivateFile $path
}
function Assert-Stopped([string]$Api,[string]$Web){
 foreach($id in @($Api,$Web)){if($id -cnotmatch '\A[0-9a-f]{64}\z' -or (DockerText @('inspect','--format','{{.Id}}|{{.State.Running}}',$id)).Trim() -cne "$id|false"){throw 'Original writer not stopped.'}}
 Assert-Tasks
}
function Invoke-ScopedSql([string]$Target,[string]$Database,[string]$Sql,[int]$Timeout=120){
 if($Target -ceq $live){Assert-LiveSql;if($Database -cne 'RAC_Isolated'){throw 'Live SQL database refused.'}}
 elseif($Target -ceq $containerId){Assert-Container;if($Database -cnotin @('master',$restoreCopy)){throw 'Restore proof database refused.'}}
 else{throw 'Unexpected SQL target.'}
 $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Sql))
 if($encoded.Length -gt 24000){throw 'Inline SQL exceeds safe command size.'}
 $shell='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; echo '+$encoded+' | base64 -d | /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -V 11 -r 1 -h -1 -W -s "|" -l 15 -t '+$Timeout+' -d '+$Database
 $r=Invoke-CopyShell $Target $shell -AllowFailure -TimeoutSeconds ([Math]::Min(300,$Timeout+20))
 $nums=@($r.Lines|ForEach-Object{if($_ -match '\bMsg\s+([0-9]+),'){$Matches[1]}}|Select-Object -Unique)
 if($r.Code -ne 0 -or $nums.Count -or ($r.Lines -join ' ') -match '(?i)timeout|timed out|SQL Server Error'){Write-Host "SQL_EXIT=$($r.Code) NATIVE_NUMBERS=$($nums -join ',')";throw 'Scoped SQL failed.'}
 @($r.Lines|ForEach-Object{$_.Trim()}|Where-Object{$_})
}
$identity=@'
SET NOCOUNT ON;
IF DB_NAME()<>N'RAC_Isolated' OR DB_ID()<=4 OR NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND state_desc='ONLINE' AND user_access_desc='MULTI_USER' AND is_trustworthy_on=0 AND is_db_chaining_on=0 AND is_auto_update_stats_async_on=0 AND is_broker_enabled=1)
 OR EXISTS(SELECT 1 FROM sys.service_queues WHERE is_ms_shipped=0) OR EXISTS(SELECT 1 FROM sys.conversation_endpoints) OR EXISTS(SELECT 1 FROM sys.transmission_queue) THROW 52200,'Operational target state',1;
IF NOT EXISTS(SELECT 1 FROM sys.database_principals u JOIN sys.server_principals l ON l.sid=u.sid JOIN sys.database_role_members m ON m.member_principal_id=u.principal_id JOIN sys.database_principals rp ON rp.principal_id=m.role_principal_id WHERE u.name=N'rac_api_runtime' AND l.name=N'rac_api_runtime' AND l.is_disabled=0 AND l.type='S' AND u.type='S' AND u.authentication_type_desc='INSTANCE' AND rp.name=N'rac_runtime' AND NOT EXISTS(SELECT 1 FROM sys.server_role_members rm WHERE rm.member_principal_id=l.principal_id) AND NOT EXISTS(SELECT 1 FROM sys.server_permissions p WHERE p.grantee_principal_id=l.principal_id AND NOT(p.class=100 AND p.major_id=0 AND p.permission_name='CONNECT SQL' AND p.state='G'))) THROW 52200,'Runtime mapping',1;
IF NOT EXISTS(SELECT 1 FROM rac.PaperAccounts) OR EXISTS(SELECT 1 FROM rac.PaperAccounts WHERE Running<>0 OR RiskLocked<>1) OR EXISTS(SELECT 1 FROM rac.TestnetExecutionStates WHERE Enabled<>0) THROW 52200,'PAPER/Testnet state',1;
IF EXISTS(SELECT 1 FROM sys.dm_exec_sessions s WHERE s.is_user_process=1 AND s.session_id<>@@SPID AND s.database_id=DB_ID()) OR EXISTS(SELECT 1 FROM sys.dm_exec_requests WHERE session_id<>@@SPID AND database_id=DB_ID()) OR EXISTS(SELECT 1 FROM sys.dm_tran_locks WHERE resource_database_id=DB_ID() AND request_session_id<>@@SPID) OR EXISTS(SELECT 1 FROM sys.dm_tran_database_transactions d JOIN sys.dm_tran_session_transactions s ON s.transaction_id=d.transaction_id WHERE d.database_id=DB_ID() AND s.session_id<>@@SPID) THROW 52201,'Other database activity',1;
SELECT CONCAT('LIVE_ID|',DB_ID(),'|',LOWER(REPLACE(CONVERT(varchar(36),database_guid),'-',''))) FROM sys.database_recovery_status WHERE database_id=DB_ID();
'@
try{
 Stage 'PREFLIGHT'
 Wait-FixtureResourceWindow|Out-Null;Assert-Tasks
 $pins=Assert-RacOperationalComposePins;$original=Original-Snapshot
 $initial=Parse-Digests @(Invoke-ScopedSql $live 'RAC_Isolated' (Get-RacOperationalBaselineDigestSql62 -Database RAC_Isolated))
 if($initial.Count -ne 6){throw 'Initial baseline inventory proof missing.'}
 if($Mode -ceq 'Preflight'){Write-Output 'OPERATIONAL_PREFLIGHT_READ_ONLY_OK';return}
 if(Test-Path -LiteralPath $privateDir){throw 'Cutover private directory collision.'}
 New-PrivateDir|Out-Null
 $marker=Join-Path $privateDir 'owner.marker'
 [IO.File]::WriteAllText($marker,"CUTOVER|$run|$live",[Text.UTF8Encoding]::new($false));$null=Assert-PrivateFile $marker
 $api=$pins.OriginalApiId;$web=$pins.OriginalWebId
 Stage 'GRACEFUL_QUIESCE';$stopped=$true
 Stop-ExactWriter $web
 Stop-ExactWriter $api
 Start-Sleep -Seconds 3
 Assert-Stopped $api $web
 Stage 'QUIESCED_BASELINE'
 $idLines=@(Invoke-ScopedSql $live 'RAC_Isolated' $identity)
 if($idLines.Count -ne 1 -or $idLines[0] -cnotmatch '\ALIVE_ID\|([0-9]+)\|([a-f0-9]{32})\z'){throw 'Live identity proof missing.'}
 $dbId=[int]$Matches[1];$dbGuid=$Matches[2];if($dbId -le 4){throw 'System database refused.'}
 $quiesced=[DateTimeOffset]::UtcNow
 $base=Parse-Digests @(Invoke-ScopedSql $live 'RAC_Isolated' (Get-RacOperationalBaselineDigestSql62 -Database RAC_Isolated))
 $dbcc=@(Invoke-ScopedSql $live 'RAC_Isolated' "SET NOCOUNT ON; DBCC CHECKDB ([RAC_Isolated]) WITH NO_INFOMSGS, ALL_ERRORMSGS; SELECT 'LIVE_BASELINE_DBCC_OK';" 180)
 if(($dbcc -join '|') -cne 'LIVE_BASELINE_DBCC_OK'){throw 'Live DBCC proof missing.'}
 Save-PrivateJson 'baseline.json' @{RunId=$run;SqlContainerId=$live;DatabaseId=$dbId;DatabaseGuid=$dbGuid;QuiescedUtc=$quiesced;Baseline=$base;OriginalApiId=$api;OriginalWebId=$web;DbccPassed=$true;HistoryCount=49;ObservedBeforeTransaction=$true}
 Assert-Stopped $api $web
 Stage 'FRESH_PROTECTED_BACKUP'
 $backStarted=[DateTimeOffset]::UtcNow;$remote="/var/opt/mssql/data/rac-cutover-$run.bak"
 if((Invoke-CopyDocker @('exec',$live,'test','!','-e',$remote) -AllowFailure).Code -ne 0){throw 'Original backup filename collision.'}
 $backupSql=@"
$identity
IF DB_ID()<>$dbId OR NOT EXISTS(SELECT 1 FROM sys.database_recovery_status WHERE database_id=DB_ID() AND LOWER(REPLACE(CONVERT(varchar(36),database_guid),'-',''))='$dbGuid') THROW 52202,'Backup target drift',1;
BACKUP DATABASE [RAC_Isolated] TO DISK=N'$remote' WITH COPY_ONLY,CHECKSUM,COMPRESSION;
RESTORE VERIFYONLY FROM DISK=N'$remote' WITH CHECKSUM;
SELECT 'LIVE_FRESH_BACKUP_VERIFIED';
"@
 $b=@(Invoke-ScopedSql $live 'RAC_Isolated' $backupSql 180)
 if(@($b|Where-Object{$_ -ceq 'LIVE_FRESH_BACKUP_VERIFIED'}).Count -ne 1){throw 'Fresh backup proof missing.'}
 $backCompleted=[DateTimeOffset]::UtcNow
 Invoke-CopyDocker @('exec','-u','0',$live,'chmod','600',$remote)|Out-Null
 if((DockerText @('exec',$live,'stat','-c','%u:%g:%a',$remote)).Trim() -cne '10001:10001:600'){throw 'Fresh backup private mode refused.'}
 $plain=Join-Path $privateDir 'fresh.bak';$enc=Join-Path $privateDir 'fresh.bak.enc';$round=Join-Path $privateDir 'fresh.round.bak'
 Invoke-CopyDocker @('cp',('{0}:{1}' -f $live,$remote),$plain)|Out-Null;$null=Assert-PrivateFile $plain
 $plainSha=(Get-FileHash -LiteralPath $plain).Hash
 if(((DockerText @('exec',$live,'sha256sum',$remote)).Trim() -split '\s+')[0] -cne $plainSha.ToLowerInvariant()){throw 'Original backup transport SHA mismatch.'}
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{$crypt=@(& powershell.exe -NoProfile -NonInteractive -File $cryptoHelper -RunId $run -PlainSha $plainSha -ExpectedHelperSha $cryptoPin -ConfirmOperationalBackup 2>&1);$rc=$LASTEXITCODE}finally{$ErrorActionPreference=$prior}
 if($rc -ne 0 -or $crypt.Count -ne 1 -or ([string]$crypt[0]) -cnotmatch '\AOPERATIONAL_CRYPTO_ROUNDTRIP_OK\|([A-F0-9]{64})\z'){throw 'Operational crypto proof refused.'}
 $encSha=$Matches[1];$null=Assert-PrivateFile $enc;$null=Assert-PrivateFile $round
 if((Get-FileHash -LiteralPath $enc).Hash -cne $encSha -or (Get-FileHash -LiteralPath $round).Hash -cne $plainSha){throw 'Encrypted backup proof drift.'}
 Stage 'PRIVATE_RESTORE_PROOF'
 Assert-Stopped $api $web;Guard
 if((Invoke-CopyDocker @('container','inspect',$name) -AllowFailure).Code -eq 0 -or (Invoke-CopyDocker @('volume','inspect',$volume) -AllowFailure).Code -eq 0){throw 'Proof resource collision.'}
 if((DockerText @('volume','create','--label',$label,$volume)).Trim() -cne $volume){throw 'Proof volume create failed.'}
 $volumeMade=$true;Assert-Volume
 if(Test-Path Env:MSSQL_SA_PASSWORD){throw 'Preexisting SA environment refused.'}
 $env:MSSQL_SA_PASSWORD='Rac!'+[guid]::NewGuid().ToString('N')+'a9'
 try{$containerId=(DockerText @('create','--pull','never','--name',$name,'--label',$label,'--network','none','--cpus','2','--memory','3g','--env','ACCEPT_EULA=Y','--env','MSSQL_PID=Developer','--env','MSSQL_AGENT_ENABLED=false','--env','MSSQL_SA_PASSWORD','--mount',"type=volume,source=$volume,target=/var/opt/mssql",$image)).Trim()}
 finally{Remove-Item Env:MSSQL_SA_PASSWORD -ErrorAction SilentlyContinue}
 Assert-Container;Invoke-CopyDocker @('start',$containerId)|Out-Null
 $clock=[Diagnostics.Stopwatch]::StartNew();$ready=$false
 while($clock.Elapsed.TotalSeconds -lt 180){
  Assert-Container;$r=Invoke-CopyShell $containerId (Get-CopyReadyMarkerCommand) -AllowFailure -TimeoutSeconds 8
  $cat=Classify-CopyReadyMarkerResult $r.Code $r.Lines
  if($cat -ceq 'MARKER_READY'){
   $r=Invoke-CopyShell $containerId (Get-CopyReadyCommand) -AllowFailure -TimeoutSeconds 8
   $cat=Classify-CopyReadyResult $r.Code $r.Lines
   if($cat -ceq 'READY'){$ready=$true;break}
   if($cat -cnotin @('TIMEOUT','NETWORK_UNAVAILABLE')){throw 'Restore proof readiness refused.'}
  }elseif($cat -cne 'MARKER_PENDING'){throw 'Restore proof startup marker refused.'}
  Start-Sleep -Seconds 2
 }
 if(!$ready){throw 'Restore proof readiness timeout.'}
 Guard 5242880;$proofRemote="/var/opt/mssql/data/restoreproof-$run.bak"
 Assert-Container;Invoke-CopyDocker @('cp',$round,('{0}:{1}' -f $containerId,$proofRemote))|Out-Null
 Invoke-CopyDocker @('exec','-u','0',$containerId,'chown','10001:0',$proofRemote)|Out-Null
 Invoke-CopyDocker @('exec','-u','0',$containerId,'chmod','600',$proofRemote)|Out-Null
 if(((DockerText @('exec',$containerId,'sha256sum',$proofRemote)).Trim() -split '\s+')[0] -cne $plainSha.ToLowerInvariant()){throw 'Restore proof backup SHA drift.'}
 $restoreSql=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'master' OR EXISTS(SELECT 1 FROM sys.databases WHERE database_id>4) THROW 52203,'Restore proof dedicated server required',1;
RESTORE VERIFYONLY FROM DISK=N'$proofRemote' WITH CHECKSUM;
RESTORE DATABASE [$restoreCopy] FROM DISK=N'$proofRemote' WITH CHECKSUM,
 MOVE N'RAC_Isolated' TO N'/var/opt/mssql/data/$restoreCopy.mdf',
 MOVE N'RAC_Isolated_log' TO N'/var/opt/mssql/data/$restoreCopy.ldf';
DBCC CHECKDB ([$restoreCopy]) WITH NO_INFOMSGS,ALL_ERRORMSGS;
SELECT 'CUTOVER_RESTORE_DBCC_OK';
"@
 $r=@(Invoke-ScopedSql $containerId 'master' $restoreSql 180)
 if(@($r|Where-Object{$_ -ceq 'CUTOVER_RESTORE_DBCC_OK'}).Count -ne 1){throw 'Restore proof DBCC missing.'}
 $backup=Parse-Digests @(Invoke-ScopedSql $containerId $restoreCopy (Get-RacOperationalBaselineDigestSql62 -Database $restoreCopy))
 foreach($k in $base.Keys){if($base[$k] -cne $backup[$k]){throw 'Restored baseline digest mismatch.'}}
 Assert-OwnedContainer;Invoke-CopyDocker @('rm','-f',$containerId)|Out-Null
 if((Invoke-CopyDocker @('container','inspect',$containerId) -AllowFailure).Code -eq 0){throw 'Proof container persists.'};$containerId=$null
 Assert-Volume;if((DockerText @('ps','-a','--filter',"volume=$volume",'--format','{{.ID}}')).Trim()){throw 'Proof volume attached.'}
 Invoke-CopyDocker @('volume','rm',$volume)|Out-Null
 if((Invoke-CopyDocker @('volume','inspect',$volume) -AllowFailure).Code -eq 0){throw 'Proof volume persists.'};$volumeMade=$false
 Assert-PrivateDir;foreach($f in @($plain,$round)){$null=Assert-PrivateFile $f;Remove-Item -LiteralPath $f -Force}
 Assert-LiveSql;Invoke-CopyDocker @('exec',$live,'rm','--',$remote)|Out-Null
 Write-Host 'LIVE_BACKUP_RESTORE_SIX_DIGESTS_OK'
 Stage 'TRANSACTION_PREPARE';Assert-Stopped $api $web
 $reverify=@(Invoke-ScopedSql $live 'RAC_Isolated' $identity)
 if(($reverify -join '|') -cne ($idLines -join '|')){throw 'Quiesced identity drift.'}
 $current=Parse-Digests @(Invoke-ScopedSql $live 'RAC_Isolated' (Get-RacOperationalBaselineDigestSql62 -Database RAC_Isolated))
 foreach($k in $base.Keys){if($base[$k] -cne $current[$k]){throw 'Live baseline changed since backup.'}}
 $forwardSha='87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23'
 $historySha='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB'
 $receipt=@{
 RunId=$run;HostName='DESKTOP-MI73RHO';DockerContext='desktop-linux';Database='RAC_Isolated';DatabaseId=$dbId;DatabaseGuid=$dbGuid;SqlContainerId=$live
 SourceCommit='ba40a889a5400a1ec1e7a868a301bf32b898e52e';CandidateSourceCommit='97924368f34fec4be2e120e8fdaf29f4b506c0f6'
 MaintenanceAuthorized=$true;OriginalHealthy=$true;BaselineDbccPassed=$true;SqlSecurityStateVerified=$true;ForwardSha=$forwardSha;RoleSha='251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF';ProbeSha='432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB'
 BaselineHistorySha=$historySha;BaselineCount=49;BaselineTableCount=65;BaselineRowsSha=$base.ROWS_SHA;BaselineAclSha=$base.ACL_SHA;BaselineMembershipSha=$base.MEMBERSHIP_SHA;BaselineSchemaSha=$base.SCHEMA_SHA;OrderStateSha=$base.ORDER_STATE_SHA
 OriginalApiImageId=$pins.OriginalApiImage;OriginalWebImageId=$pins.OriginalWebImage;CandidateApiImageId=$pins.CandidateApiImage;CandidateWebImageId=$pins.CandidateWebImage
 CandidateImagesRehearsed=$true;RollbackImagesRetained=$pins.RollbackImagesRetained;ServiceSpecificConfigValidated=$pins.ServiceSpecificConfigValidated;DedicatedRuntimeMapped=$true;TlsDpProtectionPreserved=$pins.ServiceSpecificConfigValidated
 RealOrdersEnabled=$false;TestnetOrderEnabled=$false;PaperRunning=$false;PaperRiskLocked=$true;WritersInventoried=$true;WritersQuiesced=$true;OtherWriterSessions=0
 QuiescedUtc=$quiesced;BackupStartedUtc=$backStarted;BackupCompletedUtc=$backCompleted;BackupDatabaseGuid=$dbGuid;BackupHistorySha=$historySha;BackupRowsSha=$backup.ROWS_SHA;BackupSha=$encSha
 BackupCopyOnly=$true;BackupChecksum=$true;BackupVerifyOnly=$true;BackupEncrypted=$true;BackupRoundTripVerified=$true;BackupRestoreProcedureValidated=$true;BackupBaselineRestoredAndVerified=$true
 }
 $artifact=Join-Path (Split-Path -Parent $root) "stage02-forward-49-to-62-$forwardSha.sql"
 $plan=New-RacOperationalSql62Plan -Preflight $receipt -NowUtc ([DateTimeOffset]::UtcNow) -ForwardPath $artifact -RolePath (Join-Path $root 'deploy/sql/runtime-role.sql') -ProbePath (Join-Path $root 'src/RAC.Infrastructure/RacSqlRuntimePermissionProbe.cs') -MetadataModulePath (Join-Path $PSScriptRoot 'RacForwardBackupCopy62Sql.psm1')
 if($plan.ContainerId -cne $live -or $plan.RunId -cne $run){throw 'Plan identity refused.'}
 Save-PrivateJson 'preflight-receipt.json' @{Receipt=$receipt;ExternalAclSha=$base.EXTERNAL_ACL_SHA;EncryptedBackupSha=$encSha;OriginalApiId=$api;OriginalWebId=$web}
 $blocks=@($plan.Acquire,$plan.Baseline,$plan.Begin)+@($plan.ForwardBatches)+@($plan.Role,$plan.BeforeCommit,$plan.Commit,$plan.VerifyCommit,$plan.Release62)
 $go=[Environment]::NewLine+'GO'+[Environment]::NewLine;$sqlPath=Join-Path $privateDir 'cutover.sql';$remoteSql="/tmp/rac-cutover-$run.sql"
 [IO.File]::WriteAllText($sqlPath,(($blocks -join $go)+$go),[Text.UTF8Encoding]::new($false));$null=Assert-PrivateFile $sqlPath
 $sqlSha=(Get-FileHash -LiteralPath $sqlPath).Hash
 if((Invoke-CopyDocker @('exec',$live,'test','!','-e',$remoteSql) -AllowFailure).Code -ne 0){throw 'SQL script filename collision.'}
 Invoke-CopyDocker @('cp',$sqlPath,('{0}:{1}' -f $live,$remoteSql))|Out-Null;Assert-LiveSql
 if(((DockerText @('exec',$live,'sha256sum',$remoteSql)).Trim() -split '\s+')[0] -cne $sqlSha.ToLowerInvariant()){throw 'Operational SQL script transport drift.'}
 Assert-Stopped $api $web
 Stage 'EXECUTE_TRANSACTION'
 Save-PrivateJson 'transaction-launch.json' @{RunId=$run;SqlContainerId=$live;DatabaseId=$dbId;DatabaseGuid=$dbGuid;SqlSha=$sqlSha;BackupSha=$encSha;BeforeInvokeUtc=[DateTimeOffset]::UtcNow;AttemptIntent=$true}
 $shell='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -V 11 -r 1 -h -1 -W -l 15 -t 120 -d RAC_Isolated -i '+$remoteSql
 $result=Invoke-CopyShell $live $shell -AllowFailure -TimeoutSeconds 300
 $markers=@($result.Lines|ForEach-Object{$_.Trim()}|Where-Object{$_ -cmatch '\ARAC_OPERATIONAL_[A-Z0-9_]+\z'})
 $expected=@('RAC_OPERATIONAL_EXCLUSIVE_OWNER_OK','RAC_OPERATIONAL_BASELINE_49_OK')+@(1..13|ForEach-Object{'RAC_OPERATIONAL_BATCH_'+$_+'_OK'})+@('RAC_OPERATIONAL_PRECOMMIT_62_OK','RAC_OPERATIONAL_PRECOMMIT_62_OK','RAC_OPERATIONAL_COMMIT_62_OK','RAC_OPERATIONAL_POSTCOMMIT_62_OK','RAC_OPERATIONAL_POSTCOMMIT_62_OK','RAC_OPERATIONAL_MULTI_USER_OK')
 $nums=@($result.Lines|ForEach-Object{if($_ -match '\bMsg\s+([0-9]+),'){$Matches[1]}}|Select-Object -Unique)
 $markers|Write-Host
 if($result.Code -ne 0 -or $nums.Count -or ($result.Lines -join ' ') -match '(?i)timeout|timed out|SQL Server Error' -or ($markers -join '|') -cne ($expected -join '|')){Write-Host "SQL_EXIT=$($result.Code) NATIVE_NUMBERS=$($nums -join ',')";throw 'Operational transaction ambiguous; hold writers.'}
 $commitVerified=$true;Save-PrivateJson 'commit-result.json' @{RunId=$run;SqlContainerId=$live;DatabaseId=$dbId;DatabaseGuid=$dbGuid;BackupSha=$encSha;SqlSha=$sqlSha;Markers=$markers;HistoryCount=62;VerifiedUtc=[DateTimeOffset]::UtcNow}
 Assert-LiveSql;Invoke-CopyDocker @('exec','-u','0',$live,'rm','--',$remoteSql)|Out-Null;Assert-Stopped $api $web
 Stage 'MIGRATED_62_HOLD_WRITERS'
 Write-Output "OPERATIONAL_SQL_62_COMMITTED run=$run backupSha=$encSha sqlSha=$sqlSha"
 Write-Output 'CANDIDATE_START_REQUIRES_REVIEWED_PHASE'
}catch{
 Write-Host "CUTOVER_FAILED stage=$script:stage type=$($_.Exception.GetType().Name)"
 if($stopped){Write-Host 'HOLD_WRITERS_NO_AUTOMATIC_RESTORE_OR_RESTART'}
 throw
}finally{
 if($containerId){
  try{Assert-OwnedContainer;Invoke-CopyDocker @('rm','-f',$containerId)|Out-Null;if((Invoke-CopyDocker @('container','inspect',$containerId) -AllowFailure).Code -eq 0){throw 'Proof container persists.'};$containerId=$null}catch{Write-Host 'PROOF_CONTAINER_CLEANUP_REFUSED'}
 }
 if($volumeMade -and !$containerId){
  try{Assert-Volume;if((DockerText @('ps','-a','--filter',"volume=$volume",'--format','{{.ID}}')).Trim()){throw 'Proof volume attached.'};Invoke-CopyDocker @('volume','rm',$volume)|Out-Null;if((Invoke-CopyDocker @('volume','inspect',$volume) -AllowFailure).Code -eq 0){throw 'Proof volume persists.'};$volumeMade=$false}catch{Write-Host 'PROOF_VOLUME_CLEANUP_REFUSED'}
 }
 Write-Host "CUTOVER_END run=$run writersHeld=$stopped commitVerified=$commitVerified restoreProofResourcesGone=$(!$containerId -and !$volumeMade) protectedBackupDirectoryRetained=$script:dirMade"
}
