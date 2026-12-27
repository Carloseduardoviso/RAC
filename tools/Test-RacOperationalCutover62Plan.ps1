#Requires -Version 7.0
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$w=Split-Path -Parent $PSScriptRoot
$p=Join-Path $PSScriptRoot 'Invoke-RacOperationalCutover62.ps1'
$h=(Get-FileHash -LiteralPath $p).Hash
$id='d1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07'
function Check([bool]$ok,[string]$name){if(!$ok){throw "FAILED $name"};"PASS $name"}
$plan=& $p
Check ($plan.Mode -ceq 'PLAN_ONLY' -and $plan.Target -ceq 'RAC_Isolated' -and $plan.TargetMigrations -eq 62 -and !$plan.RealOrders -and !$plan.Testnet) 'default inert plan'
foreach($case in @(
 @{Mode='PlanOnly';ConfirmOperationalCutover=$true},
 @{Mode='ExecuteSql';TargetSqlContainerId=('a'*64);ExpectedControllerSha=$h;RunId=('a'*32);ConfirmOperationalCutover=$true},
 @{Mode='ExecuteSql';TargetSqlContainerId=$id;ExpectedControllerSha=$h;RunId=('a'*32)},
 @{Mode='ExecuteSql';TargetSqlContainerId=$id;ExpectedControllerSha=('A'*64);RunId=('a'*32);ConfirmOperationalCutover=$true},
 @{Mode='Preflight';TargetSqlContainerId=$id;ExpectedControllerSha=$h;ConfirmOperationalCutover=$true}
)){
 $bad=$false;try{& $p @case|Out-Null}catch{$bad=$true};Check $bad 'reject invalid execution mode/pin/target before transport'
}
$s=[IO.File]::ReadAllText($p)
Check ($s.IndexOf("Stage 'GRACEFUL_QUIESCE'") -gt $s.IndexOf('OPERATIONAL_PREFLIGHT_READ_ONLY_OK')) 'preflight returns before mutation'
Check ($s -match "'stop','--time','-1'" -and $s -match 'WaitForExit\(60000\)' -and $s -notmatch '\.Kill\(') 'graceful stop bounded observer no forced kill'
Check ($s.IndexOf('LIVE_BACKUP_RESTORE_SIX_DIGESTS_OK') -lt $s.IndexOf("Stage 'EXECUTE_TRANSACTION'") -and $s.IndexOf('Live baseline changed since backup.') -lt $s.IndexOf("Stage 'EXECUTE_TRANSACTION'")) 'backup restore and live digest equality before DDL'
Check ($s.IndexOf("Save-PrivateJson 'transaction-launch.json'") -lt $s.IndexOf('$result=Invoke-CopyShell $live $shell') -and $s.IndexOf("Save-PrivateJson 'commit-result.json'") -gt $s.IndexOf('$result=Invoke-CopyShell $live $shell')) 'persistent launch and commit proof ordering'
Check ($s -match 'HOLD_WRITERS_NO_AUTOMATIC_RESTORE_OR_RESTART' -and $s -notmatch '(?i)WITH REPLACE|docker\s+compose\s+down|docker\s+system\s+prune') 'hold on failure, no overwrite or global stop'
Check ($s -match "Assert-OwnedContainer;Invoke-CopyDocker @\('rm','-f',[$]containerId\)" -and $s -notmatch "@\('rm','-f',[$]live\)") 'force cleanup only owned disposable proof'
$crypto=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Protect-RacOperationalBackup62.ps1') -Raw
Check ($crypto -match 'FileAccess\]::Read,\[IO.FileShare\]::Read' -and $crypto -notmatch '(?i)Set-Acl|FileMode\]::Create.*keyPath|ProtectedData\]::Protect\(') 'operational crypto only read key lease'
Check ($s.Contains('C:\Program Files\Docker\Docker\resources\bin\docker.exe') -and $s.Contains('4726A71DB9216B18CA4B7608DFCD49B9EF403C2F1C15E6F576D4C4A2DB2BAC1E') -and !$s.Contains('Get-Command docker -CommandType Application')) 'exact Docker executable path and digest rather than ambiguous discovery'
'OPERATIONAL_CUTOVER_PLAN_PURE_TESTS_OK'
