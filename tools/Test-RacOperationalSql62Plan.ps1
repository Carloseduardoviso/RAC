#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Test-RacOperationalUpgradeReceiptGuard.ps1') | Out-Null
Import-Module (Join-Path $PSScriptRoot 'RacOperationalSql62Plan.psm1') -Force
$root=Split-Path -Parent $PSScriptRoot
$forward=Join-Path (Split-Path -Parent $root) 'stage02-forward-49-to-62-87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23.sql'
$parameters=@{Preflight=$pre;NowUtc=$now;ForwardPath=$forward;RolePath=(Join-Path $root 'deploy/sql/runtime-role.sql');ProbePath=(Join-Path $root 'src/RAC.Infrastructure/RacSqlRuntimePermissionProbe.cs');MetadataModulePath=(Join-Path $PSScriptRoot 'RacForwardBackupCopy62Sql.psm1')}
function Check([bool]$condition,[string]$name){if(!$condition){throw "FAILED $name"}; Write-Output "PASS $name"}
$plan=New-RacOperationalSql62Plan @parameters
Check ($plan.Target -ceq 'RAC_Isolated' -and $plan.ForwardBatches.Count -eq 13) 'pinned target and batches'
Check ($plan.Acquire.IndexOf('Competing database activity', [StringComparison]::Ordinal) -ge 0 -and $plan.Acquire.IndexOf('Competing database activity',[StringComparison]::Ordinal) -lt $plan.Acquire.IndexOf('SET SINGLE_USER WITH NO_WAIT',[StringComparison]::Ordinal)) 'reject competitor before ALTER'
Check ($plan.Acquire -match 'sys\.dm_tran_locks' -and $plan.Acquire -match 'sys\.dm_tran_database_transactions' -and $plan.Acquire -match 'sys\.dm_exec_requests') 'cross-database activity coverage'
Check ($plan.Acquire -match 'database_guid' -and $plan.Acquire -match '#RacOperationalOwner' -and $plan.Acquire -match '@@SPID') 'identity bound to same physical session'
Check ($plan.BeforeCommit -match 'THROW 51124' -and $plan.BeforeCommit -match 'THROW 51121' -and $plan.BeforeCommit -match 'RAC_OPERATIONAL_PRECOMMIT_62_OK') 'existing metadata and ACL predicates'
Check ($plan.BeforeCommit -match 'PAPER\/Testnet state' -and $plan.BeforeCommit -match '#RacOperationalFinancial' -and $plan.BeforeCommit -match 'Expected new objects') 'financial digest and new object guards'
Check ($plan.ForwardBatches[0] -match 'Expected migration prefix' -and $plan.ForwardBatches[12] -match 'Expected migration prefix') 'history proof each batch'
Check ($plan.Commit -match '(?m)^COMMIT TRANSACTION;' -and $plan.Commit.IndexOf('RAC_OPERATIONAL_PRECOMMIT_62_OK') -lt $plan.Commit.IndexOf('COMMIT TRANSACTION;')) 'same-connection checks repeated before commit'
Check ($plan.Rollback -match 'IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;' -and $plan.VerifyRollback -match 'RAC_OPERATIONAL_ROLLBACK_49_OK') 'rollback separated from proof'
Check ($plan.VerifyUntouched -match 'ACQUIRED' -and $plan.VerifyUntouched -match $pre.BaselineRowsSha -and $plan.VerifyUntouched -match 'RAC_OPERATIONAL_UNTOUCHED_49_OK') 'pre-DDL verified recovery independent of temporary snapshot'
Check ($plan.BeforeCommit -match '#RacOperationalPrecommitDigests' -and $plan.VerifyCommit -match 'Postcommit digest differs' -and $plan.BeforeCommit -match 'Backup window expired before commit') 'precommit snapshot and freshness'

