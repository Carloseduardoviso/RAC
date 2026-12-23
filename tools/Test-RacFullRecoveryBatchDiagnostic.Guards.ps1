#Requires -Version 5.1
$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSScriptRoot 'RacFullRecoveryBatchDiagnostic.psm1') -Force
function Assert([bool]$condition,[string]$name){if(!$condition){throw "FAIL $name"};"PASS $name"}
function Reject([scriptblock]$body,[string]$name){$failed=$false;try{& $body|Out-Null}catch{$failed=$true};Assert $failed $name}
$fixture="SELECT N'first"+[char]10+"GO"+[char]10+"last';"+[char]10+"GO"+[char]10+"/*"+[char]10+"GO"+[char]10+"*/ SELECT 1;"+[char]10+"GO"+[char]10
$b=@(Split-RacSqlBatches $fixture)
Assert ($b.Count -eq 2 -and $b[0].Text.Contains("GO"+[char]10+'last') -and $b[1].Text.Contains("GO"+[char]10+'*/')) 'GO inside literals and block comments preserved'
Assert ($b[0].Ordinal -eq 1 -and $b[1].Ordinal -eq 2 -and $b[1].StartLine -eq 5) 'batch ordinal and line start'
Reject {Split-RacSqlBatches "SELECT 1;"+[char]10+"GO 2"} 'GO repeat rejected'
Reject {Split-RacSqlBatches "SELECT 1;"+[char]10+":CONNECT foreign"} 'sqlcmd meta rejected'
Reject {Split-RacSqlBatches "SELECT 'unterminated"} 'unterminated string rejected'
Reject {Split-RacSqlBatches "SELECT 1; /* unterminated"} 'unterminated comment rejected'
$p=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Worktrees\Stage02-FullRecoverySchema-30d8e9a\rac-drill-schema.sql'
$sql=[IO.File]::ReadAllText($p)
$inventory=@(Get-RacPinnedMigrationBatches $sql)
Assert ($inventory.Count -eq 39 -and $inventory[0].MigrationId -eq 'HISTORY_SETUP' -and $inventory[-1].MigrationId -eq '20261203170315_HumanScientificDecisionAudit') 'real pinned inventory 38 migration batches'
Reject {Get-RacPinnedMigrationBatches ($sql.Replace('20261203170315_HumanScientificDecisionAudit','20261203170315_Foreign'))} 'wrong pinned migration inventory rejected'
'GUARDS_EXIT=0'
