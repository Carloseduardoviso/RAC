#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('PlanOnly','RecoverOriginal49','StartCandidate62')][string]$Mode='PlanOnly',
 [ValidatePattern('\A[a-f0-9]{32}\z')][string]$RunId,[ValidatePattern('\A[0-9a-f]{64}\z')][string]$TargetSqlContainerId,
 [ValidatePattern('\A[A-F0-9]{64}\z')][string]$ExpectedScriptSha,[switch]$ConfirmResume)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$live='d1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07'
$image='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'
$root='C:\Users\Carlos Eduardo\AppData\Local\RAC-Viso-Audit\Stage02-OperationalSql62'
if($Mode -ceq 'PlanOnly'){if($ConfirmResume){throw 'PlanOnly cannot resume writers.'};[pscustomobject]@{Mode='PLAN_ONLY';Recovery49='Exact old API/Web only after verified 49/MULTI_USER';Candidate62='Exact candidate API then Web after committed 62 and protected proof';NoRealOrders=$true;NoTestnet=$true};return}
if(!$ConfirmResume -or !$RunId -or $TargetSqlContainerId -cne $live -or !$ExpectedScriptSha -or (Get-FileHash -LiteralPath $PSCommandPath).Hash -cne $ExpectedScriptSha -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or [IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne 'C:\Users\Carlos Eduardo\AppData\Local' -or (Split-Path -Parent $PSScriptRoot) -cne $root){throw 'Resume scope/pin refused.'}
if(@(git -C $root status --porcelain).Count -or $LASTEXITCODE){throw 'Resume checkout not clean.'}
function Get-PinnedAst([string]$Name,[string]$Sha){
 $p=Join-Path $PSScriptRoot $Name;$f=Get-Item -LiteralPath $p
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $p).Hash -cne $Sha){throw 'Resume pin refused.'}
 $t=$null;$e=$null;$a=[System.Management.Automation.Language.Parser]::ParseFile($p,[ref]$t,[ref]$e);if($e.Count){throw 'Parse refused.'};$a
}
$ca=Get-PinnedAst 'Invoke-RacOperationalCutover62.ps1' 'F07CD8B99AD4BCB9EC29646FDB7167E2AEE2F91A0AC9FA48C99579776E629929'
$ha=Get-PinnedAst 'Test-RacOperationalSql62Fixture.ps1' '6C58F70BEB7197B237D202C53331C4D2EAD74E2E0D25D2B39520DA28EFF68724'
foreach($n in @('Assert-Tasks','Assert-LiveSql','Assert-Stopped','Invoke-ScopedSql')){
 $f=@($ca.FindAll({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $n},$true));if($f.Count -ne 1){throw 'Controller anchor refused.'};. ([scriptblock]::Create($f[0].Extent.Text))
}
foreach($n in @('Invoke-CopyDocker','DockerText','Invoke-CopyShell','Assert-Regular','Assert-PrivateDir','Assert-PrivateFile','Parse-Digests')){
 $f=@($ha.FindAll({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $n},$true));if($f.Count -ne 1){throw 'Fixture anchor refused.'};. ([scriptblock]::Create($f[0].Extent.Text))
}
$null=Get-PinnedAst 'RacOperationalCutoverCompose.psm1' '5FF0EE8A73E3569CD80246C51A104591025E5301FA1C2D69FE0C934C6FF702C4'
$null=Get-PinnedAst 'RacOperationalSql62Plan.psm1' '386DA69CACDCD92514FC04939DBD3E137BB495898B068CF886B76FD71BFA66C0'
$m=Import-Module (Join-Path $PSScriptRoot 'RacOperationalCutoverCompose.psm1') -Force -PassThru
$pm=Import-Module (Join-Path $PSScriptRoot 'RacOperationalSql62Plan.psm1') -Force -PassThru
$privateDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-Cutover-$RunId";$currentSid=[Security.Principal.WindowsIdentity]::GetCurrent().User;$allowedSids=@($currentSid.Value,'S-1-5-18','S-1-5-32-544')
$script:stage='RESUME';$containerId=$null;$restoreCopy=''
Assert-PrivateDir
function Read-Receipt([string]$Name){
 if($Name -cnotin @('owner.marker','baseline.json','preflight-receipt.json','transaction-launch.json','commit-result.json','fresh.bak.enc')){throw 'Receipt scope refused.'}
 $p=Join-Path $privateDir $Name;$null=Assert-PrivateFile $p
 if($Name -ceq 'owner.marker'){return [IO.File]::ReadAllText($p)}
 if($Name -ceq 'fresh.bak.enc'){return (Get-FileHash -LiteralPath $p).Hash}
 [IO.File]::ReadAllText($p)|ConvertFrom-Json -AsHashtable
}
if((Read-Receipt 'owner.marker') -cne "CUTOVER|$RunId|$live"){throw 'Owner marker mismatch.'}
$api='561b6f91ae8e7c0d1824167e3283241215d9b6c407955bb2a4cd5e1c149b5826';$web='0ce525aeb99f30b8f9cc829a78e1a9e4e4f00c5ed36ad52dec1c0983e991ffa0'
$oldImages=@{api='sha256:1ab07043a5b8a32ca3f9fbfcc6d68ac71be38583821fc1550b77ce7b8aa6ddc7';web='sha256:0e1e0095bb5a72054dd2a88bf0e9c35e0c8be76f2f816e3d3b10f2f6690c9ff1'}
$other=@{sql=$live;proxy='c55de38b37a8cee787203e6be404e9497bd0c72c1eacf5c3a39efcfc674da0ea';grafana='71db01ed97630d40d46f56ce5f488e7a3abc36052e88a89dbb157b0edc5491b9';prometheus='102a4f130eef61502a44fc6b2de282877a8cd930e363574dacba5ff3ebba6fec';blackbox='3f517ad6bf59270e6a4b0055202d5b2457e35854c2611ac4076846aa8617785b';'container-metrics'='754c2c8b6c256d40f21623f6890cddf6ff33339c8b7e7fd61abb6a60c5b3fa1c';alertmanager='bd68514b5a425ddfacce95b6fbdf9ec91757396aadd53d60e9fd31d963675368'}
$otherStarted=@{sql='2026-12-25T15:00:38.729032347Z';proxy='2026-12-25T15:00:38.756339885Z';grafana='2026-12-25T15:00:38.779597339Z';prometheus='2026-12-25T15:00:38.759777414Z';blackbox='2026-12-25T15:00:38.747797554Z';'container-metrics'='2026-12-25T15:00:38.704917376Z';alertmanager='2026-12-25T15:00:38.753904691Z'}
function Snapshot-Other {
 $r=@()
 foreach($s in ($other.Keys|Sort-Object)){
  $id=$other[$s];$v=(DockerText @('inspect','--format','{{.Id}}|{{.Name}}|{{.Image}}|{{.State.StartedAt}}|{{.State.Running}}',$id)).Trim();$a=$v -split '\|'
  if($a.Count -ne 5 -or $a[0] -cne $id -or $a[1] -cne "/rac-isolated-$s-1" -or $a[4] -cne 'true' -or $a[3] -cne $otherStarted[$s]){throw 'Other RAC service drift.'};$r+=$v
 };$r -join ';'
}
function Check-Db([int]$Count,[string]$History,[int]$Tables,[switch]$PartialOriginal){
 $hist=& $pm {param($n,$h) Get-HistoryCheck $n $h} $Count $History
 $competition=if($PartialOriginal){
  "IF EXISTS(SELECT 1 FROM sys.dm_exec_sessions WHERE is_user_process=1 AND session_id<>@@SPID AND database_id=DB_ID() AND login_name<>N'rac_api_runtime') THROW 52302,'Unexpected partial recovery connection',1;"
 }else{
  "IF EXISTS(SELECT 1 FROM sys.dm_exec_sessions WHERE is_user_process=1 AND session_id<>@@SPID AND database_id=DB_ID()) OR EXISTS(SELECT 1 FROM sys.dm_exec_requests WHERE session_id<>@@SPID AND database_id=DB_ID()) OR EXISTS(SELECT 1 FROM sys.dm_tran_locks WHERE resource_database_id=DB_ID() AND request_session_id<>@@SPID) OR EXISTS(SELECT 1 FROM sys.dm_tran_database_transactions d JOIN sys.dm_tran_session_transactions s ON s.transaction_id=d.transaction_id WHERE d.database_id=DB_ID() AND s.session_id<>@@SPID) THROW 52302,'Resume writer competition',1;"
 }
 $q=@"
SET NOCOUNT ON; IF DB_NAME()<>N'RAC_Isolated' OR DB_ID()<=4 OR NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND state_desc='ONLINE' AND user_access_desc='MULTI_USER' AND is_trustworthy_on=0 AND is_db_chaining_on=0 AND is_auto_update_stats_async_on=0 AND is_broker_enabled=1) THROW 52300,'Resume SQL state',1;
$hist
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>$Tables THROW 52301,'Resume table count',1;
$competition
IF NOT EXISTS(SELECT 1 FROM rac.PaperAccounts) OR EXISTS(SELECT 1 FROM rac.PaperAccounts WHERE Running<>0 OR RiskLocked<>1) OR EXISTS(SELECT 1 FROM rac.TestnetExecutionStates WHERE Enabled<>0) THROW 52303,'Resume PAPER/Testnet',1;
DBCC CHECKDB ([RAC_Isolated]) WITH NO_INFOMSGS,ALL_ERRORMSGS;
SELECT CONCAT('RESUME_ID|',DB_ID(),'|',LOWER(REPLACE(CONVERT(varchar(36),database_guid),'-',''))) FROM sys.database_recovery_status WHERE database_id=DB_ID();
"@
 $r=@(Invoke-ScopedSql $live 'RAC_Isolated' $q 180)
 if($r.Count -ne 1 -or $r[0] -cnotmatch '\ARESUME_ID\|([0-9]+)\|([a-f0-9]{32})\z'){throw 'Resume DBCC/identity proof missing.'}
 [pscustomobject]@{DatabaseId=[int]$Matches[1];DatabaseGuid=$Matches[2]}
}
function Read-Digests([bool]$Target62){
 if(!$Target62){$q=Get-RacOperationalBaselineDigestSql62 -Database RAC_Isolated}
 else{$q='SET NOCOUNT ON; IF DB_NAME()<>N''RAC_Isolated'' THROW 52300,''Target'',1;'+(& $pm {Get-DigestCapture})+' SELECT Kind,Digest FROM #RacOperationalCurrentDigests ORDER BY Kind;'}
 Parse-Digests @(Invoke-ScopedSql $live 'RAC_Isolated' $q)
}
function Count-Orders {
 $q="SET NOCOUNT ON; SELECT CONCAT('ORDER_COUNTS|',(SELECT COUNT_BIG(*) FROM rac.Orders),'|',(SELECT COUNT_BIG(*) FROM rac.Positions),'|',(SELECT COUNT_BIG(*) FROM rac.PaperFills),'|',(SELECT COUNT_BIG(*) FROM rac.PaperPositions),'|',(SELECT COUNT_BIG(*) FROM rac.TestnetOrders),'|',CASE WHEN EXISTS(SELECT 1 FROM rac.PaperAccounts WHERE Running<>0 OR RiskLocked<>1) OR EXISTS(SELECT 1 FROM rac.TestnetExecutionStates WHERE Enabled<>0) THEN 1 ELSE 0 END);"
 $r=@(Invoke-ScopedSql $live 'RAC_Isolated' $q);if($r.Count -ne 1 -or $r[0] -cnotmatch '\AORDER_COUNTS\|[0-9]+\|[0-9]+\|[0-9]+\|[0-9]+\|[0-9]+\|0\z'){throw 'Order state refused.'};$r[0]
}
function Wait-Healthy([string]$Id,[string]$Image,[string]$Service){
 $clock=[Diagnostics.Stopwatch]::StartNew()
 while($clock.Elapsed.TotalSeconds -lt 90){
  $meta=(DockerText @('inspect','--format','{{.Id}}|{{.Image}}|{{.State.Running}}|{{.State.Health.Status}}',$Id)).Trim()
  if($meta -ceq "$Id|$Image|true|healthy"){break}
  if($meta -notmatch ('^'+[regex]::Escape("$Id|$Image|true|")+'(?:starting|unhealthy)$')){throw 'Service identity/running drift.'};Start-Sleep -Seconds 3
 }
 if($meta -cne "$Id|$Image|true|healthy"){throw 'Service health timeout.'}
 foreach($route in @('/api/health','/api/auth/me')){
  $req="exec 3<>/dev/tcp/127.0.0.1/8080; printf 'GET $route HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3; cat <&3"
  $reply=Invoke-CopyShell $Id $req -Bash -TimeoutSeconds 15
  $response=$reply.Lines -join [Environment]::NewLine
  if($route -ceq '/api/health'){
   if($response -notmatch '^HTTP/1\.1 200 ' -or $response -notmatch '"status"\s*:\s*"ok"' -or $response -notmatch '"environment"\s*:\s*"SIMULACAO_LOCAL"' -or $response -notmatch '"realOrdersEnabled"\s*:\s*false' -or $response -notmatch '"testnetOrderEnabled"\s*:\s*false'){throw 'Health flags refused.'}
  }elseif($response -notmatch '^HTTP/1\.1 401 '){throw 'Anonymous denial proof missing.'}
 }
 Write-Host "SERVICE_HEALTH_FLAGS_AUTH_OK=$Service"
}
function Start-Candidate([string]$Service,[string]$OldId){
 $p=& $m {
  param($s,$id)
  Assert-FilePin $script:envFile $script:envSha;foreach($f in $script:files){Assert-FilePin $f[0] $f[1]};Assert-FilePin $script:overlays[$s][0] $script:overlays[$s][1]
  if($id -cne $script:ids[$s] -or (Read-Docker @('inspect','--format','{{.Id}}|{{.Image}}|{{.State.Running}}',$id)).Trim() -cne "$id|$($script:originalImages[$s])|false"){throw 'Old writer drift.'}
  $om=$env:RAC_GABRIEL_MATRIX_PATH;$ot=$env:RAC_METRICS_DIR
  try{
   $env:RAC_GABRIEL_MATRIX_PATH=$script:matrix;$env:RAC_METRICS_DIR=$script:metrics
   $a=Get-Args $s $false;$b=Get-Args $s $true
   if((Read-Docker ($a+@('config','--hash',$s))).Trim() -cne "$s $($script:configHashes[$s])"){throw 'Original config hash drift.'}
   $o=((Read-Docker ($a+@('config','--format','json')))|ConvertFrom-Json -AsHashtable).services[$s]
   $c=((Read-Docker ($b+@('config','--format','json')))|ConvertFrom-Json -AsHashtable).services[$s]
   if([string]$c.image -cne ('rac-candidate-'+$s+':20261226-9792436') -or (Read-Docker @('image','inspect','--format','{{.Id}}',[string]$c.image)).Trim() -cne $script:candidateImages[$s]){throw 'Candidate image drift.'}
   $candidateJson=ConvertTo-Json $c -Depth 100 -Compress
   $c.image=$o.image;if((ConvertTo-Json $c -Depth 100 -Compress) -cne (ConvertTo-Json $o -Depth 100 -Compress)){throw 'Candidate config not image-only.'}
   $hash=(Read-Docker ($b+@('config','--hash',$s))).Trim();if($hash -cnotmatch ('^'+$s+' ([a-f0-9]{64})$')){throw 'Candidate config hash refused.'}
   $candidateHash=$Matches[1]
   if($s -ceq 'web'){
    # Compose validates project-level external volumes even with --no-deps.
    # Existing protected DP overlay remaps obsolete API volume; the Web
    # service configuration and hash must remain byte-identical.
    Assert-FilePin $script:files[5][0] $script:files[5][1]
    $overlayArgs=$a+@('-f',$script:files[5][0],'-f',$script:overlays.web[0])
    $overlayConfig=(Read-Docker ($overlayArgs+@('config','--format','json')))|ConvertFrom-Json -AsHashtable
    $volume=$overlayConfig.volumes['rac-api-dpkeys']
    if((ConvertTo-Json $overlayConfig.services.web -Depth 100 -Compress) -cne $candidateJson -or (Read-Docker ($overlayArgs+@('config','--hash','web'))).Trim() -cne $hash -or !$volume.external -or $volume.name -cne 'rac-isolated_api-dpkeys-encrypted-37640362ecf8' -or (Read-Docker @('volume','inspect','--format','{{.Name}}',$volume.name)).Trim() -cne $volume.name){throw 'Protected DP overlay changed Web or volume identity.'}
    $b=$overlayArgs
   }
   [pscustomobject]@{Args=$b;Hash=$candidateHash;Image=$script:candidateImages[$s];Matrix=$script:matrix;Metrics=$script:metrics}
  }finally{$env:RAC_GABRIEL_MATRIX_PATH=$om;$env:RAC_METRICS_DIR=$ot}
 } $Service $OldId
 $om=$env:RAC_GABRIEL_MATRIX_PATH;$ot=$env:RAC_METRICS_DIR
 try{$env:RAC_GABRIEL_MATRIX_PATH=$p.Matrix;$env:RAC_METRICS_DIR=$p.Metrics;Invoke-CopyDocker ($p.Args+@('up','-d','--no-deps','--no-build','--pull','never',$Service))|Out-Null}
 finally{$env:RAC_GABRIEL_MATRIX_PATH=$om;$env:RAC_METRICS_DIR=$ot}
 $newId=(DockerText @('inspect','--format','{{.Id}}',"rac-isolated-$Service-1")).Trim()
 if($newId -cnotmatch '\A[0-9a-f]{64}\z' -or $newId -ceq $OldId -or (DockerText @('inspect','--format','{{index .Config.Labels "com.docker.compose.config-hash"}}',$newId)).Trim() -cne $p.Hash){throw 'Candidate recreated config hash refused.'}
 Wait-Healthy $newId $p.Image $Service
}
Assert-Tasks
$pending=@(Get-CimInstance Win32_Process|Where-Object{$_.Name -match '^docker(\.exe)?$' -and [string]$_.CommandLine -match '\bstop\b' -and (([string]$_.CommandLine).Contains($api) -or ([string]$_.CommandLine).Contains($web))})
if($pending.Count){throw 'Graceful stop request still pending.'}
$states=@{}
foreach($s in @('api','web')){
 $id=if($s -ceq 'api'){$api}else{$web}
 $meta=(DockerText @('inspect','--format','{{.Id}}|{{.Image}}|{{.State.Running}}',$id)).Trim()
 if($meta -cnotin @("$id|$($oldImages[$s])|false","$id|$($oldImages[$s])|true")){throw 'Original writer image drift.'}
 $states[$s]=$meta.EndsWith('|true')
}
$otherBefore=Snapshot-Other
if($Mode -ceq 'RecoverOriginal49' -and $states.api){
 # Partial stop may recover only before first transaction invocation.
 if((Test-Path -LiteralPath (Join-Path $privateDir 'transaction-launch.json')) -or (Test-Path -LiteralPath (Join-Path $privateDir 'commit-result.json'))){throw 'Partial recovery after transaction intent refused.'}
 $null=Check-Db 49 '500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB' 65 -PartialOriginal
 Wait-Healthy $api $oldImages.api 'api'
 $before=Count-Orders
 if(!$states.web){Invoke-CopyDocker @('start',$web)|Out-Null}
 Wait-Healthy $web $oldImages.web 'web'
 if((Count-Orders) -cne $before -or (Snapshot-Other) -cne $otherBefore){throw 'Partial recovery order or service drift.'}
 Write-Output 'RAC_PARTIAL_RECOVERY49_OK_NO_TRANSACTION_INTENT';return
}
Assert-Stopped $api $web
$base=$null
if(Test-Path -LiteralPath (Join-Path $privateDir 'baseline.json')){
 $base=Read-Receipt 'baseline.json'
 if($base.RunId -cne $RunId -or $base.SqlContainerId -cne $live -or $base.OriginalApiId -cne $api -or $base.OriginalWebId -cne $web -or $base.HistoryCount -ne 49 -or !$base.DbccPassed){throw 'Baseline receipt refused.'}
}
if($Mode -ceq 'RecoverOriginal49'){
 if(Test-Path -LiteralPath (Join-Path $privateDir 'commit-result.json')){throw 'Committed run cannot start old writers.'}
 if((Test-Path -LiteralPath (Join-Path $privateDir 'transaction-launch.json')) -and !$base){throw 'Transaction attempted without baseline proof.'}
 $db=Check-Db 49 '500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB' 65
 $dig=Read-Digests $false
 if($base){if($db.DatabaseId -ne $base.DatabaseId -or $db.DatabaseGuid -cne $base.DatabaseGuid){throw 'Recovery identity drift.'};foreach($k in $dig.Keys){if($dig[$k] -cne $base.Baseline[$k]){throw 'Recovery baseline mismatch.'}}}
}else{
 if(!$base){throw 'Candidate baseline missing.'}
 $pre=Read-Receipt 'preflight-receipt.json';$launch=Read-Receipt 'transaction-launch.json';$commit=Read-Receipt 'commit-result.json';$sha=Read-Receipt 'fresh.bak.enc'
 foreach($x in @($launch,$commit)){if($x.RunId -cne $RunId -or $x.SqlContainerId -cne $live -or $x.DatabaseId -ne $base.DatabaseId -or $x.DatabaseGuid -cne $base.DatabaseGuid -or $x.BackupSha -cne $sha){throw 'Cutover receipt drift.'}}
 if($pre.Receipt.RunId -cne $RunId -or $pre.EncryptedBackupSha -cne $sha -or $launch.SqlSha -cne $commit.SqlSha -or $commit.HistoryCount -ne 62){throw 'Cutover receipt/backup drift.'}
 $expected=@('RAC_OPERATIONAL_EXCLUSIVE_OWNER_OK','RAC_OPERATIONAL_BASELINE_49_OK')+@(1..13|ForEach-Object{'RAC_OPERATIONAL_BATCH_'+$_+'_OK'})+@('RAC_OPERATIONAL_PRECOMMIT_62_OK','RAC_OPERATIONAL_PRECOMMIT_62_OK','RAC_OPERATIONAL_COMMIT_62_OK','RAC_OPERATIONAL_POSTCOMMIT_62_OK','RAC_OPERATIONAL_POSTCOMMIT_62_OK','RAC_OPERATIONAL_MULTI_USER_OK')
 if(($commit.Markers -join '|') -cne ($expected -join '|')){throw 'Commit markers refused.'}
 $db=Check-Db 62 '8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0' 82
 if($db.DatabaseId -ne $base.DatabaseId -or $db.DatabaseGuid -cne $base.DatabaseGuid){throw 'Candidate DB identity drift.'}
 $dig=Read-Digests $true;foreach($k in @('ORDER_STATE_SHA','MEMBERSHIP_SHA','EXTERNAL_ACL_SHA')){if($dig[$k] -cne $base.Baseline[$k]){throw 'Candidate protected digest mismatch.'}}
}
$before=Count-Orders;Assert-Tasks
try{
 if($Mode -ceq 'RecoverOriginal49'){
  Invoke-CopyDocker @('start',$api)|Out-Null;Wait-Healthy $api $oldImages.api 'api'
  Invoke-CopyDocker @('start',$web)|Out-Null;Wait-Healthy $web $oldImages.web 'web'
 }else{Start-Candidate 'api' $api;Start-Candidate 'web' $web}
 if((Count-Orders) -cne $before -or (Snapshot-Other) -cne $otherBefore){throw 'Order counts or other services changed.'}
 Write-Output "RAC_RESUME_OK mode=$Mode API_WEB_HEALTH_FLAGS_OK ORDER_COUNTS_UNCHANGED OTHER_SEVEN_UNCHANGED"
}catch{Write-Host 'RESUME_FAILED_REVIEW_ACTUAL_SERVICE_STATE_NO_AUTOMATIC_RESTORE';throw}
