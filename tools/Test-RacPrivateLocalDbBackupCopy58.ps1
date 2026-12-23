#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Execute,[string]$CliSha256='')
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$source='C:\Users\Carlos Eduardo\source\repos\RAC\backups\RAC-RAC_Isolated-20261223-020002-da112b7a2d104a78857a6b8b8274fd64.bak.enc'
$sourceSha='66211AA28D1E3108FCB09022828149ADAB533F5189D6592ABE15058B9657DAC6'
$cryptoSha='F6ECC95F30C9BBE9D730A96E66EDB6814D530E90E1F162763DCF629B86B3BDC2'
$root=Split-Path -Parent $PSScriptRoot
if(!$Execute){
 [pscustomobject]@{Mode='PLAN_ONLY';Target=58;ForwardMigrations=9;BackupSha=$sourceSha;Engine='Private LocalDB17 GUID';DefaultLocalDB=$false;OperationalSql=$false}
 return
}
if($env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or (Split-Path -Leaf $root) -cne 'Stage02-ForwardBackupCopy58' -or $CliSha256 -cnotmatch '\A[A-F0-9]{64}\z'){throw 'Approved checkout/host/CLI pin required.'}
$run=[guid]::NewGuid().ToString('N');$instance="RAC_Copy58_$run";$db="RAC_UpgradeCopy_$run"
$privateDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-PrivateLocalCopy-$run"
$instanceDir=Join-Path $env:LOCALAPPDATA "Microsoft\Microsoft SQL Server Local DB\Instances\$instance"
$currentIdentity=[Security.Principal.WindowsIdentity]::GetCurrent();$currentSid=$currentIdentity.User
$allowedSids=@(@($currentSid.Value,'S-1-5-18','S-1-5-32-544')|Select-Object -Unique)
$script:stage='PREFLIGHT';$dirMade=$false;$instanceMade=$false;$success=$false;$cleanup=$false
$beforeInstances=$null;$operationalBefore=$null;$backupVerified=$false;$originalVerified=$false
$localTool=(Get-Command SqlLocalDB.exe -ErrorAction Stop).Source
$cli=Join-Path $root 'tools\RAC.RuntimeUpgradePlan\bin\Release\net10.0\RAC.RuntimeUpgradePlan.dll'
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
function Assert-PrivateFile([string]$Path){
 $f=Assert-Regular $Path
 if($f.Directory.FullName -cne $privateDir){throw 'Temp file outside owned directory.'}
 $acl=Get-Acl -LiteralPath $Path
 $access=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne $currentSid.Value -or $access.Count -eq 0 -or @($access|Where-Object{$_.IdentityReference.Value -notin $allowedSids -or $_.AccessControlType -ne 'Allow'}).Count -ne 0){throw 'Temp file ACL drift.'}
 return $f
}

