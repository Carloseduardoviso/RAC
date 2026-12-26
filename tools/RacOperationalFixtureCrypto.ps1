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
 if($name -cnotin @('owner.marker','copy.bak.enc','copy.bak','fresh.bak','fresh.bak.enc','fresh.round.bak','synthetic.bin','synthetic.enc','synthetic.round.bin')){throw 'Crypto filename refused.'}
 $f=Get-Item -LiteralPath (Join-Path $dir $name)
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $f.Directory.FullName -cne $dir){throw 'Crypto file refused.'}
 $a=Get-Acl -LiteralPath $f.FullName;$r=@($a.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if($a.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $sid -or !$r.Count -or @($r|Where-Object{$_.IdentityReference.Value -notin $allowed -or $_.AccessControlType -ne 'Allow'}).Count){throw 'Crypto file ACL refused.'}
 return $f.FullName
}
$marker=Assert-Private 'owner.marker'
if([IO.File]::ReadAllText($marker) -cne $RunId){throw 'Crypto owner marker refused.'}
# Read-only adapter pins original algorithms without calling legacy Get-RacBackupKeys
# provisioning/repair. Only the known fixture destination and original artifact are accepted.
$adapter=Join-Path $PSScriptRoot 'RacBackupCryptoReadOnly.psm1'
$f=Get-Item -LiteralPath $adapter
if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $adapter).Hash -cne 'DD7508EA0540AE299D172B6474D4F17106809BD73219176C810D7277951A6E03'){throw 'Read-only adapter pin refused.'}
Import-Module $adapter -Force
switch($Mode){
 'SelfTest'{$null=Assert-Private 'synthetic.bin'}
 'SourceDecrypt'{$null=Assert-Private 'copy.bak.enc'}
 'FreshRoundtrip'{$null=Assert-Private 'fresh.bak'}
}
$actual=Invoke-RacBackupCryptoReadOnly -Mode $Mode -RunId $RunId -ExpectedSha $ExpectedSha
if($actual -notmatch '\A[A-F0-9]{64}\z'){throw 'Read-only adapter result refused.'}
switch($Mode){
 'SourceDecrypt'{$null=Assert-Private 'copy.bak'}
 'FreshRoundtrip'{$null=Assert-Private 'fresh.bak.enc';$null=Assert-Private 'fresh.round.bak'}
 'SelfTest'{$null=Assert-Private 'synthetic.enc';$null=Assert-Private 'synthetic.round.bin'}
}
"FIXTURE_CRYPTO_OK|$actual"
