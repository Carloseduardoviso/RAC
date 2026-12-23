#Requires -Version 5.1
$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSScriptRoot 'RacFullRecoverySchemaGuard.psm1') -Force
function Expect-Reject([string]$sql,[string]$name){
 $failed=$false
 try {Assert-RacSchemaTriggerBatches $sql}catch{$failed=$_.Exception.Message -match 'not first'}
 if(!$failed){throw "FAIL $name"}
 "PASS $name"
}
$old='IF NOT EXISTS (SELECT 1 FROM dbo.Migrations)'+[Environment]::NewLine+'BEGIN'+[Environment]::NewLine+' CREATE TRIGGER rac.TR_A ON rac.A AFTER UPDATE AS RETURN;'+[Environment]::NewLine+'END;'
Expect-Reject $old 'idempotent wrapper rejected'
Expect-Reject ('BEGIN TRANSACTION;'+[Environment]::NewLine+'CREATE TRIGGER rac.TR_A ON rac.A AFTER UPDATE AS RETURN;') 'same batch transaction rejected'
Assert-RacSchemaTriggerBatches ('BEGIN TRANSACTION;'+[Environment]::NewLine+'GO'+[Environment]::NewLine+'CREATE TRIGGER rac.TR_A ON rac.A AFTER UPDATE AS RETURN;'+[Environment]::NewLine+'GO')
'PASS first command after GO'
Assert-RacSchemaTriggerBatches "IF 1=1 BEGIN EXEC(N'CREATE TRIGGER rac.TR_A ON rac.A AFTER UPDATE AS RETURN;') END;"
'PASS separately executed dynamic SQL'
$schemaPath=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Worktrees\Stage02-FullRecoverySchema-30d8e9a\rac-drill-schema-idempotent.sql'
if(Test-Path -LiteralPath $schemaPath){
 Expect-Reject ([IO.File]::ReadAllText($schemaPath)) 'real generated idempotent schema rejected'
}

$newPath=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Worktrees\Stage02-FullRecoverySchema-30d8e9a\rac-drill-schema.sql'
if(Test-Path -LiteralPath $newPath){
 Assert-RacSchemaTriggerBatches ([IO.File]::ReadAllText($newPath))
 'PASS real non-idempotent schema trigger batches'
}
$runner=Join-Path $PSScriptRoot 'Test-RacFullRecoveryIsolation.ps1'
$tokens=$null;$errors=$null
$ast=[System.Management.Automation.Language.Parser]::ParseFile($runner,[ref]$tokens,[ref]$errors)
if($errors.Count -ne 0){throw 'Runner parser failed'}
$definition=$ast.Find({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-SafeDockerFailure'},$false)
if(!$definition){throw 'Safe failure classifier missing'}
. ([scriptblock]::Create($definition.Extent.Text))
$diagnostic=Get-SafeDockerFailure 'exec' 1 @('Msg 111, Level 15, State 1, Server synthetic','PRIVATE_SQL_BODY','synthetic_secret') 'SCHEMA_APPLY'
if($diagnostic -ne 'Docker operation failed: exec stage=SCHEMA_APPLY exit=1 category=SQL_MESSAGE sqlMsg=111'){throw 'SQL numeric diagnostic mismatch'}
'PASS SQL stage/code only; raw body excluded'
$diagnostic=Get-SafeDockerFailure 'exec' 1 @('Sqlcmd: Error: PRIVATE_CONNECTION') 'SQL_PRIMARY_READY'
if($diagnostic -ne 'Docker operation failed: exec stage=SQL_PRIMARY_READY exit=1 category=SQL_CLIENT sqlMsg='){throw 'SQL client diagnostic mismatch'}
'PASS SQL client category without raw connection'
$diagnostic=Get-SafeDockerFailure 'network' 64 @('PRIVATE_DETAILS') 'ISOLATION_SETUP'
if($diagnostic -ne 'Docker operation failed: network stage=ISOLATION_SETUP exit=64 category=DOCKER sqlMsg='){throw 'Docker diagnostic mismatch'}
'PASS Docker category without raw details'