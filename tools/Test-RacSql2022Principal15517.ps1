#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Execute)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$image='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'
$root=Split-Path -Parent $PSScriptRoot
if(!$Execute){
 [pscustomobject]@{Mode='PLAN_ONLY';Image=$image;SyntheticOnly=$true;Query='SYNTHETIC_PRINCIPAL_15517';Endpoint='tcp:127.0.0.1,1433';Network='none';Mounts=0;PublishedPorts=0;DeadlineSeconds=180}
 return
}
if($env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or (Split-Path -Leaf $root) -cne 'Stage02-ForwardBackupCopy58'){throw 'Approved checkout/host required.'}
$run=[guid]::NewGuid().ToString('N');$name="rac-sql2022-principal-$run"
$labelKey='rac.sqlprincipal.run';$label="$labelKey=$run"
$containerId=$null;$operationalBefore=$null;$originalVerified=$false;$ready=$false;$success=$false;$cleanup=$false
$script:stage='PREFLIGHT'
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
 $drive=Get-PSDrive -Name ([IO.Path]::GetPathRoot($env:LOCALAPPDATA).Substring(0,1)) -PSProvider FileSystem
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

function Get-PrincipalReceiptResult([int]$ExitCode,[string[]]$Lines){
 $expected=@('RAC_15517_RUNTIME_VALID','RAC_15517_RUNTIME_ORPHAN_RED','RAC_15517_RUNTIME_DISABLED_GREEN','RAC_15517_OWNER_ORPHAN_METADATA','RAC_15517_OWNER_ORPHAN_RED','RAC_15517_RUNTIME_WITH_ORPHAN_OWNER','RAC_15517_OWNER_GREEN')
 $safe=@($Lines|ForEach-Object{$_.Trim()}|Where-Object{$_ -cin $expected})
 $unknown=@($Lines|ForEach-Object{$_.Trim()}|Where-Object{$_ -cmatch '\ARAC_15517_' -and $_ -cnotin $expected})
 $numbers=@($Lines|ForEach-Object{if($_ -match '\bMsg\s+([0-9]+),'){$Matches[1]}}|Select-Object -Unique)
 $ok=$ExitCode -eq 0 -and $numbers.Count -eq 0 -and $unknown.Count -eq 0 -and ($safe -join ';') -ceq ($expected -join ';')
 [pscustomobject]@{Success=$ok;Receipts=$safe;Numbers=$numbers}
}
function Get-PrincipalExitCode([bool]$Success,[bool]$Cleanup){
 if(!$Success -or !$Cleanup){return 3}
 return 0
}
function Assert-ReadinessOwned{
 if($containerId -cnotmatch '\A[0-9a-f]{64}\z'){throw 'Synthetic container ID missing.'}
 $identity=(DockerText @('container','inspect','--format','{{.Id}} {{.Name}} {{.Image}}',$containerId)).Trim()
 if($identity -cne "$containerId /$name $image"){throw 'Synthetic container identity mismatch.'}
 $labels=(DockerText @('container','inspect','--format','{{json .Config.Labels}}',$containerId))|ConvertFrom-Json
 if($labels.$labelKey -cne $run){throw 'Synthetic container label mismatch.'}
}
function Assert-ReadinessIsolation{
 Assert-ReadinessOwned
 $limits=(DockerText @('container','inspect','--format','{{.HostConfig.Memory}} {{.HostConfig.NanoCpus}} {{.HostConfig.Privileged}} {{.HostConfig.PublishAllPorts}}',$containerId)).Trim()
 if($limits -cne '3221225472 2000000000 false false'){throw 'Synthetic container resource guard.'}
 if((DockerText @('container','inspect','--format','{{.HostConfig.NetworkMode}}',$containerId)).Trim() -cne 'none'){throw 'Synthetic network mode guard.'}
 $netMap=(DockerText @('container','inspect','--format','{{json .NetworkSettings.Networks}}',$containerId)).Trim()
 if($netMap -notin @('null','{}')){
  $net=$netMap|ConvertFrom-Json
  if(@($net.PSObject.Properties.Name).Count -ne 1 -or @($net.PSObject.Properties.Name)[0] -cne 'none'){throw 'Synthetic network attachment guard.'}
 }
 if((DockerText @('container','inspect','--format','{{json .HostConfig.PortBindings}}',$containerId)).Trim() -notin @('null','{}')){throw 'Synthetic port guard.'}
 if((DockerText @('container','inspect','--format','{{json .HostConfig.Binds}}',$containerId)).Trim() -notin @('null','[]')){throw 'Synthetic host bind guard.'}
 if((DockerText @('container','inspect','--format','{{json .Mounts}}',$containerId)).Trim() -notin @('null','[]')){throw 'Synthetic mount guard.'}
}
try{
 Stage 'PREFLIGHT_RESOURCES';Guard
 Stage 'PREFLIGHT_SYNTHETIC_SQL'
 $sqlPath=Join-Path $PSScriptRoot 'RacSql15517Fixture.sql'
 $sqlFile=Get-Item -LiteralPath $sqlPath
 if($sqlFile.PSIsContainer -or ($sqlFile.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $sqlFile.Length -gt 16384){throw 'Synthetic SQL file guard.'}
 $sqlBytes=[IO.File]::ReadAllBytes($sqlPath)
 $hasher=[Security.Cryptography.SHA256]::Create()
 try{$sqlHash=([BitConverter]::ToString($hasher.ComputeHash($sqlBytes))).Replace('-','')}finally{$hasher.Dispose()}
 if($sqlHash -cne '5F5B775FFF75CEFD9635BB70E19835D1EBFCE80DBD0D713EA8B6716A127723E8'){throw 'Synthetic SQL pin guard.'}
 $sql=[Text.UTF8Encoding]::new($false,$true).GetString($sqlBytes)
 Stage 'PREFLIGHT_LOCAL_DOCKER'
 if((DockerText @('context','inspect','desktop-linux','--format','{{.Endpoints.docker.Host}}')).Trim() -cne 'npipe:////./pipe/dockerDesktopLinuxEngine'){throw 'Local Docker context guard.'}
 if((DockerText @('image','inspect',$image,'--format','{{.Id}}')).Trim() -cne $image -or (DockerText @('image','inspect',$image,'--format','{{json .Config.Volumes}}')).Trim() -notin @('null','{}')){throw 'Pinned synthetic image or implicit mount guard.'}
 $operationalBefore=Original-Snapshot
 Stage 'SYNTHETIC_CREATE'
 if((Invoke-CopyDocker @('container','inspect',$name) -AllowFailure).Code -eq 0){throw 'GUID collision.'}
 if(Test-Path Env:MSSQL_SA_PASSWORD){throw 'Preexisting SA environment not used.'}
 $env:MSSQL_SA_PASSWORD='Rac!'+[guid]::NewGuid().ToString('N')+'a9'
 try{
  $containerId=(DockerText @('create','--pull','never','--name',$name,'--label',$label,'--network','none','--cpus','2','--memory','3g','--env','ACCEPT_EULA=Y','--env','MSSQL_PID=Developer','--env','MSSQL_AGENT_ENABLED=false','--env','MSSQL_SA_PASSWORD',$image)).Trim()
 }finally{Remove-Item Env:MSSQL_SA_PASSWORD -ErrorAction SilentlyContinue}
 Assert-ReadinessIsolation
 Invoke-CopyDocker @('start',$containerId)|Out-Null
 Stage 'SYNTHETIC_NUMERIC_READINESS'
 $clock=[Diagnostics.Stopwatch]::StartNew();$attempt=0;$lastCategory='';$readyCmd=Get-CopyReadyCommand
 while($clock.Elapsed.TotalSeconds -lt 180){
  Assert-ReadinessIsolation
  $remaining=[int][math]::Floor(180-$clock.Elapsed.TotalSeconds)
  if($remaining -lt 1){break}
  $attempt++
  $reply=Invoke-CopyShell $containerId $readyCmd -AllowFailure -TimeoutSeconds ([math]::Min(8,$remaining))
  $category=Classify-CopyReadyResult $reply.Code $reply.Lines
  if($category -cne $lastCategory){Write-Output "SYNTHETIC_READY_CATEGORY=$category ATTEMPT=$attempt";$lastCategory=$category}
  if($category -eq 'READY'){$ready=$true;break}
  if($category -notin @('TIMEOUT','NETWORK_UNAVAILABLE')){throw 'Synthetic terminal readiness category.'}
  if($clock.Elapsed.TotalSeconds -lt 180){Start-Sleep -Seconds 2}
 }
 Write-Output "SYNTHETIC_READY_ATTEMPTS=$attempt ELAPSED_MS=$($clock.ElapsedMilliseconds) LAST_CATEGORY=$lastCategory"
 if(!$ready){throw 'Synthetic readiness deadline.'}
 Write-Output 'SQL2022_NUMERIC_SELECT1_OK'
 Stage 'SYNTHETIC_PRINCIPAL'
 Guard 5242880
 Assert-ReadinessIsolation

 if($run -cnotmatch '\A[0-9a-f]{32}\z'){throw 'GUID guard.'}
 $ownerPassword='Rac!'+[guid]::NewGuid().ToString('N')+'a9'
 $runtimePassword='Rac!'+[guid]::NewGuid().ToString('N')+'b9'
 $sql=$sql.Replace('__GUID__',$run).Replace('__OWNER_PASSWORD__',$ownerPassword).Replace('__RUNTIME_PASSWORD__',$runtimePassword)
 if($sql -match '__[A-Z_]+__'){throw 'Fixture template drift.'}
 $sqlEncoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($sql))
 $cmd='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; printf %s '+$sqlEncoded+' | base64 -d | /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -V 11 -r 1 -h -1 -W -l 15 -t 90 -d master'
 $result=Invoke-CopyShell $containerId $cmd -AllowFailure -TimeoutSeconds 120
 $receiptResult=Get-PrincipalReceiptResult $result.Code $result.Lines
 foreach($receipt in $receiptResult.Receipts){Write-Output $receipt}
 if(!$receiptResult.Success){Write-Output "SQL_EXIT=$($result.Code) SQL_NUMBERS=$($receiptResult.Numbers -join ',')";throw 'Synthetic principal probe failed or receipt drift.'}
 $success=$true
}catch{
 $success=$false
 Write-Output "SYNTHETIC_FAILED stage=$script:stage type=$($_.Exception.GetType().Name)"
}finally{
 Stage 'CLEANUP'
 $failures=[Collections.Generic.List[string]]::new()
 if($containerId){
  try{
   Assert-ReadinessOwned
   Invoke-CopyDocker @('rm','-f',$containerId)|Out-Null
   if((Invoke-CopyDocker @('container','inspect',$containerId) -AllowFailure).Code -eq 0){throw 'Owned container still exists.'}
  }catch{$failures.Add('container')}
 }
 try{
  if((DockerText @('ps','-a','--filter',"label=$label",'--format','{{.ID}}')).Trim()){throw 'Owned label residue.'}
  if((DockerText @('volume','ls','--filter',"label=$label",'--format','{{.Name}}')).Trim()){throw 'Unexpected labeled volume.'}
  if($operationalBefore){if((Original-Snapshot) -cne $operationalBefore){throw 'Original service drift.'};$originalVerified=$true}
 }catch{$failures.Add('verification')}
 $cleanup=$failures.Count -eq 0
 Write-Output "SYNTHETIC_END run=$run success=$success cleanup=$cleanup originalIdsAndHealthUnchanged=$originalVerified cleanupBlocks=$($failures -join ',')"
}
exit (Get-PrincipalExitCode $success $cleanup)