Check ($plan.Release49 -match 'RAC_OPERATIONAL_ROLLBACK_49_OK' -and $plan.Release62 -match 'RAC_OPERATIONAL_POSTCOMMIT_62_OK') 'proof before release'
$all=($plan.Acquire,$plan.Baseline,$plan.Begin,$plan.ForwardBatches,$plan.Role,$plan.BeforeCommit,$plan.Commit,$plan.Rollback,$plan.VerifyRollback,$plan.VerifyCommit,$plan.Release49,$plan.Release62|ForEach-Object{$_}) -join "\n"
Check ($all -notmatch '(?im)^\s*(?:KILL\b|DROP\s+DATABASE\b|RESTORE\s+DATABASE\b|ALTER\s+LOGIN\b|CREATE\s+LOGIN\b|USE\b|:|!!)' -and $all -notmatch 'ROLLBACK\s+IMMEDIATE') 'no forced sessions or destructive recovery'
Check ($plan.Baseline -match $pre.BaselineRowsSha -and $plan.Baseline -match $pre.BaselineAclSha -and $plan.Baseline -match $pre.BaselineMembershipSha -and $plan.Baseline -match $pre.BaselineSchemaSha -and $plan.Baseline -match $pre.OrderStateSha) 'same-session actual baseline tied to receipts'
foreach($case in @(@('Database','RAC'),@('DatabaseId',4),@('DatabaseGuid','bad'),@('SqlContainerId','bad'),@('WritersQuiesced',$false),@('BackupBaselineRestoredAndVerified',$false),@('OtherWriterSessions',1),@('RealOrdersEnabled',$true))) {
    $bad=$pre.Clone(); $bad[$case[0]]=$case[1];$p=$parameters.Clone();$p.Preflight=$bad
    $failed=$false; try{New-RacOperationalSql62Plan @p|Out-Null}catch{$failed=$true}
    Check $failed "reject $($case[0])"
}
$p=$parameters.Clone();$p.NowUtc=$now.AddMinutes(31);$failed=$false;try{New-RacOperationalSql62Plan @p|Out-Null}catch{$failed=$true};Check $failed 'reject stale backup'
$p=$parameters.Clone();$p.ForwardPath=$parameters.RolePath;$failed=$false;try{New-RacOperationalSql62Plan @p|Out-Null}catch{$failed=$true};Check $failed 'reject altered artifact'
$baseline=Get-RacOperationalBaselineDigestSql62 -Database 'RAC_Isolated'
Check ($baseline -match 'ROWS_SHA' -and $baseline -match 'ACL_SHA' -and $baseline -match 'ORDER_STATE_SHA' -and $baseline -notmatch 'ALTER DATABASE') 'baseline collector no DDL target'
$failed=$false;try{Get-RacOperationalBaselineDigestSql62 -Database 'master'|Out-Null}catch{$failed=$true};Check $failed 'reject arbitrary target'
Check ($baseline -match 'COUNT_BIG\(\*\) FROM \[rac\]' -and $baseline -match '\[RowCount\]=@n' -and $baseline.IndexOf('Financial count not proved') -lt $baseline.IndexOf('SET @j=N''[]''')) 'independently prove zero before canonicalizing'
Check ($baseline -match 'IF @n=0 BEGIN' -and $baseline -match 'IF @j IS NOT NULL AND @j<>N''\[\]''' -and $baseline -match 'Financial empty JSON contradiction') 'empty JSON contradiction rejects'
Check ($baseline -match 'IF @j IS NULL OR ISJSON\(@j,ARRAY\)<>1' -and $baseline -match 'COUNT_BIG\(\*\) FROM OPENJSON\(@j\)\)<>@n') 'nonempty JSON shape and cardinality checked'
Check ($plan.Baseline -match 'Financial count not proved' -and $plan.BeforeCommit -match 'Financial count not proved' -and $plan.VerifyCommit -match 'Financial count not proved' -and $plan.VerifyRollback -match 'Financial count not proved') 'canonical digest applied baseline rollback pre/postcommit'
'OPERATIONAL_SQL_PLAN_PURE_TESTS_OK'
