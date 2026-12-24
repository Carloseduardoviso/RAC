#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path -Parent $PSScriptRoot
$runner=Join-Path $PSScriptRoot 'Test-RacForwardBackupCopy62.ps1'
$module=Join-Path $PSScriptRoot 'RacForwardBackupCopy62Sql.psm1'
$artifact=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Audit\stage02-forward-49-to-62-87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23.sql'
$role=Join-Path $root 'deploy\sql\runtime-role.sql';$probe=Join-Path $root 'src\RAC.Infrastructure\RacSqlRuntimePermissionProbe.cs'
$passed=0
function Pass([string]$Name){$script:passed++;Write-Output "PASS $Name"}
function Reject([scriptblock]$Body,[string]$Name){$rejected=$false;try{& $Body|Out-Null}catch{$rejected=$true};if(!$rejected){throw "Expected rejection: $Name"};Pass $Name}
foreach($path in @($runner,$module)){
 $tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$errors)
 if(@($errors).Count -ne 0){throw 'Parser failure.'}
}
Pass 'PowerShell parser'
$plan=& $runner
if($plan.Mode -ne 'PLAN_ONLY' -or $plan.Target -ne 62 -or $plan.ForwardMigrations -ne 13 -or $plan.Network -ne 'none' -or $plan.PublishedPorts -ne 0 -or $plan.OperationalSql){throw 'Plan scope.'}
Pass 'default plan no execution'
Import-Module $module -Force
$run='0123456789abcdef0123456789abcdef';$database="RAC_UpgradeCopy_$run"
$sql=New-RacCopyUpgradeSql -Run $run -Database $database -ForwardPath $artifact -RolePath $role -ProbePath $probe
if($sql -isnot [string] -or ([regex]::Matches($sql,'(?im)^[ \t]*GO[ \t]*\r?$')).Count -ne 72){throw 'Batch boundary drift.'}
Pass '72 explicit SQL batches'
if(([regex]::Matches($sql,'INSERT INTO \[__EFMigrationsHistory\]')).Count -ne 26 -or ([regex]::Matches($sql,'20261223143414_BrainLessonReferenceNomination')).Count -ne 2 -or ([regex]::Matches($sql,'20261223150000_LocalChecklistJob')).Count -ne 2 -or ([regex]::Matches($sql,'20261223160000_LocalModelDraftRevision')).Count -ne 2 -or ([regex]::Matches($sql,'20261223172000_KnowledgeAclReceipts')).Count -ne 2){throw 'Forward marker drift.'}
Pass 'thirteen exact migrations rollback plus commit, no unknown migration'
if(([regex]::Matches($sql,'DECLARE @profileOwnTransaction')).Count -ne 2 -or ([regex]::Matches($sql,'Copy outer transaction escaped')).Count -ne 26 -or ([regex]::Matches($sql,'Copy profile transaction escaped')).Count -ne 2){throw 'Transaction guard drift.'}
Pass 'outer transaction guards for all migration and role batches'
if($sql -notmatch 'RAC_COPY_ROLLBACK_49_ACL_COUNTS_OK' -or $sql -notmatch 'RAC_COPY_COMMIT_62_PROFILE_COUNTS_OK' -or $sql -notmatch 'Copy rollback ACL changed' -or $sql -notmatch 'COUNT_BIG\(\*\)' -or $sql -notmatch '@probeOutcome=CASE WHEN IS_ROLEMEMBER'){throw 'Proof guard drift.'}
Pass 'exact role/probe aggregate and rollback guards'
Reject { New-RacCopyUpgradeSql -Run $run -Database 'RAC_Isolated' -ForwardPath $artifact -RolePath $role -ProbePath $probe } 'operational database rejected'
Reject { New-RacCopyUpgradeSql -Run 'unsafe' -Database 'RAC_UpgradeCopy_unsafe' -ForwardPath $artifact -RolePath $role -ProbePath $probe } 'non-GUID target rejected'
Reject { New-RacCopyUpgradeSql -Run $run -Database $database -ForwardPath $role -RolePath $role -ProbePath $probe } 'wrong forward SHA rejected'
Reject { New-RacCopyUpgradeSql -Run $run -Database $database -ForwardPath $artifact -RolePath $artifact -ProbePath $probe } 'wrong role SHA rejected'
Reject { New-RacCopyUpgradeSql -Run $run -Database $database -ForwardPath $artifact -RolePath $role -ProbePath $artifact } 'wrong probe SHA rejected'
# Verify actual Windows ACL functions with one synthetic text file; no backup/key/Docker.
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($runner,[ref]$tokens,[ref]$errors)
$functions=@('New-PrivateDir','Assert-PrivateDir','Assert-PrivateFile','Assert-Regular')
foreach($fn in $functions){
 $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 if(!$node){throw 'Function missing.'}
 . ([scriptblock]::Create($node.Extent.Text))
}
$run=[guid]::NewGuid().ToString('N')
$privateDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-PrivateCopy-ACLTEST-$run"
$currentSid=[Security.Principal.WindowsIdentity]::GetCurrent().User
$allowedSids=@(@($currentSid.Value,'S-1-5-18','S-1-5-32-544')|Select-Object -Unique)
$dirMade=$false
try{
 New-PrivateDir
 Assert-PrivateDir
 $file=Join-Path $privateDir 'synthetic.txt'
 [IO.File]::WriteAllText($file,'synthetic only')
 $null=Assert-PrivateFile $file
 Pass 'actual private directory and inherited file ACL'
}finally{
 if($dirMade -and (Test-Path -LiteralPath $privateDir)){
  $marker=Join-Path $privateDir 'owner.marker'
  if(!(Test-Path -LiteralPath $marker) -or [IO.File]::ReadAllText($marker) -cne $run){throw 'Synthetic cleanup marker missing.'}
  if(Test-Path -LiteralPath (Join-Path $privateDir 'synthetic.txt')){Remove-Item -LiteralPath (Join-Path $privateDir 'synthetic.txt') -Force}
  Remove-Item -LiteralPath $marker -Force
  [IO.Directory]::Delete($privateDir,$false)
 }
}
if(Test-Path -LiteralPath $privateDir){throw 'Synthetic private temp residue.'}
Pass 'synthetic temp cleanup'

