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
if($r -notmatch 'if\(\$category -eq ''READY''\)\{\$ready=\$true;break\}' -or $r -notmatch 'if\(!\$ready\)\{throw ''Synthetic readiness deadline\.' -or $r -notmatch '\$success=\$true\s*\}catch\{\s*\$success=\$false'){throw 'READY/catch success state regression'}
foreach($fn in @('Get-PrincipalReceiptResult','Get-PrincipalExitCode')){
 $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 if(!$node){throw 'Receipt/exit helper missing.'}
 . ([scriptblock]::Create($node.Extent.Text))
}
$ready=$true;$cleanup=$true
$reply=Get-PrincipalReceiptResult 16 @('RAC_15517_RUNTIME_VALID','RAC_15517_UNREVIEWED_VALUE','Msg 15517, Level 16, State 1, Line 1')
if($reply.Success -or ($reply.Receipts -join ';') -cne 'RAC_15517_RUNTIME_VALID' -or ($reply.Numbers -join ';') -cne '15517' -or (Get-PrincipalExitCode $reply.Success $cleanup) -eq 0){throw 'SQL failed after READY must exit nonzero, no untrusted receipt'}
$reply=Get-PrincipalReceiptResult 0 ($expected+@('RAC_15517_UNREVIEWED_VALUE'))
if($reply.Success -or $reply.Receipts.Count -ne 7){throw 'Unknown protocol marker must fail closed'}
foreach($lines in @(@($expected[0]),@($expected[0]+$expected[0]),@($expected[6..0]))){
 $reply=Get-PrincipalReceiptResult 0 $lines
 if($reply.Success -or (Get-PrincipalExitCode $reply.Success $cleanup) -eq 0){throw 'Incomplete/duplicate/out of order receipts must fail'}
}
$reply=Get-PrincipalReceiptResult 0 $expected
if(!$reply.Success -or (Get-PrincipalExitCode $reply.Success $cleanup) -ne 0 -or (Get-PrincipalExitCode $reply.Success $false) -eq 0){throw 'Exact success plus cleanup required'}
if($r -notmatch 'exit \(Get-PrincipalExitCode \$success \$cleanup\)'){throw 'Runner exit code seam missing'}
Write-Output 'GUARDS=16 STATIC_ONLY=True'