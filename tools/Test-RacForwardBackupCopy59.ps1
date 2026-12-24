#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Execute)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$source='C:\Users\Carlos Eduardo\source\repos\RAC\backups\RAC-RAC_Isolated-20261223-020002-da112b7a2d104a78857a6b8b8274fd64.bak.enc'
$sourceSha='66211AA28D1E3108FCB09022828149ADAB533F5189D6592ABE15058B9657DAC6'
$forwardSha='4E3CCCD488972161A9DEC70D209AB13A7DA6D7F78B5BBE8FA6C95628BA4B33DC'
$image='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'
$cryptoSha='F6ECC95F30C9BBE9D730A96E66EDB6814D530E90E1F162763DCF629B86B3BDC2'
$artifact=Join-Path $env:LOCALAPPDATA "RAC-Viso-Audit\stage02-forward-49-to-59-$forwardSha.sql"
$root=Split-Path -Parent $PSScriptRoot
if(!$Execute){
 [pscustomobject]@{Mode='PLAN_ONLY';Target=59;ForwardMigrations=10;BackupSha=$sourceSha;ForwardSha=$forwardSha;Image=$image;Network='none';PublishedPorts=0;OperationalSql=$false}
 return
}
if($env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or (Split-Path -Leaf $root) -cne 'Stage02-ForwardBackupCopy59'){throw 'Unexpected approved checkout/host.'}
$run=[guid]::NewGuid().ToString('N')
$db="RAC_UpgradeCopy_$run";$name="rac-upgrade-copy-$run";$volume="rac-upgrade-copy-data-$run"
$labelKey='rac.forwardcopy.run';$label="$labelKey=$run"
$privateDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-PrivateCopy-$run"
$currentSid=[Security.Principal.WindowsIdentity]::GetCurrent().User
$allowedSids=@(@($currentSid.Value,'S-1-5-18','S-1-5-32-544')|Select-Object -Unique)
$containerId=$null;$volumeMade=$false;$dirMade=$false;$operationalBefore=$null
$script:stage='PREFLIGHT';$success=$false;$cleanup=$false;$originalVerified=$false;$backupVerified=$false
function Stage([string]$s){$script:stage=$s;Write-Output "STAGE=$s"}
function Classify-CopyProcess([string]$Name,[string]$CommandLine){
 $nameLower=$Name.ToLowerInvariant()
 if($nameLower -notmatch '^(dotnet|msbuild|vbcscompiler|java|gradle|testhost|vstest.console|node|python|pythonw|pwsh|powershell|cmd)(\.exe)?$'){return 'IGNORE'}
 if(!$CommandLine){if($nameLower -match '^(dotnet|msbuild|vbcscompiler|java|gradle|testhost|vstest.console)'){return 'ACTION'};return 'IGNORE'}
 $repo=$CommandLine -match '(?i)RAC-Viso|source[\\/]repos[\\/]RAC|stage02-forward|graphify'
 $action=$CommandLine -match '(?i)(?:^|\s)(?:build|test|restore|publish|--test|--runInBand)(?:\s|$)|testhost|vstest|gradle|jest|vitest|tsc\.js|vite\.js|npm-cli\.js|pnpm\.cjs|graphify'
 if($nameLower -match '^(testhost|vstest.console|gradle)'){return 'ACTION'}
 if($nameLower -match '^(dotnet|msbuild)' -and $CommandLine -match '(?i)[/-]nodemode(?::\d+)?(?:\s|$)'){
  if($repo -or $action){return 'ACTION'};return 'IDLE_WORKER'
 }
 if($nameLower -match '^vbcscompiler'){
  if($repo -or $action){return 'ACTION'};return 'IDLE_WORKER'
 }
 if($nameLower -match '^(dotnet|msbuild)'){return 'ACTION'}
 if($repo -or $action){return 'ACTION'}
 return 'IGNORE'
}
function Read-GuardSample([long]$MinimumFreeKiB){
 $cpu=(Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
 $mem=(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
 $drive=Get-PSDrive -Name ([IO.Path]::GetPathRoot($privateDir).Substring(0,1)) -PSProvider FileSystem
 $workers=@{};$active=0
 foreach($process in @(Get-CimInstance Win32_Process)){
  if($process.ProcessId -eq $PID){continue}
  $kind=Classify-CopyProcess $process.Name ([string]$process.CommandLine)
  if($kind -eq 'ACTION'){$active++;continue}
  if($kind -eq 'IDLE_WORKER'){
   $p=Get-Process -Id $process.ProcessId -ErrorAction SilentlyContinue
   if(!$p -or $null -eq $p.CPU){$active++;continue}
   $workers[[string]$process.ProcessId]=[pscustomobject]@{Cpu=[double]$p.CPU;Start=$p.StartTime.ToUniversalTime().Ticks}
  }
 }
 Write-Host "CPU=$cpu FREE_KB=$mem FREE_DISK_GB=$([math]::Floor($drive.Free/1GB)) ACTIVE_ACTIONS=$active IDLE_CANDIDATES=$($workers.Count)"
 if($cpu -ge 80 -or $mem -lt $MinimumFreeKiB -or $drive.Free -lt 10GB -or $active -gt 0){throw 'Resource guard.'}
 return $workers
}
function Assert-IdleWorkers($First,$Second){
 if($First.Count -ne $Second.Count){throw 'Worker set changed.'}
 foreach($id in $First.Keys){
  if(!$Second.ContainsKey($id) -or $First[$id].Start -ne $Second[$id].Start){throw 'Worker identity changed.'}
  $delta=$Second[$id].Cpu-$First[$id].Cpu
  if([double]::IsNaN($delta) -or [double]::IsInfinity($delta) -or $delta -lt 0 -or $delta -gt 0.1){throw 'Worker not idle.'}
 }
}
function Guard([long]$MinimumFreeKiB=8388608){
 $a=Read-GuardSample $MinimumFreeKiB;Start-Sleep -Seconds 2
 $b=Read-GuardSample $MinimumFreeKiB;Assert-IdleWorkers $a $b;Start-Sleep -Seconds 2
 $c=Read-GuardSample $MinimumFreeKiB;Assert-IdleWorkers $b $c
 Write-Output 'RESOURCE_WINDOW_OK'
}
function Invoke-CopyDocker([string[]]$Arguments,[switch]$AllowFailure){
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{$output=@(& docker --context desktop-linux @Arguments 2>&1|ForEach-Object{[string]$_});$code=$LASTEXITCODE}finally{$ErrorActionPreference=$prior}
 if(!$AllowFailure -and $code -ne 0){throw "Docker command failed at $script:stage (exit $code)."}
 [pscustomobject]@{Code=$code;Lines=$output}
}
function DockerText([string[]]$Arguments){(Invoke-CopyDocker $Arguments).Lines -join [Environment]::NewLine}
function Invoke-CopyShell([string]$Container,[string]$Command,[switch]$Bash,[switch]$AllowFailure,[ValidateRange(1,210)][int]$TimeoutSeconds=210){
 if($Container -cnotmatch '\A[0-9a-f]{64}\z'){throw 'Invalid shell target ID.'}
 $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Command))
 $interpreter=if($Bash){'bash'}else{'sh'}
 Invoke-CopyDocker @('exec',$Container,'timeout',([string]$TimeoutSeconds),'sh','-ec',"echo $encoded | base64 -d | $interpreter") -AllowFailure:$AllowFailure
}
function Assert-Regular([string]$Path){
 $f=Get-Item -LiteralPath $Path
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Regular path guard.'}
 return $f
}
function Assert-Source {
 $f=Assert-Regular $source;$side=Assert-Regular "$source.sha256"
 if($f.Length -ne 55730240 -or (Get-FileHash -LiteralPath $source).Hash -ne $sourceSha -or ([IO.File]::ReadAllText($side.FullName).Trim()) -ne $sourceSha){throw 'Encrypted backup hash or size drift.'}
}
function Assert-PrivateDir {
 $d=Get-Item -LiteralPath $privateDir
 if(!$d.PSIsContainer -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Temp identity guard.'}
 $acl=Get-Acl -LiteralPath $privateDir
 if(!$acl.AreAccessRulesProtected -or $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne $currentSid.Value){throw 'Temp ACL owner/protection guard.'}
 $access=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if($access.Count -ne $allowedSids.Count -or @($access|Where-Object{$_.IsInherited -or $_.IdentityReference.Value -notin $allowedSids -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl}).Count -ne 0){throw 'Temp ACL grant guard.'}
}
function New-PrivateDir {
 if(Test-Path -LiteralPath $privateDir){throw 'Private temp collision.'}
 $acl=[Security.AccessControl.DirectorySecurity]::new()
 $acl.SetOwner($currentSid);$acl.SetAccessRuleProtection($true,$false)
 foreach($sid in $allowedSids){
  $identity=[Security.Principal.SecurityIdentifier]::new($sid)
  $rule=[Security.AccessControl.FileSystemAccessRule]::new($identity,[Security.AccessControl.FileSystemRights]::FullControl,
   ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit),
   [Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow)
  $acl.AddAccessRule($rule)
 }
 [IO.Directory]::CreateDirectory($privateDir,$acl)|Out-Null
 $script:dirMade=$true
 Assert-PrivateDir
 [IO.File]::WriteAllText((Join-Path $privateDir 'owner.marker'),$run,[Text.UTF8Encoding]::new($false))
}
function Assert-Volume {
 if((DockerText @('volume','inspect','--format','{{.Name}}',$volume)).Trim() -cne $volume){throw 'Volume identity mismatch.'}
 $ls=(DockerText @('volume','inspect','--format','{{json .Labels}}',$volume))|ConvertFrom-Json
 if($ls.$labelKey -cne $run){throw 'Volume ownership mismatch.'}
}
function Assert-OwnedContainer {
 if($containerId -cnotmatch '\A[0-9a-f]{64}\z'){throw 'Container ID missing.'}
 $identity=(DockerText @('container','inspect','--format','{{.Id}} {{.Name}} {{.Image}}',$containerId)).Trim()
 if($identity -cne "$containerId /$name $image"){throw 'Container identity mismatch.'}
 $labels=(DockerText @('container','inspect','--format','{{json .Config.Labels}}',$containerId))|ConvertFrom-Json
 if($labels.$labelKey -cne $run){throw 'Container ownership label mismatch.'}
}
function Assert-Container {
 Assert-OwnedContainer
 if((DockerText @('container','inspect','--format','{{.HostConfig.NetworkMode}}',$containerId)).Trim() -cne 'none'){throw 'Container isolation mismatch.'}
 $limits=(DockerText @('container','inspect','--format','{{.HostConfig.Memory}} {{.HostConfig.NanoCpus}} {{.HostConfig.Privileged}} {{.HostConfig.PublishAllPorts}}',$containerId)).Trim()
 if($limits -cne '3221225472 2000000000 false false'){throw 'Container resource/privilege guard.'}
 $binds=(DockerText @('container','inspect','--format','{{json .HostConfig.Binds}}',$containerId)).Trim()
 if($binds -notin @('null','[]')){throw 'Host bind guard.'}
 $netMap=(DockerText @('container','inspect','--format','{{json .NetworkSettings.Networks}}',$containerId)).Trim()
 if($netMap -notin @('null','{}')){
  $net=$netMap|ConvertFrom-Json
  if(@($net.PSObject.Properties.Name).Count -ne 1 -or @($net.PSObject.Properties.Name)[0] -cne 'none'){throw 'Unexpected network attachment.'}
 }
 $bindings=(DockerText @('container','inspect','--format','{{json .HostConfig.PortBindings}}',$containerId)).Trim()
 if($bindings -notin @('null','{}')){throw 'Unexpected port binding.'}
 $mounts=@((DockerText @('container','inspect','--format','{{json .Mounts}}',$containerId))|ConvertFrom-Json)
 if($mounts.Count -ne 1 -or $mounts[0].Type -cne 'volume' -or $mounts[0].Name -cne $volume -or $mounts[0].Destination -cne '/var/opt/mssql'){throw 'Unexpected mount.'}
 Assert-Volume
}
function Original-Snapshot {
 $expected=@('rac-isolated-sql-1','rac-isolated-api-1','rac-isolated-web-1','rac-isolated-proxy-1','rac-isolated-grafana-1','rac-isolated-prometheus-1','rac-isolated-blackbox-1','rac-isolated-container-metrics-1','rac-isolated-alertmanager-1')
 $ids=@((Invoke-CopyDocker @('ps','-aq','--filter','label=com.docker.compose.project=rac-isolated','--no-trunc')).Lines|Where-Object{$_.Trim()})
 if($ids.Count -ne 9 -or @($ids|Select-Object -Unique).Count -ne 9){throw 'Original project container count mismatch.'}
 $lines=@();$seen=@();$apiId=$null
 foreach($id in $ids){
  if($id -cnotmatch '\A[0-9a-f]{64}\z'){throw 'Original ID invalid.'}
  $state=(DockerText @('container','inspect','--format','{{.Id}} {{.Name}} {{.Image}} {{.State.StartedAt}} {{.State.Running}} {{if index .State \"Health\"}}{{(index .State \"Health\").Status}}{{else}}none{{end}}',$id)).Trim()
  $parts=$state.Split(' ')
  if($parts.Count -ne 6 -or $parts[0] -cne $id -or $parts[2] -cnotmatch '\Asha256:[0-9a-f]{64}\z' -or $parts[4] -cne 'true'){throw 'Original service identity/running guard.'}
  $n=$parts[1].TrimStart('/')
  if($n -cnotin $expected -or $n -cin $seen -or $parts[5] -notin @('healthy','none')){throw 'Original name or health guard.'}
  if($n -cin @('rac-isolated-sql-1','rac-isolated-api-1','rac-isolated-web-1') -and $parts[5] -cne 'healthy'){throw 'Original core health guard.'}
  if($n -ceq 'rac-isolated-api-1'){$apiId=$id}
  $seen+=$n;$lines+=$state
 }
 if($seen.Count -ne 9 -or !$apiId){throw 'Original complete service identity guard.'}
 $shell="exec 3<>/dev/tcp/127.0.0.1/8080; printf 'GET /api/health HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3; cat <&3"
 $health=(Invoke-CopyShell $apiId $shell -Bash).Lines -join [Environment]::NewLine
 if($health -notmatch '^HTTP/1\.1 200 ' -or $health -notmatch '"status"\s*:\s*"ok"' -or $health -notmatch '"environment"\s*:\s*"SIMULACAO_LOCAL"' -or $health -notmatch '"realOrdersEnabled"\s*:\s*false' -or $health -notmatch '"testnetOrderEnabled"\s*:\s*false'){throw 'Original API health or flags guard.'}
 return (($lines|Sort-Object) -join ';')
}
function Assert-PrivateFile([string]$Path){
 $f=Assert-Regular $Path
 if($f.Directory.FullName -cne $privateDir){throw 'Temp file outside owned directory.'}
 $acl=Get-Acl -LiteralPath $Path
 $access=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne $currentSid.Value -or $access.Count -eq 0 -or @($access|Where-Object{$_.IdentityReference.Value -notin $allowedSids -or $_.AccessControlType -ne 'Allow'}).Count -ne 0){throw 'Temp file ACL drift.'}
 return $f
}
function Write-Sql([string]$File,[string]$Sql){
 Assert-PrivateDir
 if($File -notin @('restore.sql','principal.sql','upgrade.sql','checkdb.sql')){throw 'SQL file guard.'}
 $path=Join-Path $privateDir $File
 if(Test-Path -LiteralPath $path){throw 'SQL file exists.'}
 [IO.File]::WriteAllText($path,$Sql,[Text.UTF8Encoding]::new($false))
 $null=Assert-PrivateFile $path
 Assert-Container
 Invoke-CopyDocker @('cp',$path,('{0}:/tmp/{1}' -f $containerId,$File))|Out-Null
}
function Get-CopyReadyMarkerCommand {
 'if [ ! -r /var/opt/mssql/log/errorlog ]; then echo MARKER_PENDING; exit 0; fi; if grep -Fqi "SQL Server is now ready for client connections" /var/opt/mssql/log/errorlog; then echo MARKER_READY; else rc=$?; if [ "$rc" -eq 1 ]; then echo MARKER_PENDING; else exit "$rc"; fi; fi'
}
function Classify-CopyReadyMarkerResult([int]$ExitCode,[string[]]$Lines){
 if($ExitCode -ne 0){return 'MARKER_ERROR'}
 $nonEmpty=@($Lines|ForEach-Object{$_.Trim()}|Where-Object{$_})
 if($nonEmpty.Count -eq 1 -and $nonEmpty[0] -cin @('MARKER_READY','MARKER_PENDING')){return $nonEmpty[0]}
 return 'INVALID_RESPONSE'
}
function Get-CopyReadyCommand {
 'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -l 3 -t 5 -d master -h -1 -W -Q "SET NOCOUNT ON; SELECT 1;"'
}
function Classify-CopyReadyResult([int]$ExitCode,[string[]]$Lines){
 $output=$Lines -join [Environment]::NewLine
 if($ExitCode -eq 0){
  if(@($Lines|Where-Object{$_.Trim() -ceq '1'}).Count -eq 1 -and @($Lines|Where-Object{$_.Trim() -ne '' -and $_.Trim() -cne '1'}).Count -eq 0){return 'READY'}
  return 'INVALID_RESPONSE'
 }
 if($output -match '(?i)Login failed|18456'){return 'AUTH_REJECTED'}
 if($output -match '(?i)certificate|SSL Provider|TLS'){return 'TLS_REJECTED'}
 if($output -match '(?i)(?:sh|bash|timeout|base64):.*(?:syntax error|not found|invalid option)'){return 'TRANSPORT_ERROR'}
 if($ExitCode -in @(124,137) -or $output -match '(?i)login timeout|timed out|timeout expired'){return 'TIMEOUT'}
 if($output -match '(?i)network-related|connection refused|TCP Provider|unable to connect|server was not found'){return 'NETWORK_UNAVAILABLE'}
 return 'CLIENT_FAILURE'
}
function Invoke-Sql([string]$Database,[string]$File,[string[]]$Expected){
 Assert-Container
 if($Database -cne 'master' -and $Database -cne $db){throw 'SQL database guard.'}
 if($File -notin @('restore.sql','principal.sql','upgrade.sql','checkdb.sql')){throw 'SQL file guard.'}
 $cmd='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -V 11 -r 1 -h -1 -W -l 15 -t 180 -d '+$Database+' -i /tmp/'+$File
 $result=Invoke-CopyShell $containerId $cmd -AllowFailure
 $safe=@($result.Lines|ForEach-Object{$_.Trim()}|Where-Object{$_ -cmatch '\ARAC_COPY_[A-Z0-9_]+\z'})
 $numbers=@($result.Lines|ForEach-Object{if($_ -match '\bMsg\s+([0-9]+),'){$Matches[1]}}|Select-Object -Unique)
 if($result.Code -ne 0 -or $numbers.Count -ne 0){
  Write-Output "SQL_EXIT=$($result.Code) SQL_NUMBERS=$($numbers -join ',')"
  throw 'SQL copy batch failed.'
 }
 if(($safe -join '|') -cne ($Expected -join '|')){throw 'SQL ordered receipt mismatch.'}
 $safe|Write-Output
}
try{
 Stage 'PREFLIGHT_RESOURCES'
 Guard
 Stage 'PREFLIGHT_CONTEXT'
 if((DockerText @('context','inspect','desktop-linux','--format','{{.Endpoints.docker.Host}}')).Trim() -cne 'npipe:////./pipe/dockerDesktopLinuxEngine'){throw 'Local Docker context guard.'}
 Stage 'PREFLIGHT_SOURCE'
 Assert-Source
 Stage 'PREFLIGHT_CRYPTO'
 $key=Assert-Regular (Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto\aes-hmac-key.dpapi')
 $crypto=Assert-Regular (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1')
 if((Get-FileHash -LiteralPath $crypto.FullName).Hash -ne $cryptoSha){throw 'Crypto module pin changed.'}
 Stage 'PREFLIGHT_IMAGE'
 if((DockerText @('image','inspect',$image,'--format','{{.Id}}')).Trim() -cne $image){throw 'Pinned local SQL image missing.'}
 Stage 'PREFLIGHT_SQL_PLAN'
 $copyModule=Assert-Regular (Join-Path $PSScriptRoot 'RacForwardBackupCopy59Sql.psm1')
 if((Get-FileHash -LiteralPath $copyModule.FullName).Hash -ne '03D444B0BC0B9AEE865AD970435E82F8B717217F856FC4FE3E3625C83E0D5841'){throw '59 copy SQL module pin changed.'}
 Import-Module $copyModule.FullName -Force
 $upgrade=New-RacCopyUpgradeSql -Run $run -Database $db -ForwardPath $artifact -RolePath (Join-Path $root 'deploy\sql\runtime-role.sql') -ProbePath (Join-Path $root 'src\RAC.Infrastructure\RacSqlRuntimePermissionProbe.cs')
 $principal=New-RacCopyPrincipalMappingSql -Run $run -Database $db
 Stage 'PREFLIGHT_ORIGINAL'
 $operationalBefore=Original-Snapshot
 Stage 'ISOLATION_SETUP'
 if((Invoke-CopyDocker @('container','inspect',$name) -AllowFailure).Code -eq 0 -or (Invoke-CopyDocker @('volume','inspect',$volume) -AllowFailure).Code -eq 0){throw 'GUID resource collision.'}
 if((DockerText @('volume','create','--label',$label,$volume)).Trim() -cne $volume){throw 'Volume create failed.'}
 $volumeMade=$true;Assert-Volume
 if(Test-Path Env:MSSQL_SA_PASSWORD){throw 'Preexisting SA environment not used.'}
 $env:MSSQL_SA_PASSWORD='Rac!'+[guid]::NewGuid().ToString('N')+'a9'
 try{
  $containerId=(DockerText @('create','--pull','never','--name',$name,'--label',$label,'--network','none','--cpus','2','--memory','3g','--env','ACCEPT_EULA=Y','--env','MSSQL_PID=Developer','--env','MSSQL_AGENT_ENABLED=false','--env','MSSQL_SA_PASSWORD','--mount',"type=volume,source=$volume,target=/var/opt/mssql",$image)).Trim()
 }finally{Remove-Item Env:MSSQL_SA_PASSWORD -ErrorAction SilentlyContinue}
 Assert-Container
 Invoke-CopyDocker @('start',$containerId)|Out-Null
 Stage 'SQL_READY'
 $ready=$false;$readyCmd=Get-CopyReadyCommand;$markerCmd=Get-CopyReadyMarkerCommand;$markerLast=''
 $clock=[Diagnostics.Stopwatch]::StartNew();$attempt=0;$lastCategory=''
 while($clock.Elapsed.TotalSeconds -lt 180){
  Assert-Container
  $remaining=[int][math]::Floor(180-$clock.Elapsed.TotalSeconds)
  if($remaining -lt 1){break}
  $markerReply=Invoke-CopyShell $containerId $markerCmd -AllowFailure -TimeoutSeconds ([math]::Min(8,$remaining))
  $markerCategory=Classify-CopyReadyMarkerResult $markerReply.Code $markerReply.Lines
  if($markerCategory -cne $markerLast){Write-Output "SQL_STARTUP_MARKER=$markerCategory";$markerLast=$markerCategory}
  if('MARKER_READY' -cne $markerCategory){
   if($markerCategory -cne 'MARKER_PENDING'){throw 'SQL startup marker terminal category.'}
   if($clock.Elapsed.TotalSeconds -lt 180){Start-Sleep -Seconds 2}
   continue
  }
  $remaining=[int][math]::Floor(180-$clock.Elapsed.TotalSeconds)
  if($remaining -lt 1){break}
  $attempt++
  $reply=Invoke-CopyShell $containerId $readyCmd -AllowFailure -TimeoutSeconds ([math]::Min(8,$remaining))
  $category=Classify-CopyReadyResult $reply.Code $reply.Lines
  if($category -cne $lastCategory){Write-Output "SQL_READY_CATEGORY=$category ATTEMPT=$attempt";$lastCategory=$category}
  if($category -eq 'READY'){$ready=$true;break}
  if($category -notin @('TIMEOUT','NETWORK_UNAVAILABLE')){throw 'SQL readiness terminal client category.'}
  if($clock.Elapsed.TotalSeconds -lt 180){Start-Sleep -Seconds 2}
 }
 Write-Output "SQL_READY_ATTEMPTS=$attempt ELAPSED_MS=$($clock.ElapsedMilliseconds) LAST_CATEGORY=$lastCategory"
 if(!$ready){throw 'SQL readiness deadline reached.'}
 $diskLines=(Invoke-CopyDocker @('exec',$containerId,'df','-Pk','/var/opt/mssql')).Lines
 if($diskLines.Count -ne 2){throw 'Docker disk output guard.'}
 $free=($diskLines[1].Trim() -split '\s+')[3]
 if($free -notmatch '^\d+$' -or [long]$free -lt 3145728){throw 'Docker volume disk guard.'}
 Guard 5242880
 Stage 'PROTECTED_COPY'
 New-PrivateDir
 $encrypted=Join-Path $privateDir 'copy.bak.enc';$plain=Join-Path $privateDir 'copy.bak'
 [IO.File]::Copy($source,$encrypted,$false)
 $null=Assert-PrivateFile $encrypted
 if((Get-FileHash -LiteralPath $encrypted).Hash -ne $sourceSha){throw 'Encrypted copy mismatch.'}
 Assert-Source
 Import-Module $crypto.FullName -Force
 # Hold a read-sharing lease; no bytes read here. It prevents removal or overwrite
 # of the existing DPAPI file while the approved module opens it internally.
 $lease=[IO.File]::Open($key.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
 try{$plainSha=Test-RacBackupEncryptedFile -Path $encrypted -OriginalSha256 '' -RestoreDestination $plain}
 finally{$lease.Dispose()}
 $null=Assert-PrivateFile $plain
 if($plainSha -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $plain).Hash -ne $plainSha){throw 'Plain copy mismatch.'}
 Assert-Container
 $remote="/var/opt/mssql/data/RAC-forward-$run.bak"
 Invoke-CopyDocker @('cp',$plain,('{0}:{1}' -f $containerId,$remote))|Out-Null
 Invoke-CopyDocker @('exec','-u','0',$containerId,'chown','10001:0',$remote)|Out-Null
 Invoke-CopyDocker @('exec','-u','0',$containerId,'chmod','600',$remote)|Out-Null
 $remoteHash=((DockerText @('exec',$containerId,'sha256sum',$remote)).Trim() -split '\s+')[0]
 if($remoteHash -ne $plainSha){throw 'Container plaintext copy mismatch.'}
 Remove-Item -LiteralPath $plain -Force
 if(Test-Path -LiteralPath $plain){throw 'Plaintext host cleanup failed.'}
 Stage 'RESTORE_GUID_COPY'
 $restore=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'master' OR DB_ID(N'$db') IS NOT NULL OR DB_ID(N'RAC_Isolated') IS NOT NULL
 THROW 51090,'Fresh server guard',1;
RESTORE VERIFYONLY FROM DISK=N'$remote' WITH CHECKSUM;
RESTORE DATABASE [$db] FROM DISK=N'$remote' WITH CHECKSUM,
 MOVE N'RAC_Isolated' TO N'/var/opt/mssql/data/$db.mdf',
 MOVE N'RAC_Isolated_log' TO N'/var/opt/mssql/data/$db.ldf';
IF DB_ID(N'$db') IS NULL OR DB_ID(N'RAC_Isolated') IS NOT NULL THROW 51090,'Restored target guard',1;
IF NOT EXISTS (
 SELECT 1 FROM sys.databases
 WHERE database_id=DB_ID(N'$db') AND name COLLATE Latin1_General_100_BIN2=N'$db'
 AND state_desc=N'ONLINE' AND is_trustworthy_on=0
 AND is_db_chaining_on=0 AND is_broker_enabled=0
)
 THROW 51090,'Restored target safety guard',1;
PRINT 'RAC_COPY_RESTORED_CHECKSUM_OK';
DBCC CHECKDB ([$db]) WITH NO_INFOMSGS, ALL_ERRORMSGS;
PRINT 'RAC_COPY_BASELINE_DBCC_OK';
"@
 Write-Sql 'restore.sql' $restore
 Invoke-Sql 'master' 'restore.sql' @('RAC_COPY_RESTORED_CHECKSUM_OK','RAC_COPY_BASELINE_DBCC_OK')
 Invoke-CopyDocker @('exec','-u','0',$containerId,'rm','--',$remote)|Out-Null
 Stage 'PRIVATE_PRINCIPAL_MAPPING'
 Write-Sql 'principal.sql' $principal
 Invoke-Sql 'master' 'principal.sql' @('RAC_COPY_RUNTIME_ORPHAN_MAPPED_OK')
 Stage 'TRANSACTIONAL_UPGRADE_59'
 Write-Sql 'upgrade.sql' $upgrade
 Invoke-Sql $db 'upgrade.sql' @('RAC_COPY_BASELINE_49_OK','RAC_COPY_ROLLBACK_49_ACL_COUNTS_OK','RAC_COPY_COMMIT_59_PROFILE_COUNTS_OK','RAC_COPY_UPGRADE_OK')
 Stage 'POST_CHECKDB'
 $check=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'$db' OR NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=0 AND name=N'RacForwardCopyOwner' AND CONVERT(nvarchar(32),value)=N'$run')
 THROW 51090,'Copy marker guard',1;
DBCC CHECKDB ([$db]) WITH NO_INFOMSGS, ALL_ERRORMSGS;
PRINT 'RAC_COPY_TARGET_DBCC_OK';
"@
 Write-Sql 'checkdb.sql' $check
 Invoke-Sql $db 'checkdb.sql' @('RAC_COPY_TARGET_DBCC_OK')
 $success=$true
}catch{
 Write-Output "COPY_FAILED stage=$script:stage type=$($_.Exception.GetType().Name)"
}finally{
 Stage 'CLEANUP'
 $failures=[System.Collections.Generic.List[string]]::new()
 if($containerId){
  try{Assert-OwnedContainer;Invoke-CopyDocker @('rm','-f',$containerId)|Out-Null
   if((Invoke-CopyDocker @('container','inspect',$containerId) -AllowFailure).Code -eq 0){throw 'Container still exists.'}
  }catch{$failures.Add('container')}
 }
 if($volumeMade){
  try{Assert-Volume
   $attached=(DockerText @('ps','-a','--filter',"volume=$volume",'--format','{{.ID}}')).Trim()
   if($attached){throw 'Volume attached.'}
   Invoke-CopyDocker @('volume','rm',$volume)|Out-Null
   if((Invoke-CopyDocker @('volume','inspect',$volume) -AllowFailure).Code -eq 0){throw 'Volume still exists.'}
  }catch{$failures.Add('volume')}
 }
 if($dirMade){
  try{
   Assert-PrivateDir
   $marker=Join-Path $privateDir 'owner.marker'
   $null=Assert-PrivateFile $marker
   if([IO.File]::ReadAllText($marker) -cne $run){throw 'Private marker mismatch.'}
   foreach($f in @(Get-ChildItem -LiteralPath $privateDir -Force)){
    if($f.Name -eq 'owner.marker'){continue}
    if($f.Name -notin @('copy.bak.enc','copy.bak','restore.sql','principal.sql','upgrade.sql','checkdb.sql') -and $f.Name -cnotmatch '\Acopy\.bak\.enc\.verify\.[0-9a-f]{32}\.tmp\z'){throw 'Unexpected temp member.'}
    $null=Assert-PrivateFile $f.FullName
    Remove-Item -LiteralPath $f.FullName -Force
   }
   Remove-Item -LiteralPath $marker -Force
   [IO.Directory]::Delete($privateDir,$false)
   if(Test-Path -LiteralPath $privateDir){throw 'Private directory still exists.'}
  }catch{$failures.Add('private-temp')}
 }
 try{
  if($operationalBefore){
   if((Original-Snapshot) -cne $operationalBefore){throw 'Original services changed.'}
   $originalVerified=$true
  }
  Assert-Source
  $backupVerified=$true
  $remainContainers=(DockerText @('ps','-a','--filter',"label=$label",'--format','{{.ID}}')).Trim()
  $remainVolumes=(DockerText @('volume','ls','--filter',"label=$label",'--format','{{.Name}}')).Trim()
  if($remainContainers -or $remainVolumes -or (Test-Path -LiteralPath $privateDir)){throw 'Owned resource still present.'}
 }catch{$failures.Add('verification')}
 $cleanup=$failures.Count -eq 0
 Write-Output "COPY_END run=$run success=$success cleanup=$cleanup originalBackupUnchanged=$backupVerified originalIdsAndHealthUnchanged=$originalVerified cleanupBlocks=$($failures -join ',')"
}
if(!$success -or !$cleanup){exit 3}