foreach($fn in @('Classify-CopyProcess','Assert-IdleWorkers','Assert-Container','Assert-OwnedContainer','Assert-Volume','Original-Snapshot')){
 $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 if(!$node){throw 'Guard function missing.'}
 . ([scriptblock]::Create($node.Extent.Text))
}
foreach($case in @(
 @('testhost.exe','testhost.dll','ACTION'),
 @('node.exe','node --test tests.js','ACTION'),
 @('dotnet.exe','dotnet test','ACTION'),
 @('dotnet.exe','dotnet MSBuild.dll /nodemode:1','IDLE_WORKER'),
 @('MSBuild.exe','MSBuild /nodemode:1 C:\RAC-Viso-Worktrees\Other','ACTION'),
 @('VBCSCompiler.exe','VBCSCompiler -pipename:fixture','IDLE_WORKER'),
 @('node.exe','node harmless-background.js','IGNORE')
)){
 if((Classify-CopyProcess $case[0] $case[1]) -cne $case[2]){throw 'Process classification drift.'}
}
Pass 'active test/build and idle worker classification'
$a=@{'1'=[pscustomobject]@{Cpu=1.0;Start=42}}
$b=@{'1'=[pscustomobject]@{Cpu=1.05;Start=42}}
Assert-IdleWorkers $a $b
Reject {Assert-IdleWorkers $a @{'1'=[pscustomobject]@{Cpu=1.15;Start=42}}} 'active worker CPU delta rejected'
Reject {Assert-IdleWorkers $a @{'1'=[pscustomobject]@{Cpu=1.0;Start=43}}} 'worker PID reuse rejected'
Reject {Assert-IdleWorkers $a @{}} 'worker set drift rejected'
# Mock all Docker metadata. No CLI call, resources created or service accessed.
$run='0123456789abcdef0123456789abcdef';$containerId='a'*64
$name="rac-upgrade-copy-$run";$volume="rac-upgrade-copy-data-$run"
$image='sha256:'+'b'*64;$labelKey='rac.forwardcopy.run'
$script:mockLimits='3221225472 2000000000 false false'
$script:mockNetwork='{"none":{}}';$script:mockPorts='{}';$script:mockMount=$volume
$script:mockOriginalNames=@('rac-isolated-sql-1','rac-isolated-api-1','rac-isolated-web-1','rac-isolated-proxy-1','rac-isolated-grafana-1','rac-isolated-prometheus-1','rac-isolated-blackbox-1','rac-isolated-container-metrics-1','rac-isolated-alertmanager-1')
$script:mockOriginalIds=@(1..9|ForEach-Object{($_.ToString('x'))*64})
$script:mockStart='2026-12-23T10:00:00Z';$script:mockCoreHealth='healthy'
function Invoke-CopyDocker([string[]]$Arguments){[pscustomobject]@{Code=0;Lines=$script:mockOriginalIds}}
function Invoke-CopyShell([string]$Container,[string]$Command,[switch]$Bash){
 [pscustomobject]@{Code=0;Lines=@('HTTP/1.1 200 OK','{"status":"ok","environment":"SIMULACAO_LOCAL","realOrdersEnabled":false,"testnetOrderEnabled":false}')}
}
function DockerText([string[]]$Arguments){
 $format=$Arguments[3]
 switch -Wildcard ($format){
 '{{.Id}} {{.Name}} {{.Image}}'{return "$containerId /$name $image"}
 '{{.HostConfig.NetworkMode}}'{return 'none'}
 '{{json .Config.Labels}}'{return '{"rac.forwardcopy.run":"'+$run+'"}'}
 '{{.HostConfig.Memory}}*'{return $script:mockLimits}
 '{{json .HostConfig.Binds}}'{return 'null'}
 '{{json .NetworkSettings.Networks}}'{return $script:mockNetwork}
 '{{json .HostConfig.PortBindings}}'{return $script:mockPorts}
 '{{json .Mounts}}'{return '[{"Type":"volume","Name":"'+$script:mockMount+'","Destination":"/var/opt/mssql"}]'}
 '{{.Name}}'{return $volume}
 '{{json .Labels}}'{return '{"rac.forwardcopy.run":"'+$run+'"}'}
 '{{.Id}} {{.Name}} {{.Image}} {{.State.StartedAt}}*'{
  $i=[Array]::IndexOf($script:mockOriginalIds,$Arguments[4])
  if($i -lt 0){throw 'Mock ID missing.'}
  $n=$script:mockOriginalNames[$i];$status=if($i -lt 3){$script:mockCoreHealth}else{'none'}
  return "$($Arguments[4]) /$n $image $script:mockStart true $status"
 }
 default{throw 'Unexpected mocked format.'}
 }
}
Assert-Container;Pass 'exact isolated resource metadata accepted'
$script:mockLimits='3221225473 2000000000 false false'
Assert-OwnedContainer;Pass 'cleanup identity valid despite isolation drift'
Reject {Assert-Container} 'container memory cap drift rejected'
$script:mockLimits='3221225472 2000000000 false false'
$script:mockNetwork='{"external":{}}';Reject {Assert-Container} 'network attachment rejected';$script:mockNetwork='{"none":{}}'
$script:mockPorts='{"1433/tcp":[{}]}';Reject {Assert-Container} 'published port rejected';$script:mockPorts='{}'
$script:mockMount='unowned';Reject {Assert-Container} 'foreign volume rejected';$script:mockMount=$volume
$before=Original-Snapshot
if(($before -split ';').Count -ne 9){throw 'Snapshot not all nine.'}
$script:mockStart='2026-12-23T10:01:00Z';$after=Original-Snapshot
if($before -ceq $after){throw 'Restart drift not captured.'}
Pass 'all nine IDs/images/start timestamps snapshot and restart drift'
$script:mockCoreHealth='unhealthy';Reject {Original-Snapshot} 'core unhealthy rejected';$script:mockCoreHealth='healthy'
$script:mockOriginalIds=@($script:mockOriginalIds|Select-Object -First 8)
Reject {Original-Snapshot} 'missing project container rejected'

