#Requires -Version 7.0
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$harness=Join-Path $PSScriptRoot 'Test-RacOperationalSql62Fixture.ps1'
$t=$null;$e=$null;$ast=[System.Management.Automation.Language.Parser]::ParseFile($harness,[ref]$t,[ref]$e)
if($e.Count){throw 'Harness parse failed.'}
foreach($n in @('Read-FixtureSql','Parse-Digests')){
 $fn=$ast.Find({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -eq $n},$true)
 if(!$fn){throw 'Expected function absent.'};. ([scriptblock]::Create($fn.Extent.Text))
}
# No Docker/SQL/host calls: all transport and container checks are stubs.
$db='RAC_Isolated';$restoreCopy='RAC_UpgradeCopy_'+('a'*32);$containerId='b'*64
$script:transportCalls=0;$script:diagnostics=[Collections.Generic.List[string]]::new()
function Assert-Container {}
function Invoke-CopyShell([string]$Container,[string]$Command,[switch]$AllowFailure){
 if($Container -cne $containerId -or !$AllowFailure){throw 'Stub scope failure'}
 $script:transportCalls++
 $script:response
}
function Write-Host([string]$Object){$script:diagnostics.Add($Object)}
function Check([bool]$ok,[string]$label){if(!$ok){throw "FAILED $label"}; Microsoft.PowerShell.Utility\Write-Host "PASS $label"}
$script:response=@{Code=0;Lines=@(' FIXTURE_ID|5|'+('a'*32)+' ')}
$r=@(Read-FixtureSql $db 'identity.sql')
Check ($r.Count -eq 1 -and $r[0] -ceq ('FIXTURE_ID|5|'+('a'*32)) -and !$script:diagnostics.Count) 'valid output unchanged'
foreach($case in @(@{Code=1;Lines=@('Msg 52114, Level 16, State 1','PRIVATE_PAYLOAD_SENTINEL')},@{Code=0;Lines=@('Msg 52003, Level 16, State 1','PRIVATE_PAYLOAD_SENTINEL')},@{Code=1;Lines=@('Timeout PRIVATE_PAYLOAD_SENTINEL')})){
 $script:response=$case;$script:diagnostics.Clear();$rejected=$false
 try{$r=@(Read-FixtureSql $db 'digest.sql')}catch{$rejected=$_.Exception.Message -ceq 'Fixture read failed.'}
 Check ($rejected -and $script:diagnostics.Count -eq 1 -and $script:diagnostics[0] -cmatch '\AFIXTURE_READ_FILE=digest.sql SQL_EXIT=[01] SQL_NUMBERS=(?:52114|52003)?\z' -and !$script:diagnostics[0].Contains('PRIVATE_PAYLOAD')) 'emit sanitized native failure despite capture'
}
$before=$script:transportCalls;$rejected=$false
try{Read-FixtureSql 'master' 'identity.sql'|Out-Null}catch{$rejected=$true}
Check ($rejected -and $script:transportCalls -eq $before) 'reject unrelated database before transport'
$rejected=$false;try{Read-FixtureSql $db 'upgrade.sql'|Out-Null}catch{$rejected=$true}
Check ($rejected -and $script:transportCalls -eq $before) 'reject mutating file before transport'
$digests=@('ACL_SHA','EXTERNAL_ACL_SHA','MEMBERSHIP_SHA','ORDER_STATE_SHA','ROWS_SHA','SCHEMA_SHA'|ForEach-Object{"$_|"+('A'*64)})
Check ((Parse-Digests $digests).Count -eq 6) 'complete digests accepted'
foreach($bad in @(@($digests[0]),@($digests+$digests[0]),@($digests+'PRIVATE_PAYLOAD_SENTINEL'))){
 $rejected=$false;try{Parse-Digests $bad|Out-Null}catch{$rejected=$true};Check $rejected 'reject malformed digest set'
}
'FIXTURE_READ_DIAGNOSTICS_PURE_TESTS_OK'