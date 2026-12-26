#Requires -Version 7.0
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$harness=Join-Path $PSScriptRoot 'Test-RacOperationalSql62Fixture.ps1'
$t=$null;$e=$null;$ast=[System.Management.Automation.Language.Parser]::ParseFile($harness,[ref]$t,[ref]$e)
if($e.Count){throw 'Harness parse failed.'}
foreach($n in @('Assert-IdleWorkers','Guard','Wait-FixtureResourceWindow')){
 $fn=$ast.Find({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -eq $n},$true)
 if(!$fn){throw 'Expected guard absent.'}
 . ([scriptblock]::Create($fn.Extent.Text))
}
# Mock only the resource sampling and waits, no actual process/docker/SQL calls.
$script:samples=@();$script:calls=0;$script:pause=$false;$script:returned=@()
$script:reset=[Collections.Generic.List[string]]::new()
function Read-GuardSample([long]$MinimumFreeKiB){
 if($MinimumFreeKiB -ne 8388608){throw 'Changed memory threshold.'}
 $script:calls+=1
 if($script:calls -gt $script:samples.Count){throw 'Unexpected sample request.'}
 $sample=$script:samples[$script:calls-1]
 if($sample -is [string]){throw $sample}
 return $sample
}
function Start-Sleep([int]$Seconds,[int]$Milliseconds){
 if($script:pause){Microsoft.PowerShell.Utility\Start-Sleep -Milliseconds ([Math]::Max($Seconds*1000,$Milliseconds))}
}
function Write-Host([string]$Object){$script:reset.Add($Object)}
function Check([bool]$condition,[string]$name){if(!$condition){throw "FAILED $name"};Microsoft.PowerShell.Utility\Write-Host "PASS $name"}
function Set-Samples([object[]]$items){$script:samples=$items;$script:calls=0;$script:reset.Clear();$script:returned=@();$script:pause=$false}
$a=@{'1'=[pscustomobject]@{Cpu=1.0;Start=101}}
$b=@{'1'=[pscustomobject]@{Cpu=1.0;Start=101};'2'=[pscustomobject]@{Cpu=0.0;Start=102}}
$changed=@{'1'=[pscustomobject]@{Cpu=1.0;Start=500}}
$busy=@{'1'=[pscustomobject]@{Cpu=1.25;Start=101}}
Set-Samples @($a,$a,$a);$result=@(Wait-FixtureResourceWindow)
Check ($script:calls -eq 3 -and !$script:reset.Count -and $result.Count -eq 1 -and $result[0] -ceq 'RESOURCE_WINDOW_OK') 'stable three samples accepted'
Set-Samples @($a,$a,$b,$b,$b,$b);$result=@(Wait-FixtureResourceWindow)
Check ($script:calls -eq 6 -and $script:reset.Count -eq 1 -and $script:reset[0] -ceq 'RESOURCE_WINDOW_RESET=WORKER_SET_CHANGED' -and $result[0] -ceq 'RESOURCE_WINDOW_OK') 'changed set restarts all samples'
Set-Samples @($a,$changed,$b,$b,$b);$result=@(Wait-FixtureResourceWindow)
Check ($script:calls -eq 5 -and $script:reset[0] -ceq 'RESOURCE_WINDOW_RESET=WORKER_IDENTITY_CHANGED' -and $result[0] -ceq 'RESOURCE_WINDOW_OK') 'changed identity restarts all samples'
Set-Samples @($a,$busy,$b,$b,$b);$result=@(Wait-FixtureResourceWindow)
Check ($script:calls -eq 5 -and $script:reset[0] -ceq 'RESOURCE_WINDOW_RESET=WORKER_NOT_IDLE' -and $result[0] -ceq 'RESOURCE_WINDOW_OK') 'CPU delta rejects partial window'
Set-Samples @($a,'Resource guard.',$b,$b,$b);$result=@(Wait-FixtureResourceWindow)
Check ($script:calls -eq 5 -and $script:reset[0] -ceq 'RESOURCE_WINDOW_RESET=CAPACITY_OR_ACTION' -and $result[0] -ceq 'RESOURCE_WINDOW_OK') 'active or insufficient capacity resets window'
Set-Samples @('Unexpected failure.',$a,$a,$a);$bad=$false
try{$null=Wait-FixtureResourceWindow}catch{$bad=$_.Exception.Message -ceq 'Unexpected failure.'}
Check ($bad -and $script:calls -eq 1 -and !$script:reset.Count) 'unknown errors fail immediately'
Set-Samples @('Resource guard.','Resource guard.','Resource guard.');$script:pause=$true;$bad=$false
try{$null=Wait-FixtureResourceWindow -TimeoutSeconds 1}catch{$bad=$_.Exception.Message -ceq 'Stable resource window timed out.'}
Check ($bad -and $script:calls -eq 1 -and $script:reset.Count -eq 1) 'bounded timeout refuses active or capacity'
Set-Samples @($a,$a,$a);$script:pause=$true;$bad=$false
try{$null=Wait-FixtureResourceWindow -TimeoutSeconds 1}catch{$bad=$_.Exception.Message -ceq 'Stable resource window timed out.'}
Check ($bad -and $script:calls -eq 3) 'expired complete proof not accepted'
'FIXTURE_RESOURCE_WINDOW_PURE_TESTS_OK'