foreach($fn in @('Get-CopyReadyCommand','Classify-CopyReadyResult')){
 $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 . ([scriptblock]::Create($node.Extent.Text))
}
$command=Get-CopyReadyCommand
if($command -notmatch '-S tcp:127\.0\.0\.1,1433 ' -or $command -match '-S localhost' -or $command -notmatch 'SELECT 1;'){throw 'Readiness endpoint drift.'}
Pass 'explicit fixed TCP loopback readiness'
foreach($case in @(
 @(0,@('1'),'READY'),
 @(0,@('unexpected'),'INVALID_RESPONSE'),
 @(0,@('1','unexpected'),'INVALID_RESPONSE'),
 @(1,@('Sqlcmd: Error: login timeout expired'),'TIMEOUT'),
 @(1,@('Sqlcmd: Error: TCP Provider connection refused'),'NETWORK_UNAVAILABLE'),
 @(1,@('Login failed for user'),'AUTH_REJECTED'),
 @(1,@('SSL Provider certificate error'),'TLS_REJECTED'),
 @(1,@('sh: command not found'),'TRANSPORT_ERROR'),
 @(124,@(),'TIMEOUT'),
 @(1,@('unrecognized failure'),'CLIENT_FAILURE')
)){
 if((Classify-CopyReadyResult $case[0] $case[1]) -cne $case[2]){throw 'Readiness category drift.'}
}
Pass 'closed readiness classification and exact SELECT1 receipt'
$restoreSource=[IO.File]::ReadAllText($runner)
$restoreMatch=[regex]::Match($restoreSource,'(?ms)\$restore=@"\s*(?<sql>.*?)^"@')
if(!$restoreMatch.Success){throw 'Restore batch missing.'}
$restoreSql=$restoreMatch.Groups['sql'].Value
$targetSafety='(?s)RESTORE DATABASE .*?MOVE .*?;\s*IF DB_ID\(N''\$db''\) IS NULL OR DB_ID\(N''RAC_Isolated''\) IS NOT NULL.*?;\s*IF NOT EXISTS\s*\(\s*SELECT 1 FROM sys\.databases\s*WHERE database_id=DB_ID\(N''\$db''\) AND name COLLATE Latin1_General_100_BIN2=N''\$db''\s*AND state_desc=N''ONLINE'' AND is_trustworthy_on=0\s*AND is_db_chaining_on=0 AND is_broker_enabled=0\s*\)\s*THROW 51090,''Restored target safety guard'',1;\s*PRINT ''RAC_COPY_RESTORED_CHECKSUM_OK'''
if($restoreSql -notmatch $targetSafety -or $restoreSql -match '(?i)ALTER\s+DATABASE'){throw 'Restored target safety guard drift.'}
Pass 'restore target exact identity and ONLINE trust chaining broker gates, no settings mutation'
$restoreCall=$restoreSource.IndexOf("Invoke-Sql 'master' 'restore.sql'")
$targetCall=$restoreSource.IndexOf("Invoke-Sql "+'$db'+" 'upgrade.sql'")
if($restoreCall -lt 0 -or $targetCall -le $restoreCall -or $restoreSql -notmatch "PRINT 'RAC_COPY_BASELINE_DBCC_OK'"){throw 'Restore safety order drift.'}
Pass 'master safety and DBCC precede any target upgrade connection'
$run='0123456789abcdef0123456789abcdef';$database="RAC_UpgradeCopy_$run"
$mapping=New-RacCopyPrincipalMappingSql -Run $run -Database $database
Reject {New-RacCopyPrincipalMappingSql -Run $run -Database 'RAC_Isolated'} 'mapping rejects operational database'
Reject {New-RacCopyPrincipalMappingSql -Run 'unsafe' -Database 'RAC_UpgradeCopy_unsafe'} 'mapping rejects non-GUID'
if($mapping -notmatch 'DB_NAME\(\)<>N''master''' -or $mapping -notmatch "name COLLATE Latin1_General_100_BIN2=N'$database'" -or $mapping -notmatch 'state_desc=N''ONLINE'' AND is_trustworthy_on=0' -or $mapping -notmatch 'is_db_chaining_on=0 AND is_broker_enabled=0'){throw 'Mapping identity/safety guard drift.'}
Pass 'mapping exact master GUID target and restrictive flags'
if($mapping -notmatch 'name COLLATE Latin1_General_100_BIN2=N''rac_api_runtime''' -or $mapping -notmatch 'type=''S'' AND authentication_type_desc=''INSTANCE''' -or $mapping -notmatch 'DATALENGTH\(@sid\)<>16' -or $mapping -notmatch 'COUNT\(\*\).*?sid=@sid\)<>1' -or $mapping -notmatch '@sid=@ownerSid' -or $mapping -notmatch '@sid=@dboSid' -or $mapping -notmatch 'rac_runtime'){throw 'Orphan type/cardinality/owner/role guard drift.'}
Pass 'mapping missing wrong type ambiguous SID owner collision and role checks'
if($mapping -notmatch 'sys.server_principals WHERE sid=@sid OR name' -or $mapping -notmatch 'SUSER_SNAME\(@sid\) IS NOT NULL' -or $mapping -notmatch "RacCopyLogin_$run"){throw 'Mapping pre-existing SID/name collision guard drift.'}
Pass 'mapping rejects any existing SID or known-name collision'
if($mapping -notmatch 'CRYPT_GEN_RANDOM\(32\)' -or $mapping -notmatch 'CHECK_POLICY=ON, SID=' -or $mapping -notmatch "ALTER LOGIN \[RacCopyLogin_$run\] DISABLE" -or $mapping -notmatch 'is_disabled=1' -or $mapping -notmatch 'sys.server_role_members' -or $mapping -notmatch "permission_name='CONNECT SQL' AND state='G'" -or $mapping -match '(?im)^\s*(GRANT|DENY|ALTER USER|ALTER AUTHORIZATION|ALTER DATABASE)\b'){throw 'Disabled least privilege mapping drift.'}
Pass 'mapping random password same SID disabled no explicit grants or server roles'
if($mapping -notmatch 'EXCEPT SELECT' -or ([regex]::Matches($mapping,'EXCEPT SELECT')).Count -ne 6 -or $mapping -notmatch 'RAC_COPY_RUNTIME_ORPHAN_MAPPED_OK' -or $mapping -match '(?im)^\s*SELECT\s+@sid\b(?!\s*=)|PRINT\s+@|RAISERROR'){throw 'Mapping preservation or output drift.'}
Pass 'mapping principal/role/ACL unchanged and no SID/password output'
$mapCall=$restoreSource.IndexOf("Invoke-Sql 'master' 'principal.sql'")
if($mapCall -le $restoreCall -or $mapCall -ge $targetCall -or $restoreSource -notmatch "Invoke-Sql 'master' 'principal.sql' @\('RAC_COPY_RUNTIME_ORPHAN_MAPPED_OK'\)") {throw 'Mapping before target probe order drift.'}
Pass 'mapping receipt required after restore DBCC and before target upgrade'
if(([regex]::Matches($sql,'Brain nomination immutable metadata guard')).Count -ne 3 -or ([regex]::Matches($sql,'Brain nomination runtime ACL guard')).Count -ne 3 -or ([regex]::Matches($sql,'Brain nomination column UPDATE guard')).Count -ne 3 -or $sql -notmatch 'TR_BrainLessonReferenceNominations_AppendOnly' -or $sql -notmatch 'is_instead_of_trigger=1' -or $sql -notmatch 'FK_BrainLessonReferenceNominations_CollectiveMemory_MemoryId' -or $sql -notmatch 'FK_BrainLessonReferenceNominations_HumanScientificDecisions_DecisionId' -or $sql -notmatch 'is_not_trusted=0' -or $sql -notmatch 'IX_BrainLessonReferenceNominations_MemoryId' -or $sql -notmatch 'is_unique=1' -or $sql -notmatch 'Brain nomination table count guard' -or $sql -notmatch 'RAC_COPY_COMMIT_62_PROFILE_COUNTS_OK'){throw 'Nomination explicit structure/ACL guard drift.'}
Pass 'nomination exact trigger, two trusted FKs, unique index, empty count, row/column ACL in both apply passes and after commit'
$historical=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Audit\stage02-forward-49-to-58-A2E54F3E674378F44C22B716EC9A19FA26597B3E7D2446D5064D6F345C0222B9.sql'
Reject { New-RacCopyUpgradeSql -Run $run -Database $database -ForwardPath $historical -RolePath $role -ProbePath $probe } 'historical 58 rejected by 62 pin'
$future=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Audit\stage02-forward49-to-61-20261223.sql'
Reject { New-RacCopyUpgradeSql -Run $run -Database $database -ForwardPath $future -RolePath $role -ProbePath $probe } '61 rejected by 62 pin'
# These checks inspect only already generated pinned migration SQL, not a backup or a DB.
$artifactText=[IO.File]::ReadAllText($artifact)
$tables=@([regex]::Matches($artifactText,'(?im)^CREATE TABLE \[(?<schema>[A-Za-z_]+)\]\.\[(?<table>[A-Za-z_]+)\]\s*\(') | ForEach-Object{$_.Groups['schema'].Value+'.'+$_.Groups['table'].Value})
if($tables.Count -ne 17 -or @($tables|Select-Object -Unique).Count -ne 17 -or $tables -cnotcontains 'rac.BrainLessonReferenceNominations'){throw 'Expected exactly seventeen literal new tables.'}
if(([regex]::Matches($sql,'INSERT #NewObjects VALUES (?<list>[^;]+);')).Count -ne 1){throw 'Object inventory declaration mismatch.'}
$inventory=[regex]::Match($sql,'INSERT #NewObjects VALUES (?<list>[^;]+);').Groups['list'].Value
$objects=@([regex]::Matches($inventory,"\(N'(?<name>[A-Za-z_.]+)'\)")|ForEach-Object{$_.Groups['name'].Value})
if($objects.Count -ne 17 -or (Compare-Object $tables $objects -CaseSensitive)){throw 'Exact object inventory differs from artifact.'}
Pass '17 new table names exactly match hashed 62 artifact'
$moduleHash=(Get-FileHash -LiteralPath $module).Hash
if($restoreSource -notmatch [regex]::Escape($moduleHash) -or $restoreSource -notmatch '62 copy SQL module pin changed' -or $restoreSource -notmatch 'TRANSACTIONAL_UPGRADE_62' -or $restoreSource -notmatch 'RAC_COPY_COMMIT_62_PROFILE_COUNTS_OK' -or $restoreSource -match 'TRANSACTIONAL_UPGRADE_58|RAC_COPY_COMMIT_58_PROFILE_COUNTS_OK'){throw 'Runner 62 module or receipt pin drift.'}
Pass 'runner pins exact module bytes and requires 62 receipt'
# Startup readiness marker is read from the owned SQL container before attempting login.
foreach($fn in @('Get-CopyReadyMarkerCommand','Classify-CopyReadyMarkerResult')){
 $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 if(!$node){throw "Missing readiness marker function: $fn"}
 . ([scriptblock]::Create($node.Extent.Text))
}
$marker=Get-CopyReadyMarkerCommand
if($marker -notmatch '/var/opt/mssql/log/errorlog' -or $marker -notmatch 'SQL Server is now ready for client connections' -or $marker -match 'sqlcmd|PASSWORD|SELECT|restore|backup'){throw 'Marker-only command scope'}
Pass 'marker command reads owned SQL startup status only'
foreach($case in @(
 @(0,@('MARKER_READY'),'MARKER_READY'),
 @(0,@('MARKER_PENDING'),'MARKER_PENDING'),
 @(0,@('MARKER_READY','unexpected'),'INVALID_RESPONSE'),
 @(0,@('unexpected'),'INVALID_RESPONSE'),
 @(1,@('MARKER_READY'),'MARKER_ERROR'),
 @(124,@(),'MARKER_ERROR')
)){
 if((Classify-CopyReadyMarkerResult $case[0] $case[1]) -cne $case[2]){throw 'Marker result category drift'}
}
Pass 'marker exact receipt and failure closed'
$gateStart=$restoreSource.IndexOf("Stage 'SQL_READY'")
$markerQuery=$restoreSource.IndexOf('$markerReply=Invoke-CopyShell',$gateStart)
$sqlQuery=$restoreSource.IndexOf('$reply=Invoke-CopyShell',$gateStart)
$backupStart=$restoreSource.IndexOf("Stage 'PROTECTED_COPY'",$gateStart)
if($markerQuery -lt $gateStart -or $sqlQuery -le $markerQuery -or $backupStart -le $sqlQuery -or -not $restoreSource.Contains("if('MARKER_READY' -cne "+'$markerCategory)') -or $restoreSource -notmatch 'SQL readiness terminal client category'){throw 'Readiness order or terminal policy drift'}
Pass 'wait marker before SQL auth and protected copy; terminal auth still fails closed'
if(([regex]::Matches($sql,'New inert object shape guard')).Count -ne 3 -or
   ([regex]::Matches($sql,'New inert object runtime ACL guard')).Count -ne 3 -or
   $sql -notmatch 'RacLocalChecklistJob.*Version' -or
   $sql -notmatch 'TR_LocalModelDraftRevisions_AppendOnly' -or
   $sql -notmatch 'TR_KnowledgeAclDeclarations_AppendOnly' -or
   $sql -notmatch 'TR_KnowledgeAclReceiptEvents_AppendOnly' -or
   $sql -notmatch 'FK_KnowledgeAclReceiptEvents_KnowledgeAclDeclarations_DeclarationId'){throw '62 explicit inert object guards missing'}
