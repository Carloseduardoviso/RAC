#Requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('SourceDecrypt','FreshRoundtrip','SelfTest')][string]$Mode,
 [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$RunId,
 [Parameter(Mandatory)][ValidatePattern('\A[A-F0-9]{64}\z')][string]$ExpectedSha)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
if($PSVersionTable.PSVersion.Major -ne 5 -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or [IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne 'C:\Users\Carlos Eduardo\AppData\Local'){throw 'Physical local PS5.1 crypto required.'}
$root='C:\Users\Carlos Eduardo\AppData\Local\RAC-Viso-Audit\Stage02-OperationalSql62'
if((Split-Path -Parent $PSScriptRoot) -cne $root){throw 'Crypto helper checkout refused.'}
$cipher=Join-Path $PSScriptRoot 'RacBackupCrypto.psm1'
$dir=Join-Path $env:LOCALAPPDATA "RAC-Viso-OperationalFixture-$RunId"
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$allowed=@(@($sid,'S-1-5-18','S-1-5-32-544')|Select-Object -Unique)
$d=Get-Item -LiteralPath $dir
if(!$d.PSIsContainer -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Crypto directory refused.'}
$acl=Get-Acl -LiteralPath $dir
$rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
if(!$acl.AreAccessRulesProtected -or $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $sid -or $rules.Count -ne $allowed.Count -or @($rules|Where-Object{$_.IsInherited -or $_.IdentityReference.Value -notin $allowed -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl}).Count){throw 'Crypto directory ACL refused.'}
function Assert-Private([string]$name){
 if($name -cnotin @('owner.marker','copy.bak.enc','copy.bak','fresh.bak','fresh.bak.enc','fresh.round.bak','synthetic.bin')){throw 'Crypto filename refused.'}
 $f=Get-Item -LiteralPath (Join-Path $dir $name)
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $f.Directory.FullName -cne $dir){throw 'Crypto file refused.'}
 $a=Get-Acl -LiteralPath $f.FullName;$r=@($a.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if($a.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $sid -or !$r.Count -or @($r|Where-Object{$_.IdentityReference.Value -notin $allowed -or $_.AccessControlType -ne 'Allow'}).Count){throw 'Crypto file ACL refused.'}
 return $f.FullName
}
$marker=Assert-Private 'owner.marker'
if([IO.File]::ReadAllText($marker) -cne $RunId){throw 'Crypto owner marker refused.'}
if($Mode -eq 'SelfTest'){
 $path=Assert-Private 'synthetic.bin'
 if((Get-Item -LiteralPath $path).Length -gt 1024 -or (Get-FileHash -LiteralPath $path).Hash -cne $ExpectedSha){throw 'Synthetic file refused.'}
 # No real module/key touched in this mode. Test the PS5.1 subprocess DPAPI + AES
 # APIs with an ephemeral random key, and verify the local protected bytes.
 $aes=$null;$enc=$null;$dec=$null;$rng=$null;$key=$null;$round=$null;$plain=$null;$wrapped=$null
 try {
  $plain=[IO.File]::ReadAllBytes($path);$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
  $key=New-Object byte[] 32;$rng.GetBytes($key)
  Add-Type -AssemblyName System.Security
  $wrapped=[Security.Cryptography.ProtectedData]::Protect($key,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  $round=[Security.Cryptography.ProtectedData]::Unprotect($wrapped,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  $aes=[Security.Cryptography.Aes]::Create();$aes.Key=$round;$aes.GenerateIV()
  $enc=$aes.CreateEncryptor();$encrypted=$enc.TransformFinalBlock($plain,0,$plain.Length)
  $dec=$aes.CreateDecryptor();$restored=$dec.TransformFinalBlock($encrypted,0,$encrypted.Length)
  $sha=[Security.Cryptography.SHA256]::Create()
  try{$actual=[BitConverter]::ToString($sha.ComputeHash($restored)).Replace('-','')}finally{$sha.Dispose()}
  if($actual -cne $ExpectedSha){throw 'Synthetic crypto round trip failed.'}
  "FIXTURE_CRYPTO_OK|$actual"
 }finally{foreach($resource in @($dec,$enc,$aes,$rng)){if($null -ne $resource){$resource.Dispose()}};foreach($x in @($key,$round,$plain,$wrapped)){if($null -ne $x){[Array]::Clear($x,0,$x.Length)}}}
 exit 0
}
$keyfile=Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto\aes-hmac-key.dpapi'
foreach($path in @($cipher,$keyfile)){
 $f=Get-Item -LiteralPath $path
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Crypto pin path refused.'}
}
if((Get-FileHash -LiteralPath $cipher).Hash -cne 'F6ECC95F30C9BBE9D730A96E66EDB6814D530E90E1F162763DCF629B86B3BDC2'){throw 'Crypto module pin refused.'}
# The pinned legacy module repairs its key-directory ACL when different. Refuse
# that condition here so a fixture never mutates the real backup key directory.
$keyDir=Split-Path -Parent $keyfile
$identity=[Security.Principal.WindowsIdentity]::GetCurrent().User
$expectedKeyAcl=New-Object Security.AccessControl.DirectorySecurity
$expectedKeyAcl.SetAccessRuleProtection($true,$false)
foreach($keySid in @($identity,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))){
 $rule=[Security.AccessControl.FileSystemAccessRule]::new($keySid,'FullControl','ContainerInherit,ObjectInherit','None','Allow')
 $expectedKeyAcl.AddAccessRule($rule)
}
$currentKeyAcl=[IO.Directory]::GetAccessControl($keyDir,[Security.AccessControl.AccessControlSections]::Access)
if($currentKeyAcl.GetSecurityDescriptorSddlForm('Access') -cne $expectedKeyAcl.GetSecurityDescriptorSddlForm('Access')){throw 'Existing crypto ACL must already be valid; no repair authorized.'}
Import-Module $cipher -Force
$lease=[IO.File]::Open($keyfile,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
try {
 if($Mode -eq 'SourceDecrypt'){
  $encFile=Assert-Private 'copy.bak.enc';$plainFile=Join-Path $dir 'copy.bak'
  if($ExpectedSha -cne '66211AA28D1E3108FCB09022828149ADAB533F5189D6592ABE15058B9657DAC6' -or (Get-FileHash -LiteralPath $encFile).Hash -cne $ExpectedSha -or (Test-Path -LiteralPath $plainFile)){throw 'Encrypted source pin/refusal.'}
  $actual=Test-RacBackupEncryptedFile -Path $encFile -OriginalSha256 '' -RestoreDestination $plainFile
  if($actual -notmatch '\A[A-F0-9]{64}\z' -or (Get-FileHash -LiteralPath (Assert-Private 'copy.bak')).Hash -cne $actual){throw 'Source decrypt proof mismatch.'}
 }else{
  $plainFile=Assert-Private 'fresh.bak';$encFile=Join-Path $dir 'fresh.bak.enc';$roundFile=Join-Path $dir 'fresh.round.bak'
  if((Get-FileHash -LiteralPath $plainFile).Hash -cne $ExpectedSha -or (Test-Path -LiteralPath $encFile) -or (Test-Path -LiteralPath $roundFile)){throw 'Fresh input pin/refusal.'}
  Protect-RacBackupFile -Source $plainFile -Destination $encFile
  $actual=Test-RacBackupEncryptedFile -Path $encFile -OriginalSha256 $ExpectedSha -RestoreDestination $roundFile
  $null=Assert-Private 'fresh.bak.enc'
  if($actual -cne $ExpectedSha -or (Get-FileHash -LiteralPath (Assert-Private 'fresh.round.bak')).Hash -cne $actual){throw 'Fresh roundtrip proof mismatch.'}
 }
 "FIXTURE_CRYPTO_OK|$actual"
}finally{$lease.Dispose()}