function Invoke-PrivateLocalTool([string[]]$Arguments,[switch]$AllowFailure){
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{$output=@(& $localTool @Arguments 2>&1|ForEach-Object{[string]$_});$code=$LASTEXITCODE}
 finally{$ErrorActionPreference=$prior}
 if(!$AllowFailure -and $code -ne 0){throw "Private LocalDB management failed at $script:stage."}
 [pscustomobject]@{Code=$code;Lines=$output}
}
function Get-PrivateInstances{
 $items=@((Invoke-PrivateLocalTool @('info')).Lines|ForEach-Object{$_.Trim()}|Where-Object{$_})
 if($items.Count -gt 32 -or @($items|Select-Object -Unique).Count -ne $items.Count){throw 'LocalDB instance metadata guard.'}
 return $items
}
function Assert-OwnedInstance {
 if(!$instanceMade -or $instance -cnotmatch '\ARAC_Copy58_[0-9a-f]{32}\z' -or $instance -cne "RAC_Copy58_$run" -or $instance -cin $beforeInstances){throw 'LocalDB ownership guard.'}
 if($instance -cnotin @(Get-PrivateInstances)){throw 'Owned LocalDB missing.'}
 $values=@((Invoke-PrivateLocalTool @('info',$instance)).Lines|ForEach-Object{if($_.Contains(':')){($_.Split(':',2)[1]).Trim()}})
 # SqlLocalDB info lists Name, Version, Shared name, Owner before other metadata.
 # Values remain in memory; no identity, pipe or command output is printed.
 if($values.Count -lt 4 -or ($values[0] -cne $instance -and $values[0] -cne ('"'+$instance+'"')) -or $values[1] -notmatch '^17\.0\.4025\.3$' -or $values[2] -ne '' -or $values[3] -ine $currentIdentity.Name){throw 'LocalDB private name/version/owner guard.'}
}
function Get-PrivateInstanceAcl([IO.FileSystemInfo]$Entry){
 $sections=[Security.AccessControl.AccessControlSections]::Access -bor [Security.AccessControl.AccessControlSections]::Owner
 if($Entry -is [IO.DirectoryInfo]){return [IO.Directory]::GetAccessControl($Entry.FullName,$sections)}
 if($Entry -is [IO.FileInfo]){return [IO.File]::GetAccessControl($Entry.FullName,$sections)}
 throw 'Unexpected ACL entry.'
}
function Assert-InstanceTree {
 $d=Get-Item -LiteralPath $instanceDir
 if(!$d.PSIsContainer -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($d.Parent.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Instance directory guard.'}
 $pending=[Collections.Generic.Queue[IO.DirectoryInfo]]::new();$pending.Enqueue($d);$count=0
 while($pending.Count){
  $dir=$pending.Dequeue()
  foreach($entry in @($dir)+@(Get-ChildItem -LiteralPath $dir.FullName -Force)){
   if(++$count -gt 160 -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Private instance file identity guard.'}
   $acl=Get-PrivateInstanceAcl $entry
   $owner=$acl.GetOwner([Security.Principal.SecurityIdentifier]).Value
   $rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
   if($owner -notin $allowedSids -or $rules.Count -eq 0 -or @($rules|Where-Object{$_.IdentityReference.Value -notin $allowedSids -or $_.AccessControlType -ne 'Allow'}).Count -ne 0){throw 'Private instance ACL grant guard.'}
   if($entry.FullName -ceq $instanceDir -and (!$acl.AreAccessRulesProtected -or $owner -ne $currentSid.Value)){throw 'Private instance root ACL guard.'}
   if($entry -is [IO.DirectoryInfo] -and $entry.FullName -cne $dir.FullName){$pending.Enqueue($entry)}
  }
 }
}
function Protect-InstanceDirectory{
 Assert-OwnedInstance
 $d=Get-Item -LiteralPath $instanceDir
 if(!$d.PSIsContainer -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($d.Parent.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Instance directory guard.'}
 $existing=Get-PrivateInstanceAcl $d
 if($existing.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne $currentSid.Value){throw 'Private instance owner is not current user.'}
 $rules=@($existing.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 $currentFull=@($rules|Where-Object{$_.IdentityReference.Value -eq $currentSid.Value -and $_.AccessControlType -eq 'Allow' -and ($_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::FullControl) -eq [Security.AccessControl.FileSystemRights]::FullControl})
 if($existing.AreAccessRulesProtected -and $currentFull.Count -gt 0 -and @($rules|Where-Object{$_.IdentityReference.Value -notin $allowedSids -or $_.AccessControlType -ne 'Allow'}).Count -eq 0){
  Assert-InstanceTree
  return
 }
 # Existing owner is already the current SID. Read and modify ACCESS only; do
 # not set owner, group, SACL or request a Windows privilege/elevation.
 $dacl=[IO.Directory]::GetAccessControl($instanceDir,[Security.AccessControl.AccessControlSections]::Access)
 $dacl.SetAccessRuleProtection($true,$false)
 foreach($rule in @($dacl.GetAccessRules($true,$false,[Security.Principal.SecurityIdentifier]))){$dacl.RemoveAccessRuleSpecific($rule)}
 foreach($sid in $allowedSids){
  $rule=[Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new($sid),
   [Security.AccessControl.FileSystemRights]::FullControl,
   ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit),
   [Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow)
  $dacl.AddAccessRule($rule)
 }
 [IO.Directory]::SetAccessControl($instanceDir,$dacl)
 Assert-InstanceTree
}
try{
 Stage 'PREFLIGHT_RESOURCES';Guard
 Stage 'PREFLIGHT_SOURCE';Assert-Source
 $key=Assert-Regular (Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto\aes-hmac-key.dpapi')
 $crypto=Assert-Regular (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1')
 if((Get-FileHash -LiteralPath $crypto.FullName).Hash -ne $cryptoSha -or (Get-FileHash -LiteralPath (Assert-Regular $cli).FullName).Hash -ne $CliSha256){throw 'Reviewed module/CLI pin drift.'}
 $versions=(Invoke-PrivateLocalTool @('versions')).Lines -join [Environment]::NewLine
 if($versions -notmatch '17\.0\.4025\.3'){throw 'LocalDB17 pinned version unavailable.'}
 $beforeInstances=@(Get-PrivateInstances)
 if($instance -cin $beforeInstances -or (Test-Path -LiteralPath $instanceDir) -or (Test-Path -LiteralPath $privateDir)){throw 'Private GUID collision.'}
 if((DockerText @('context','inspect','desktop-linux','--format','{{.Endpoints.docker.Host}}')).Trim() -cne 'npipe:////./pipe/dockerDesktopLinuxEngine'){throw 'Original snapshot context guard.'}
 $operationalBefore=Original-Snapshot
 Stage 'PRIVATE_INSTANCE_CREATE'
 Invoke-PrivateLocalTool @('create',$instance,'17.0')|Out-Null
 $instanceMade=$true;Stage 'PRIVATE_INSTANCE_OWNER';Assert-OwnedInstance
 if(Test-Path -LiteralPath $instanceDir){Stage 'PRIVATE_INSTANCE_ACL_BEFORE_START';Protect-InstanceDirectory}
 Stage 'PRIVATE_INSTANCE_START'
 Invoke-PrivateLocalTool @('start',$instance)|Out-Null
 Assert-OwnedInstance
 Stage 'PRIVATE_INSTANCE_ACL_AFTER_START'
 Protect-InstanceDirectory
 # Verify the private named instance, blank user DBs and all system file paths
 # with the proved Microsoft.Data.SqlClient transport BEFORE any real backup copy.
 Stage 'PRIVATE_INSTANCE_PREFLIGHT'
 if((Get-FileHash -LiteralPath $cli).Hash -ne $CliSha256){throw 'CLI pin drift.'}
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{
  Push-Location $root
  try{$preflight=@(& dotnet $cli --verify-private-localdb-instance-58 $run --confirm-localdb-guid 2>&1|ForEach-Object{[string]$_});$code=$LASTEXITCODE}
  finally{Pop-Location}
 }finally{$ErrorActionPreference=$prior}
 foreach($line in $preflight){
  if($line -cmatch '\APRIVATE_COPY_INSTANCE_SQL_ERROR number=\d+\z' -or $line -cmatch '\APRIVATE_COPY_INSTANCE_FAILED type=[A-Za-z0-9_]+\z'){Write-Output $line}
 }
 if($code -ne 0 -or @($preflight|Where-Object{$_ -ceq 'PRIVATE_COPY_INSTANCE_PREFLIGHT_OK'}).Count -ne 1){throw 'Private LocalDB preflight receipt mismatch.'}
 Write-Output 'PRIVATE_COPY_INSTANCE_PREFLIGHT_OK'
 Stage 'PRE_COPY_RESOURCES';Guard 5242880
 Assert-OwnedInstance;Assert-InstanceTree
 Stage 'PROTECTED_COPY'
 New-PrivateDir
 $encrypted=Join-Path $privateDir 'copy.bak.enc';$plain=Join-Path $privateDir 'copy.bak'
 [IO.File]::Copy($source,$encrypted,$false)
 $null=Assert-PrivateFile $encrypted
 if((Get-FileHash -LiteralPath $encrypted).Hash -ne $sourceSha){throw 'Encrypted copy mismatch.'}
 Assert-Source
 Import-Module $crypto.FullName -Force
 $lease=[IO.File]::Open($key.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
 try{$plainSha=Test-RacBackupEncryptedFile -Path $encrypted -OriginalSha256 '' -RestoreDestination $plain}
 finally{$lease.Dispose()}
 $null=Assert-PrivateFile $plain
 if($plainSha -cnotmatch '\A[A-F0-9]{64}\z' -or (Get-FileHash -LiteralPath $plain).Hash -ne $plainSha){throw 'Plain copy mismatch.'}
 [IO.File]::WriteAllText((Join-Path $privateDir 'plain.sha256'),$plainSha,[Text.UTF8Encoding]::new($false))
 $null=Assert-PrivateFile (Join-Path $privateDir 'plain.sha256')
 Stage 'PRIVATE_COPY_CLI'
 Assert-OwnedInstance;Assert-InstanceTree;Assert-PrivateDir
 if((Get-FileHash -LiteralPath $cli).Hash -ne $CliSha256){throw 'CLI changed before execution.'}
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{
  Push-Location $root
  try{$output=@(& dotnet $cli --verify-private-localdb-backup-58 $run --confirm-localdb-guid 2>&1|ForEach-Object{[string]$_});$code=$LASTEXITCODE}
  finally{Pop-Location}
 }finally{$ErrorActionPreference=$prior}
 # Only exact known receipt strings and safe structured code/phase lines may leave this runner.
 $safe=@($output|Where-Object{$_ -cmatch '\APRIVATE_COPY_(?:HEADER_FILELIST_CHECKSUM_OK|BASELINE_49_DBCC_PROFILE_REJECTED_OK|ROLLBACK_49_COUNTS_ACL_OK|COMMIT_58_PROFILE_COUNTS_DBCC_OK)\z'})
 foreach($line in $output){if($line -cmatch '\APRIVATE_COPY_SQL_ERROR stage=[A-Za-z0-9_]+ number=\d+ line=\d+\z' -or $line -cmatch '\APRIVATE_COPY_FAILED stage=[A-Za-z0-9_]+ type=[A-Za-z0-9_]+\z' -or $line -cmatch ('\APRIVATE_COPY_DB_END run='+$run+' success=(True|False) cleanup=(True|False)\z')){Write-Output $line}}
 if($code -ne 0){throw 'Private copy CLI failed.'}
 $expected=@('PRIVATE_COPY_HEADER_FILELIST_CHECKSUM_OK','PRIVATE_COPY_BASELINE_49_DBCC_PROFILE_REJECTED_OK','PRIVATE_COPY_ROLLBACK_49_COUNTS_ACL_OK','PRIVATE_COPY_COMMIT_58_PROFILE_COUNTS_DBCC_OK')
 if(($safe -join '|') -cne ($expected -join '|') -or @($output|Where-Object{$_ -ceq "PRIVATE_COPY_DB_END run=$run success=True cleanup=True"}).Count -ne 1){throw 'Private copy CLI receipt mismatch.'}
 $safe|Write-Output
 $success=$true
}catch{
 Write-Output "LOCAL_COPY_FAILED stage=$script:stage type=$($_.Exception.GetType().Name)"
 if($_.Exception -is [Security.AccessControl.PrivilegeNotHeldException]){
  $privilege=$_.Exception.PrivilegeName
  if($privilege -cnotin @('SeSecurityPrivilege','SeRestorePrivilege','SeTakeOwnershipPrivilege','SeBackupPrivilege')){$privilege='OTHER_PRIVILEGE'}
  Write-Output "LOCAL_COPY_PRIVILEGE=$privilege"
 }
}finally{
 Stage 'CLEANUP'
 $failures=[Collections.Generic.List[string]]::new()
 if($instanceMade){
  try{
   Assert-OwnedInstance
   Invoke-PrivateLocalTool @('stop',$instance)|Out-Null
   Assert-OwnedInstance
   Invoke-PrivateLocalTool @('delete',$instance)|Out-Null
   if($instance -cin @(Get-PrivateInstances)){throw 'Owned LocalDB still listed.'}
   if(Test-Path -LiteralPath $instanceDir){
    Assert-InstanceTree
    [IO.Directory]::Delete($instanceDir,$true)
   }
   if(Test-Path -LiteralPath $instanceDir){throw 'Owned instance directory residue.'}
  }catch{$failures.Add('instance')}
 }
 # If instance cleanup is not proved, retain ACL-protected data for controlled cleanup.
 if($dirMade -and $failures.Count -eq 0){
  try{
   Assert-PrivateDir
   $marker=Join-Path $privateDir 'owner.marker';$null=Assert-PrivateFile $marker
   if([IO.File]::ReadAllText($marker) -cne $run){throw 'Private marker mismatch.'}
   foreach($f in @(Get-ChildItem -LiteralPath $privateDir -Force)){
    if($f.Name -eq 'owner.marker'){continue}
    if($f.Name -cnotin @('copy.bak.enc','copy.bak','plain.sha256',"$db.mdf","$db.ldf") -and $f.Name -cnotmatch '\Acopy\.bak\.enc\.verify\.[0-9a-f]{32}\.tmp\z'){throw 'Unexpected private temp member.'}
    $null=Assert-PrivateFile $f.FullName
    Remove-Item -LiteralPath $f.FullName -Force
   }
   Remove-Item -LiteralPath $marker -Force
   [IO.Directory]::Delete($privateDir,$false)
  }catch{$failures.Add('private-temp')}
 }
 try{
  if($null -ne $beforeInstances -and ((@(Get-PrivateInstances)|Sort-Object) -join '|') -cne (($beforeInstances|Sort-Object) -join '|')){throw 'Existing LocalDB instance list drift.'}
  if((Test-Path -LiteralPath $instanceDir) -or (Test-Path -LiteralPath $privateDir)){throw 'Owned resource residue.'}
  Assert-Source;$backupVerified=$true
  if($operationalBefore){if((Original-Snapshot) -cne $operationalBefore){throw 'Original project drift.'};$originalVerified=$true}
 }catch{$failures.Add('verification')}
 $cleanup=$failures.Count -eq 0
 Write-Output "LOCAL_COPY_END run=$run success=$success cleanup=$cleanup originalBackupUnchanged=$backupVerified originalIdsAndHealthUnchanged=$originalVerified cleanupBlocks=$($failures -join ',')"
}
if(!$success -or !$cleanup){exit 3}
