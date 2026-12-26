#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('Diagnostic','Fixture')][string]$Mode='Diagnostic',
 [Parameter(Mandatory)][ValidatePattern('\A[A-F0-9]{64}\z')][string]$ExpectedLauncherSha,
 [switch]$ConfirmSyntheticFixture)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
if($PSVersionTable.PSEdition -cne 'Core' -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO'){throw 'Direct PowerShell Core required.'}
$root='C:\Users\Carlos Eduardo\AppData\Local\RAC-Viso-Audit\Stage02-OperationalSql62'
if((Split-Path -Parent $PSScriptRoot) -cne $root -or (Get-Item -LiteralPath $root).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Expected detached fixture checkout.'}
$harness=Join-Path $PSScriptRoot 'Test-RacOperationalSql62Fixture.ps1'
$module=Join-Path $PSScriptRoot 'RacOperationalSql62Plan.psm1'
$crypto=Join-Path $PSScriptRoot 'RacOperationalFixtureCrypto.ps1'
$adapter=Join-Path $PSScriptRoot 'RacBackupCryptoReadOnly.psm1'
foreach($pin in @(@($PSCommandPath,$ExpectedLauncherSha),@($harness,'138C3755B5CBA88E07DFC9826D454918A8A5CF8241415C0010A57BBFD847151E'),@($module,'6FF3FA906AF622FBBDEE0085E002CD2EA1699EE2DDC28390CB94A42BF2532EFD'),@($crypto,'5CD2E2218077ED4CF14568C0F4D86A3056815F442DB32B2B1A417978384BEE5B'),@($adapter,'DD7508EA0540AE299D172B6474D4F17106809BD73219176C810D7277951A6E03'))){
 $f=Get-Item -LiteralPath $pin[0]
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $f.FullName).Hash -cne $pin[1]){throw 'Launcher/harness/module/crypto pin drift.'}
}
if(@(git -C $root status --porcelain).Count -or $LASTEXITCODE){throw 'Fixture checkout not clean.'}
if($Mode -eq 'Diagnostic'){
 if($ConfirmSyntheticFixture){throw 'Diagnostic mode never accepts execution confirmation.'}
 $tokens=$null;$errors=$null
 $ast=[System.Management.Automation.Language.Parser]::ParseFile($harness,[ref]$tokens,[ref]$errors)
 $fn=$ast.Find({param($node)$node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Classify-CopyProcess'},$true)
 if(!$fn -or $errors.Count){throw 'Pinned resource classifier AST missing.'}
 . ([scriptblock]::Create($fn.Extent.Text))
 $actions=@(foreach($process in @(Get-CimInstance Win32_Process)){
   if($process.ProcessId -ne $PID -and (Classify-CopyProcess $process.Name ([string]$process.CommandLine)) -eq 'ACTION'){
    [pscustomobject]@{Name=$process.Name;PID=$process.ProcessId;ParentPID=$process.ParentProcessId}
   }
 })
 "LAUNCHER_DIAGNOSTIC_ACTIONS=$($actions.Count)"
 if($actions.Count){$actions|Format-Table -AutoSize;exit 3}
 'LAUNCHER_DIAGNOSTIC_NO_ACTIONS'
 exit 0
}
if(!$ConfirmSyntheticFixture){throw 'Fixture mode requires explicit confirmation.'}
# Same Core shell process, no exemption from resource classifier. PS5 is invoked
# only for pinned scope-restricted crypto after capacity/isolation checks pass.
& $harness -Execute -ConfirmSyntheticFixture
exit $LASTEXITCODE
