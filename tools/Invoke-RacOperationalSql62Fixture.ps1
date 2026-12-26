#Requires -Version 5.1
[CmdletBinding()]
param([ValidateSet('Diagnostic','Fixture')][string]$Mode='Diagnostic',
 [Parameter(Mandatory)][ValidatePattern('\A[A-F0-9]{64}\z')][string]$ExpectedLauncherSha,
 [switch]$ConfirmSyntheticFixture)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($PSVersionTable.PSVersion.Major -ne 5 -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO'){throw 'Expected Windows PowerShell 5.1 on fixture host.'}
$root='C:\Users\Carlos Eduardo\AppData\Local\RAC-Viso-Audit\Stage02-OperationalSql62'
if((Split-Path -Parent $PSScriptRoot) -cne $root -or (Get-Item -LiteralPath $root).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Expected detached fixture checkout.'}
$harness=Join-Path $PSScriptRoot 'Test-RacOperationalSql62Fixture.ps1'
$module=Join-Path $PSScriptRoot 'RacOperationalSql62Plan.psm1'
foreach($pin in @(@($PSCommandPath,$ExpectedLauncherSha),@($harness,'D80AB0F77ED413FF45C5A45F15D470E6BD1326B1E0FBFA43B187EE70ECBE6E73'),@($module,'6FF3FA906AF622FBBDEE0085E002CD2EA1699EE2DDC28390CB94A42BF2532EFD'))){
 $f=Get-Item -LiteralPath $pin[0]
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $f.FullName).Hash -cne $pin[1]){throw 'Launcher/harness/module pin drift.'}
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
 $snapshot=@(Get-CimInstance Win32_Process)
 $self=@($snapshot|Where-Object ProcessId -eq $PID)
 if($self.Count -eq 1){
  $parent=@($snapshot|Where-Object ProcessId -eq $self[0].ParentProcessId)
  if($parent.Count -eq 1){
   $c=[string]$parent[0].CommandLine
   $wanted='powershell.exe -NoProfile -NonInteractive -File "'+$PSCommandPath+'" -Mode Diagnostic -ExpectedLauncherSha '+$ExpectedLauncherSha
   $n=[regex]::Matches($c,[regex]::Escape($wanted),[Text.RegularExpressions.RegexOptions]::IgnoreCase).Count
   $hash=[Security.Cryptography.SHA256]::Create()
   try{$cHash=[BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($c))).Replace('-','')}finally{$hash.Dispose()}
   $kids=@($snapshot|Where-Object ParentProcessId -eq $parent[0].ProcessId)
   [pscustomobject]@{ParentPID=$parent[0].ProcessId;ParentName=$parent[0].Name;ParentClass=(Classify-CopyProcess $parent[0].Name $c);ParentCommandSha=$cHash;CommandLength=$c.Length;ExactInvocationCount=$n;LauncherToken=$c.Contains($PSCommandPath);PinToken=$c.Contains($ExpectedLauncherSha);DiagnosticToken=$c.Contains('-Mode Diagnostic');EncodedToken=($c -match '(?i)-EncodedCommand');ChildCount=$kids.Count;OnlySelf=($kids.Count -eq 1-and $kids[0].ProcessId -eq $PID);AgeGapSeconds=([datetime]$self[0].CreationDate-[datetime]$parent[0].CreationDate).TotalSeconds;BuildTags=(@('testhost','vstest','gradle','jest','vitest','tsc.js','vite.js','npm-cli.js','pnpm.cjs','graphify')|Where-Object{$c.IndexOf($_,[StringComparison]::OrdinalIgnoreCase) -ge 0}) -join ','}|Format-List
  }
 }
 # No process exclusion added: only the existing current-PID exclusion.
 "LAUNCHER_DIAGNOSTIC_ACTIONS=$($actions.Count)"
 if($actions.Count){$actions|Format-Table -AutoSize;exit 3}
 'LAUNCHER_DIAGNOSTIC_NO_ACTIONS'
 exit 0
}
if(!$ConfirmSyntheticFixture){throw 'Fixture mode requires explicit confirmation.'}
# Same Windows PowerShell process; no parent resource-classifier exception.
& $harness -Execute -ConfirmSyntheticFixture
exit $LASTEXITCODE
