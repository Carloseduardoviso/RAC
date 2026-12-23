#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$runner=Join-Path $PSScriptRoot 'Test-RacSql2022Principal15517.ps1'
$fixture=Join-Path $PSScriptRoot 'RacSql15517Fixture.sql'
$t=$null;$e=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($runner,[ref]$t,[ref]$e)
if(@($e).Count -ne 0){throw 'Parser'}
$plan=& $runner
if($plan.Mode -ne 'PLAN_ONLY' -or !$plan.SyntheticOnly -or $plan.Query -cne 'SYNTHETIC_PRINCIPAL_15517' -or $plan.Network -cne 'none' -or $plan.Mounts -ne 0 -or $plan.PublishedPorts -ne 0){throw 'Plan'}
$r=[IO.File]::ReadAllText($runner);$sql=[IO.File]::ReadAllText($fixture)
$h=(Get-FileHash $fixture -Algorithm SHA256).Hash
if(!$r.Contains($h) -or $r.IndexOf("Stage 'PREFLIGHT_SYNTHETIC_SQL'") -gt $r.IndexOf("Stage 'SYNTHETIC_CREATE'")){throw 'Pin preflight'}
$readyPath=Join-Path $PSScriptRoot 'Test-RacSql2022LoopbackReadiness.ps1'
$t=$null;$e=$null;$oldAst=[Management.Automation.Language.Parser]::ParseFile($readyPath,[ref]$t,[ref]$e)
foreach($fn in @('Guard','Read-GuardSample','Assert-IdleWorkers','Invoke-CopyDocker','Invoke-CopyShell','Original-Snapshot','Get-CopyReadyCommand','Classify-CopyReadyResult','Assert-ReadinessOwned','Assert-ReadinessIsolation')){
 $a=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 $b=$oldAst.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 if(!$a -or !$b -or $a.Extent.Text -cne $b.Extent.Text){throw "Guard drift: $fn"}
}
if($r -notmatch "'--pull','never'.*'--network','none'.*'--cpus','2','--memory','3g'" -or $r -match "'--publish'|'--volume'|'--mount'" -or $r -notmatch "Guard 5242880" -or $r -notmatch '-TimeoutSeconds 120'){throw 'Runner isolation/deadline drift'}
if($r -match 'RacBackupCrypto|\.bak\.enc|Get-Content.*backups' -or $sql -match 'RAC_Isolated|rac_api_runtime|GRANT IMPERSONATE|ADD MEMBER.*sysadmin|TRUSTWORTHY ON|DB_CHAINING ON|ENABLE_BROKER'){throw 'Scope drift'}
$receipts=@([regex]::Matches($sql,"PRINT '(RAC_15517_[A-Z0-9_]+)'")|ForEach-Object{$_.Groups[1].Value})
$expected=@('RAC_15517_RUNTIME_VALID','RAC_15517_RUNTIME_ORPHAN_RED','RAC_15517_RUNTIME_DISABLED_GREEN','RAC_15517_OWNER_ORPHAN_METADATA','RAC_15517_OWNER_ORPHAN_RED','RAC_15517_RUNTIME_WITH_ORPHAN_OWNER','RAC_15517_OWNER_GREEN')
if(($receipts -join ';') -cne ($expected -join ';')){throw 'Receipt order'}
if($sql -notmatch 'DROP LOGIN \[Runtime___GUID__\]' -or $sql -notmatch '@error<>15517' -or $sql -notmatch '@ownerError<>15517' -or $sql -notmatch 'ALTER LOGIN \[Runtime___GUID__\] DISABLE' -or $sql -notmatch 'SID=''\+@sid' -or $sql -notmatch 'EXCEPT SELECT.*sys.database_permissions'){throw 'Evidence classes drift'}
if($sql -notmatch 'BACKUP DATABASE \[Fixture___GUID__\].*COPY_ONLY,CHECKSUM,INIT;' -or $sql -notmatch 'DROP DATABASE \[Fixture___GUID__\];' -or $sql -notmatch 'RESTORE DATABASE \[Fixture___GUID__\].*WITH CHECKSUM;' -or $sql -notmatch 'ALTER AUTHORIZATION ON DATABASE::\[Fixture___GUID__\] TO \[sa\];'){throw 'Owner fixture scope'}
if($sql -notmatch 'name COLLATE Latin1_General_100_BIN2=N''Fixture___GUID__''' -or $sql -notmatch 'is_trustworthy_on=0 AND is_db_chaining_on=0 AND is_broker_enabled=0'){throw 'Restore target guard'}
Write-Output 'GUARDS=10 STATIC_ONLY=True'