Pass '62 queue rowversion, three append-only triggers, trusted FK and no runtime access in both passes and after commit'
$old59=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Audit\stage02-forward-49-to-59-4E3CCCD488972161A9DEC70D209AB13A7DA6D7F78B5BBE8FA6C95628BA4B33DC.sql'
Reject { New-RacCopyUpgradeSql -Run $run -Database $database -ForwardPath $old59 -RolePath $role -ProbePath $probe } 'historical 59 rejected by 62 pin'
if(([regex]::Matches($sql,'New inert object index guard')).Count -ne 3 -or
   ([regex]::Matches($sql,'New inert object constraint guard')).Count -ne 3 -or
   $sql -notmatch 'IX_RacLocalChecklistJob_Status_LeaseUntilUtc' -or
   $sql -notmatch 'IX_LocalModelDraftRevisions_OwnerId_RequestId' -or
   $sql -notmatch 'IX_LocalModelDraftRevisions_OwnerId_Revision' -or
   $sql -notmatch 'IX_KnowledgeAclDeclarations_OwnerId_MemoryId' -or
   $sql -notmatch 'IX_KnowledgeAclReceiptEvents_DeclarationId_Operation' -or
   $sql -notmatch 'Copy rollback schema inventory changed' -or
   $sql -notmatch 'CK_KnowledgeAclReceiptEvents_State'){throw '62 index/constraint/rollback guard missing'}
Pass '62 exact index keys, trusted check constraints and rollback schema identity'
Write-Output "GUARDS=$passed"
