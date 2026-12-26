#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Execute,[switch]$ConfirmSyntheticFixture)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$source='C:\Users\Carlos Eduardo\source\repos\RAC\backups\RAC-RAC_Isolated-20261223-020002-da112b7a2d104a78857a6b8b8274fd64.bak.enc'
$sourceSha='66211AA28D1E3108FCB09022828149ADAB533F5189D6592ABE15058B9657DAC6'
$forwardSha='87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23'
$image='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'
$cryptoSha='F6ECC95F30C9BBE9D730A96E66EDB6814D530E90E1F162763DCF629B86B3BDC2'
$root=Split-Path -Parent $PSScriptRoot
$artifact=Join-Path (Split-Path -Parent $root) "stage02-forward-49-to-62-$forwardSha.sql"
if(!$Execute){
 [pscustomobject]@{Mode='PLAN_ONLY';Target=62;ForwardMigrations=13;BackupSha=$sourceSha;ForwardSha=$forwardSha;Image=$image;Network='none';PublishedPorts=0;OperationalSql=$false}
 return
}
if($PSVersionTable.PSEdition -cne 'Core' -or $PSVersionTable.PSVersion.Major -lt 7 -or !$ConfirmSyntheticFixture -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or (Split-Path -Leaf $root) -cne 'Stage02-OperationalSql62'){throw 'Unexpected approved checkout/host.'}
if([IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne 'C:\Users\Carlos Eduardo\AppData\Local'){throw 'Physical local appdata required before fixture resources.'}
$run=[guid]::NewGuid().ToString('N')
$db="RAC_Isolated";$restoreCopy="RAC_UpgradeCopy_$run";$name="rac-operational-sql-fixture-$run";$volume="rac-operational-fixture-data-$run"
$labelKey='rac.operational.synthetic.run';$label="$labelKey=$run"
$privateDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-OperationalFixture-$run"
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
# No resource creation in this window. Recheck the unchanged three-sample
# guard in full after a transient refusal; never accept partial samples.
function Wait-FixtureResourceWindow([ValidateRange(1,90)][int]$TimeoutSeconds=90){
 $clock=[Diagnostics.Stopwatch]::StartNew()
 while($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds){
  try{
   $proof=@(Guard)
   if($proof.Count -ne 1 -or $proof[0] -cne 'RESOURCE_WINDOW_OK'){throw 'Unexpected resource proof.'}
   if($clock.Elapsed.TotalSeconds -ge $TimeoutSeconds){throw 'Stable resource window timed out.'}
   Write-Output $proof[0];return
  }catch{
   $reason=switch -CaseSensitive ($_.Exception.Message){
    'Resource guard.'{'CAPACITY_OR_ACTION';break}
    'Worker set changed.'{'WORKER_SET_CHANGED';break}
    'Worker identity changed.'{'WORKER_IDENTITY_CHANGED';break}
    'Worker not idle.'{'WORKER_NOT_IDLE';break}
    default{throw}
   }
   Write-Host "RESOURCE_WINDOW_RESET=$reason"
  }
  $remaining=[int][Math]::Floor(($TimeoutSeconds-$clock.Elapsed.TotalSeconds)*1000)
  if($remaining -gt 0){Start-Sleep -Milliseconds ([Math]::Min(5000,$remaining))}
 }
 throw 'Stable resource window timed out.'
}
function Invoke-CopyDocker([string[]]$Arguments,[switch]$AllowFailure){
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{$output=@(& docker --context desktop-linux @Arguments 2>&1|ForEach-Object{[string]$_});$code=$LASTEXITCODE}finally{$ErrorActionPreference=$prior}
 if(!$AllowFailure -and $code -ne 0){throw "Docker command failed at $script:stage (exit $code)."}
 [pscustomobject]@{Code=$code;Lines=$output}
}
function DockerText([string[]]$Arguments){(Invoke-CopyDocker $Arguments).Lines -join [Environment]::NewLine}
function Invoke-CopyShell([string]$Container,[string]$Command,[switch]$Bash,[switch]$AllowFailure,[ValidateRange(1,300)][int]$TimeoutSeconds=210){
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
 [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($privateDir),$acl)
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
 if($containerId -ceq 'd1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07' -or $containerId -cnotmatch '\A[0-9a-f]{64}\z'){throw 'Container ID missing.'}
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
  $identity=(DockerText @('container','inspect','--format','{{.Id}} {{.Name}} {{.Image}}',$id)).Trim()
  $stateMeta=(DockerText @('container','inspect','--format','{{.State.StartedAt}} {{.State.Running}}',$id)).Trim()
  $stateJson=(DockerText @('container','inspect','--format','{{json .State}}',$id))|ConvertFrom-Json -DateKind String
  $status=if($stateJson.PSObject.Properties.Name -contains 'Health'){$stateJson.Health.Status}else{'none'}
  $state="$identity $stateMeta $status"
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
 if($File -notin @('restore.sql','principal.sql','upgrade.sql','rollback.sql','identity.sql','digest.sql','copydigest.sql','backup.sql','verifyrestore.sql','checkdb.sql')){throw 'SQL file guard.'}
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
 if($File -notin @('restore.sql','principal.sql','upgrade.sql','rollback.sql','identity.sql','digest.sql','copydigest.sql','backup.sql','verifyrestore.sql','checkdb.sql')){throw 'SQL file guard.'}
 $cmd='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -V 11 -r 1 -h -1 -W -l 15 -t 180 -d '+$Database+' -i /tmp/'+$File
 $result=Invoke-CopyShell $containerId $cmd -AllowFailure
 $safe=@($result.Lines|ForEach-Object{$_.Trim()}|Where-Object{$_ -cmatch '\ARAC_COPY_[A-Z0-9_]+\z'})
 $numbers=@($result.Lines|ForEach-Object{if($_ -match '\bMsg\s+([0-9]+),'){$Matches[1]}}|Select-Object -Unique)
 if($result.Code -ne 0 -or $numbers.Count -ne 0 -or ($result.Lines -join ' ') -match '(?i)timeout|timed out|SQL Server Error'){
  Write-Output "SQL_EXIT=$($result.Code) SQL_NUMBERS=$($numbers -join ',')"
  throw 'SQL copy batch failed.'
 }
 if(($safe -join '|') -cne ($Expected -join '|')){throw 'SQL ordered receipt mismatch.'}
 $safe|Write-Output
}
# Synthetic-only. Never execute against a live container.
function Invoke-FixtureCrypto([string]$Mode,[string]$ExpectedSha){
 Assert-PrivateDir
 $helper=Assert-Regular (Join-Path $PSScriptRoot 'RacOperationalFixtureCrypto.ps1')
 if((Get-FileHash -LiteralPath $helper.FullName).Hash -cne '5CD2E2218077ED4CF14568C0F4D86A3056815F442DB32B2B1A417978384BEE5B'){throw 'Crypto helper pin mismatch.'}
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{$result=@(& powershell.exe -NoProfile -NonInteractive -File $helper.FullName -Mode $Mode -RunId $run -ExpectedSha $ExpectedSha 2>&1);$rc=$LASTEXITCODE}
 finally{$ErrorActionPreference=$prior}
 if($rc -ne 0 -or $result.Count -ne 1 -or ([string]$result[0]) -cnotmatch '\AFIXTURE_CRYPTO_OK\|([A-F0-9]{64})\z'){
  $text=($result|ForEach-Object{[string]$_}) -join ' ';$category='UNCLASSIFIED'
  if($text -match 'Read-only key directory ACL refused'){$category='KEY_DIRECTORY_ACL'}
  elseif($text -match 'Read-only key file ACL refused'){$category='KEY_FILE_ACL'}
  elseif($text -match 'Read-only key (path|lease) refused'){$category='KEY_PATH_OR_LEASE'}
  elseif($text -match 'Fixture marker refused|Adapter fixture ACL refused|Crypto directory ACL refused|fixture input refused'){$category='FIXTURE_ACL_OR_MARKER'}
  elseif($text -match 'cipher source pin refused|adapter pin refused|helper pin refused'){$category='PIN_MISMATCH'}
  elseif($text -match 'HMAC mismatch|SHA256 mismatch|decrypt proof refused|ciphertext|encrypted backup length'){$category='AUTHENTICATION_OR_FORMAT'}
  elseif($text -match 'Unprotect|CryptographicException'){$category='DPAPI'}
  Write-Host "CRYPTO_HELPER_MODE=$Mode EXIT=$rc CATEGORY=$category"
  throw 'Private crypto subprocess proof refused.'
 }
 return $Matches[1]
}
function Read-FixtureSql([string]$Database,[string]$File){
 Assert-Container
 if($Database -cnotin @($db,$restoreCopy) -or $File -cnotin @('identity.sql','digest.sql','copydigest.sql')){throw 'Fixture read scope.'}
 $cmd='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -V 11 -r 1 -h -1 -W -s "|" -l 15 -t 120 -d '+$Database+' -i /tmp/'+$File
 $result=Invoke-CopyShell $containerId $cmd -AllowFailure
 $nums=@($result.Lines|ForEach-Object{if($_ -match '\bMsg\s+([0-9]+),'){$Matches[1]}}|Select-Object -Unique)
 if($result.Code -ne 0 -or $nums.Count -or ($result.Lines -join ' ') -match '(?i)timeout|timed out|Msg\s+\d+[, ]|SQL Server Error'){
  Write-Host "FIXTURE_READ_FILE=$File SQL_EXIT=$($result.Code) SQL_NUMBERS=$($nums -join ',')"
  throw 'Fixture read failed.'
 }
 @($result.Lines|ForEach-Object{$_.Trim()}|Where-Object{$_})
}
function Parse-Digests([string[]]$Lines){
 $dict=@{}
 foreach($line in $Lines){
  if($line -cnotmatch '\A(ACL_SHA|EXTERNAL_ACL_SHA|MEMBERSHIP_SHA|ORDER_STATE_SHA|ROWS_SHA|SCHEMA_SHA)\|([A-F0-9]{64})\z'){throw 'Unexpected fixture digest output.'}
  if($dict.ContainsKey($Matches[1])){throw 'Duplicate fixture digest.'}
  $dict[$Matches[1]]=$Matches[2]
 }
 if($dict.Count -ne 6){throw 'Incomplete fixture digest.'}
 $dict
}
function Invoke-FixtureStageScript([string]$File,[string[]]$Expected){
 Assert-Container
 if($File -cnotin @('rollback.sql','upgrade.sql')){throw 'Fixture stage file.'}
 $cmd='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -b -V 11 -r 1 -h -1 -W -l 15 -t 120 -d RAC_Isolated -i /tmp/'+$File
 $result=Invoke-CopyShell $containerId $cmd -AllowFailure -TimeoutSeconds 300
 $safe=@($result.Lines|ForEach-Object{$_.Trim()}|Where-Object{$_ -cmatch '\ARAC_OPERATIONAL_[A-Z0-9_]+\z'})
 $numbers=@($result.Lines|ForEach-Object{if($_ -match '\bMsg\s+([0-9]+),'){$Matches[1]}}|Select-Object -Unique)
 if($result.Code -ne 0 -or $numbers.Count -or ($result.Lines -join ' ') -match '(?i)timeout|timed out|SQL Server Error' -or ($safe -join '|') -cne ($Expected -join '|')){
  $last=if($safe.Count){$safe[-1]}else{'NONE'}
  Write-Output "FIXTURE_STAGE_EXIT=$($result.Code) NUMBERS=$($numbers -join ',') LAST_MARKER=$last RECEIPTS=$($safe.Count)"
  throw 'Fixture stage failed closed.'
 }
 $safe|Write-Output
}

try{
 Stage 'PREFLIGHT_RESOURCES'
 Wait-FixtureResourceWindow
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
 Import-Module (Join-Path $PSScriptRoot 'RacOperationalSql62Plan.psm1') -Force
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
 Stage 'PROTECTED_COPY_ACL'
 New-PrivateDir
 $encrypted=Join-Path $privateDir 'copy.bak.enc';$plain=Join-Path $privateDir 'copy.bak'
 [IO.File]::Copy($source,$encrypted,$false)
 $null=Assert-PrivateFile $encrypted
 if((Get-FileHash -LiteralPath $encrypted).Hash -ne $sourceSha){throw 'Encrypted copy mismatch.'}
 Assert-Source
 Stage 'PROTECTED_COPY_DECRYPT'
 $plainSha=Invoke-FixtureCrypto 'SourceDecrypt' $sourceSha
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
 Stage 'RESTORE_PRIVATE_SOURCE'
 $restore=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'master' OR DB_ID(N'RAC_Isolated') IS NOT NULL OR EXISTS(SELECT 1 FROM sys.databases WHERE database_id>4) THROW 52100,'Fresh fixture server required',1;
RESTORE VERIFYONLY FROM DISK=N'$remote' WITH CHECKSUM;
RESTORE DATABASE [RAC_Isolated] FROM DISK=N'$remote' WITH CHECKSUM,
 MOVE N'RAC_Isolated' TO N'/var/opt/mssql/data/RAC_Isolated.mdf',
 MOVE N'RAC_Isolated_log' TO N'/var/opt/mssql/data/RAC_Isolated.ldf';
IF DB_ID(N'RAC_Isolated') IS NULL OR (SELECT COUNT(*) FROM sys.databases WHERE database_id>4)<>1 THROW 52100,'Fixture source identity',1;
PRINT 'RAC_COPY_RESTORED_CHECKSUM_OK';
DBCC CHECKDB ([RAC_Isolated]) WITH NO_INFOMSGS, ALL_ERRORMSGS;
PRINT 'RAC_COPY_BASELINE_DBCC_OK';
"@
 Write-Sql 'restore.sql' $restore
 Invoke-Sql 'master' 'restore.sql' @('RAC_COPY_RESTORED_CHECKSUM_OK','RAC_COPY_BASELINE_DBCC_OK')
 Invoke-CopyDocker @('exec','-u','0',$containerId,'rm','--',$remote)|Out-Null
 Stage 'SYNTHETIC_LOGIN_AND_BROKER'
 $principal=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'master' OR DB_ID(N'RAC_Isolated')<=4 OR (SELECT COUNT(*) FROM sys.databases WHERE database_id>4)<>1
 OR EXISTS(SELECT 1 FROM sys.server_principals WHERE name=N'rac_api_runtime')
 OR EXISTS(SELECT 1 FROM sys.dm_exec_sessions WHERE is_user_process=1 AND database_id=DB_ID(N'RAC_Isolated')) THROW 52101,'Fixture principal guard',1;
DECLARE @sid varbinary(85);
SELECT @sid=sid FROM [RAC_Isolated].sys.database_principals WHERE name=N'rac_api_runtime' AND type='S' AND authentication_type_desc='INSTANCE';
IF @sid IS NULL OR DATALENGTH(@sid)<>16 OR EXISTS(SELECT 1 FROM sys.server_principals WHERE sid=@sid) THROW 52101,'Fixture orphan SID absent',1;
DECLARE @pw nvarchar(80)=N'Rac!'+CONVERT(varchar(64),CRYPT_GEN_RANDOM(32),2)+N'a9';
DECLARE @create nvarchar(max)=N'CREATE LOGIN [rac_api_runtime] WITH PASSWORD='+QUOTENAME(@pw,'''')+N',CHECK_POLICY=ON,SID='+CONVERT(varchar(170),@sid,1);
EXEC sys.sp_executesql @create;
SET @pw=NULL;SET @create=NULL;
ALTER DATABASE [RAC_Isolated] SET ENABLE_BROKER WITH NO_WAIT;
PRINT 'RAC_COPY_RUNTIME_ORPHAN_MAPPED_OK';
"@
 Write-Sql 'principal.sql' $principal
 Invoke-Sql 'master' 'principal.sql' @('RAC_COPY_RUNTIME_ORPHAN_MAPPED_OK')
 Stage 'FIXTURE_IDENTITY_READ'
 $identity=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'RAC_Isolated' OR DB_ID()<=4 OR NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND user_access_desc='MULTI_USER' AND is_broker_enabled=1 AND is_auto_update_stats_async_on=0) THROW 52102,'Fixture baseline identity',1;
IF EXISTS(SELECT 1 FROM sys.dm_exec_sessions WHERE session_id<>@@SPID AND is_user_process=1 AND database_id=DB_ID()) THROW 52112,'Fixture competing sessions',1;
IF EXISTS(SELECT 1 FROM sys.service_queues WHERE is_ms_shipped=0) OR EXISTS(SELECT 1 FROM sys.conversation_endpoints) OR EXISTS(SELECT 1 FROM sys.transmission_queue) THROW 52113,'Fixture broker not empty',1;
IF EXISTS(SELECT 1 FROM rac.PaperAccounts WHERE Running<>0 OR RiskLocked<>1) OR NOT EXISTS(SELECT 1 FROM rac.PaperAccounts) THROW 52114,'Fixture PAPER not paused and locked',1;
IF EXISTS(SELECT 1 FROM rac.TestnetExecutionStates WHERE Enabled<>0) THROW 52115,'Fixture Testnet enabled',1;
SELECT CONCAT('FIXTURE_ID|',DB_ID(),'|',LOWER(REPLACE(CONVERT(varchar(36),database_guid),'-',''))) FROM sys.database_recovery_status WHERE database_id=DB_ID();
"@
 Write-Sql 'identity.sql' $identity
 $idLines=@(Read-FixtureSql $db 'identity.sql')
 Stage 'FIXTURE_IDENTITY_PARSE'
 if($idLines.Count -ne 1 -or $idLines[0] -cnotmatch '\AFIXTURE_ID\|([0-9]+)\|([a-f0-9]{32})\z'){throw 'Fixture DB identity missing.'}
 $dbId=[int]$Matches[1];$dbGuid=$Matches[2];if($dbId -le 4){throw 'Fixture system database.'}
 $quiesced=[DateTimeOffset]::UtcNow
 Stage 'FIXTURE_DIGEST_READ'
 Write-Sql 'digest.sql' (Get-RacOperationalBaselineDigestSql62 -Database $db)
 $digestLines=@(Read-FixtureSql $db 'digest.sql')
 Stage 'FIXTURE_DIGEST_PARSE'
 $base=Parse-Digests $digestLines
 Stage 'FRESH_FIXTURE_BACKUP'
 $backStarted=[DateTimeOffset]::UtcNow
 $freshRemote="/var/opt/mssql/data/fresh-fixture-$run.bak"
 $freshBackup=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'RAC_Isolated' OR DB_ID()<>$dbId OR NOT EXISTS(SELECT 1 FROM sys.database_recovery_status WHERE database_id=DB_ID() AND LOWER(REPLACE(CONVERT(varchar(36),database_guid),'-',''))='$dbGuid')
 OR EXISTS(SELECT 1 FROM sys.dm_exec_sessions WHERE session_id<>@@SPID AND is_user_process=1 AND database_id=DB_ID()) THROW 52103,'Fresh backup target drift',1;
BACKUP DATABASE [RAC_Isolated] TO DISK=N'$freshRemote' WITH COPY_ONLY,CHECKSUM,COMPRESSION,INIT;
RESTORE VERIFYONLY FROM DISK=N'$freshRemote' WITH CHECKSUM;
PRINT 'RAC_COPY_FRESH_BACKUP_VERIFIED';
"@
 Write-Sql 'backup.sql' $freshBackup
 Invoke-Sql $db 'backup.sql' @('RAC_COPY_FRESH_BACKUP_VERIFIED')
 $backCompleted=[DateTimeOffset]::UtcNow
 Assert-Container
 $freshPlain=Join-Path $privateDir 'fresh.bak';$freshEnc=Join-Path $privateDir 'fresh.bak.enc';$freshRound=Join-Path $privateDir 'fresh.round.bak'
 Invoke-CopyDocker @('cp',('{0}:{1}' -f $containerId,$freshRemote),$freshPlain)|Out-Null
 $null=Assert-PrivateFile $freshPlain
 $freshSha=(Get-FileHash -LiteralPath $freshPlain).Hash
 $remoteSha=((DockerText @('exec',$containerId,'sha256sum',$freshRemote)).Trim() -split '\s+')[0]
 if($remoteSha -ne $freshSha){throw 'Fresh fixture backup SHA mismatch.'}
 $roundSha=Invoke-FixtureCrypto 'FreshRoundtrip' $freshSha
 $null=Assert-PrivateFile $freshEnc;$null=Assert-PrivateFile $freshRound
 if($roundSha -ne $freshSha -or (Get-FileHash -LiteralPath $freshRound).Hash -ne $freshSha){throw 'Fresh encrypted fixture round trip failed.'}
 $freshEncSha=(Get-FileHash -LiteralPath $freshEnc).Hash
 $roundRemote="/var/opt/mssql/data/fresh-round-$run.bak"
 Assert-Container
 Invoke-CopyDocker @('cp',$freshRound,('{0}:{1}' -f $containerId,$roundRemote))|Out-Null
 Invoke-CopyDocker @('exec','-u','0',$containerId,'chown','10001:0',$roundRemote)|Out-Null
 Invoke-CopyDocker @('exec','-u','0',$containerId,'chmod','600',$roundRemote)|Out-Null
 if(((DockerText @('exec',$containerId,'sha256sum',$roundRemote)).Trim() -split '\s+')[0] -ne $freshSha){throw 'Roundtrip SQL file SHA drift.'}
 Remove-Item -LiteralPath $freshPlain,$freshRound -Force
 Stage 'RESTORE_FRESH_FIXTURE_BACKUP'
 $restoreFresh=@"
SET NOCOUNT ON;
IF DB_NAME()<>N'master' OR DB_ID(N'RAC_Isolated')<>$dbId OR DB_ID(N'$restoreCopy') IS NOT NULL OR (SELECT COUNT(*) FROM sys.databases WHERE database_id>4)<>1 THROW 52104,'Fresh restore fixture guard',1;
RESTORE VERIFYONLY FROM DISK=N'$roundRemote' WITH CHECKSUM;
RESTORE DATABASE [$restoreCopy] FROM DISK=N'$roundRemote' WITH CHECKSUM,
 MOVE N'RAC_Isolated' TO N'/var/opt/mssql/data/$restoreCopy.mdf',
 MOVE N'RAC_Isolated_log' TO N'/var/opt/mssql/data/$restoreCopy.ldf';
DBCC CHECKDB ([$restoreCopy]) WITH NO_INFOMSGS, ALL_ERRORMSGS;
PRINT 'RAC_COPY_FRESH_RESTORE_DBCC_OK';
"@
 Write-Sql 'verifyrestore.sql' $restoreFresh
 Invoke-Sql 'master' 'verifyrestore.sql' @('RAC_COPY_FRESH_RESTORE_DBCC_OK')
 Invoke-CopyDocker @('exec','-u','0',$containerId,'rm','--',$freshRemote,$roundRemote)|Out-Null
 Write-Sql 'copydigest.sql' (Get-RacOperationalBaselineDigestSql62 -Database $restoreCopy)
 $backup=Parse-Digests @(Read-FixtureSql $restoreCopy 'copydigest.sql')
 foreach($k in $base.Keys){if($base[$k] -cne $backup[$k]){throw "Fixture restored digest mismatch $k"}}
 Write-Output 'RAC_FIXTURE_FRESH_BACKUP_ROUNDTRIP_AND_6_DIGESTS_OK'
 # TEST ONLY: DB/backup facts from fixture, image/config flags exercise the
 # pinned declarations. Never an operational receipt or approval.
 $testReceipt=@{
  RunId=$run;HostName='DESKTOP-MI73RHO';DockerContext='desktop-linux';Database='RAC_Isolated';DatabaseId=$dbId;DatabaseGuid=$dbGuid;SqlContainerId=$containerId
  SourceCommit='ba40a889a5400a1ec1e7a868a301bf32b898e52e';CandidateSourceCommit='97924368f34fec4be2e120e8fdaf29f4b506c0f6'
  MaintenanceAuthorized=$true;OriginalHealthy=$true;BaselineDbccPassed=$true;SqlSecurityStateVerified=$true
  ForwardSha=$forwardSha;RoleSha='251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF';ProbeSha='432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB'
  BaselineHistorySha='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB';BaselineCount=49;BaselineTableCount=65
  BaselineRowsSha=$base.ROWS_SHA;BaselineAclSha=$base.ACL_SHA;BaselineMembershipSha=$base.MEMBERSHIP_SHA;BaselineSchemaSha=$base.SCHEMA_SHA;OrderStateSha=$base.ORDER_STATE_SHA
  OriginalApiImageId='sha256:1ab07043a5b8a32ca3f9fbfcc6d68ac71be38583821fc1550b77ce7b8aa6ddc7'
  OriginalWebImageId='sha256:0e1e0095bb5a72054dd2a88bf0e9c35e0c8be76f2f816e3d3b10f2f6690c9ff1'
  CandidateApiImageId='sha256:9919cc694ddf345f1565d1352fc3db9b454224c6200045c6dabe80252a62f32b'
  CandidateWebImageId='sha256:d0e700306929bd8219f742457785a4392252121ff12c04da5d6bb48857f30199'
  CandidateImagesRehearsed=$true;RollbackImagesRetained=$true;ServiceSpecificConfigValidated=$true;DedicatedRuntimeMapped=$true;TlsDpProtectionPreserved=$true
  RealOrdersEnabled=$false;TestnetOrderEnabled=$false;PaperRunning=$false;PaperRiskLocked=$true;WritersInventoried=$true;WritersQuiesced=$true;OtherWriterSessions=0
  QuiescedUtc=$quiesced;BackupStartedUtc=$backStarted;BackupCompletedUtc=$backCompleted;BackupDatabaseGuid=$dbGuid
  BackupHistorySha='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB';BackupRowsSha=$backup.ROWS_SHA;BackupSha=$freshEncSha
  BackupCopyOnly=$true;BackupChecksum=$true;BackupVerifyOnly=$true;BackupEncrypted=$true;BackupRoundTripVerified=$true;BackupRestoreProcedureValidated=$true;BackupBaselineRestoredAndVerified=$true
 }
 Assert-Container
 if($testReceipt.SqlContainerId -cne $containerId -or $containerId -ceq 'd1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07'){throw 'Operational container prohibited.'}
 $plan=New-RacOperationalSql62Plan -Preflight $testReceipt -NowUtc ([DateTimeOffset]::UtcNow) -ForwardPath $artifact -RolePath (Join-Path $root 'deploy/sql/runtime-role.sql') -ProbePath (Join-Path $root 'src/RAC.Infrastructure/RacSqlRuntimePermissionProbe.cs') -MetadataModulePath (Join-Path $PSScriptRoot 'RacForwardBackupCopy62Sql.psm1')
 $go=[Environment]::NewLine+'GO'+[Environment]::NewLine
 $markers=@('RAC_OPERATIONAL_EXCLUSIVE_OWNER_OK','RAC_OPERATIONAL_BASELINE_49_OK')+@(1..13|ForEach-Object{'RAC_OPERATIONAL_BATCH_'+$_+'_OK'})
 Stage 'FIXTURE_ROLLBACK_49'
 $blocks=@($plan.Acquire,$plan.Baseline,$plan.Begin)+@($plan.ForwardBatches)+@($plan.Role,$plan.BeforeCommit,$plan.Rollback,$plan.VerifyRollback,$plan.Release49)
 Write-Sql 'rollback.sql' (($blocks -join $go)+$go)
 Invoke-FixtureStageScript 'rollback.sql' ($markers+@('RAC_OPERATIONAL_PRECOMMIT_62_OK','RAC_OPERATIONAL_ROLLBACK_49_OK','RAC_OPERATIONAL_ROLLBACK_49_OK','RAC_OPERATIONAL_MULTI_USER_OK'))
 Stage 'FIXTURE_COMMIT_62'
 $blocks=@($plan.Acquire,$plan.Baseline,$plan.Begin)+@($plan.ForwardBatches)+@($plan.Role,$plan.BeforeCommit,$plan.Commit,$plan.VerifyCommit,$plan.Release62)
 Write-Sql 'upgrade.sql' (($blocks -join $go)+$go)
 Invoke-FixtureStageScript 'upgrade.sql' ($markers+@('RAC_OPERATIONAL_PRECOMMIT_62_OK','RAC_OPERATIONAL_PRECOMMIT_62_OK','RAC_OPERATIONAL_COMMIT_62_OK','RAC_OPERATIONAL_POSTCOMMIT_62_OK','RAC_OPERATIONAL_POSTCOMMIT_62_OK','RAC_OPERATIONAL_MULTI_USER_OK'))
 Write-Output 'RAC_OPERATIONAL_SQL_SYNTHETIC_FIXTURE_49_TO_62_OK'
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
    if($f.Name -notin @('copy.bak.enc','copy.bak','fresh.bak','fresh.bak.enc','fresh.round.bak','restore.sql','principal.sql','upgrade.sql','rollback.sql','identity.sql','digest.sql','copydigest.sql','backup.sql','verifyrestore.sql','checkdb.sql') -and $f.Name -cnotmatch '\A(?:copy|fresh)\.bak\.enc\.(?:verify\.)?[0-9a-f]{32}\.tmp\z'){throw 'Unexpected temp member.'}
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
