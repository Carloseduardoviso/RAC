#Requires -Version 7.0
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
if($PSVersionTable.PSEdition -cne 'Core' -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO'){throw 'Expected fixture host.'}
if([IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne 'C:\Users\Carlos Eduardo\AppData\Local'){throw 'Physical local appdata required.'}
$harness=Join-Path $PSScriptRoot 'Test-RacOperationalSql62Fixture.ps1'
$helper=Join-Path $PSScriptRoot 'RacOperationalFixtureCrypto.ps1'
if((Get-FileHash -LiteralPath $helper).Hash -cne '5CD2E2218077ED4CF14568C0F4D86A3056815F442DB32B2B1A417978384BEE5B'){throw 'Helper pin refused.'}
$t=$null;$e=$null;$ast=[System.Management.Automation.Language.Parser]::ParseFile($harness,[ref]$t,[ref]$e)
if($e.Count){throw 'Harness parse failed.'}
foreach($n in @('Assert-Regular','Assert-PrivateDir','New-PrivateDir','Assert-PrivateFile')){
 $fn=$ast.Find({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -eq $n},$true)
 if(!$fn){throw 'Pinned ACL implementation missing.'};. ([scriptblock]::Create($fn.Extent.Text))
}
$run=[guid]::NewGuid().ToString('N')
$privateDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-OperationalFixture-$run"
$currentSid=[Security.Principal.WindowsIdentity]::GetCurrent().User
$allowedSids=@(@($currentSid.Value,'S-1-5-18','S-1-5-32-544')|Select-Object -Unique)
$dirMade=$false;$passed=$false;$clean=$false
try {
 New-PrivateDir
 Assert-PrivateDir
 $file=Join-Path $privateDir 'synthetic.bin'
 [IO.File]::WriteAllBytes($file,[Security.Cryptography.RandomNumberGenerator]::GetBytes(64))
 $null=Assert-PrivateFile $file
 $hash=(Get-FileHash -LiteralPath $file).Hash
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{$result=@(& powershell.exe -NoProfile -NonInteractive -File $helper -Mode SelfTest -RunId $run -ExpectedSha $hash 2>&1);$rc=$LASTEXITCODE}
 finally{$ErrorActionPreference=$prior}
 if($rc -ne 0 -or $result.Count -ne 1 -or ([string]$result[0]) -cne "FIXTURE_CRYPTO_OK|$hash"){throw 'Synthetic helper roundtrip failed.'}
 'ACL_ATOMIC_CREATE_OWNER_PROTECTED_FILE_AND_PS51_LEGACY_AES_HMAC_DPAPI_TAMPER_ACL_NEGATIVE_OK'
 $passed=$true
}finally{
 if($dirMade){
  Assert-PrivateDir
  if([IO.File]::ReadAllText((Join-Path $privateDir 'owner.marker')) -cne $run){throw 'Cleanup marker refused.'}
  foreach($f in @(Get-ChildItem -LiteralPath $privateDir -Force)){
   if($f.Name -cnotin @('owner.marker','synthetic.bin','synthetic.enc','synthetic.round.bin','synthetic.tampered.enc')){throw 'Unexpected test member.'}
   $null=Assert-PrivateFile $f.FullName;Remove-Item -LiteralPath $f.FullName -Force
  }
  [IO.Directory]::Delete($privateDir,$false)
 }
 $clean=!(Test-Path -LiteralPath $privateDir)
 "SYNTHETIC_CRYPTO_TEST_PASSED=$passed CLEANUP=$clean REAL_KEY_ACCESSED=False"
}
if(!$passed -or !$clean){exit 3}
