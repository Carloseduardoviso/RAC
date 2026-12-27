#Requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$RunId,
 [Parameter(Mandatory)][ValidatePattern('\A[A-F0-9]{64}\z')][string]$PlainSha,
 [Parameter(Mandatory)][ValidatePattern('\A[A-F0-9]{64}\z')][string]$ExpectedHelperSha,
 [switch]$ConfirmOperationalBackup)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
if(!$ConfirmOperationalBackup -or $PSVersionTable.PSVersion.Major -ne 5 -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or [IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne 'C:\Users\Carlos Eduardo\AppData\Local'){throw 'Explicit local operational backup scope required.'}
if((Get-FileHash -LiteralPath $PSCommandPath).Hash -cne $ExpectedHelperSha){throw 'Helper pin refused.'}
$root='C:\Users\Carlos Eduardo\AppData\Local\RAC-Viso-Audit\Stage02-OperationalSql62'
if((Split-Path -Parent $PSScriptRoot) -cne $root){throw 'Operational backup checkout refused.'}
$dir=Join-Path $env:LOCALAPPDATA "RAC-Viso-Cutover-$RunId"
$marker=Join-Path $dir 'owner.marker'
$plain=Join-Path $dir 'fresh.bak';$enc=Join-Path $dir 'fresh.bak.enc';$round=Join-Path $dir 'fresh.round.bak'
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$allowed=@($sid,'S-1-5-18','S-1-5-32-544')
$d=Get-Item -LiteralPath $dir;$acl=Get-Acl -LiteralPath $dir;$rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
if(!$d.PSIsContainer -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$acl.AreAccessRulesProtected -or !$acl.AreAccessRulesCanonical -or $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $sid -or $rules.Count -ne 3 -or @($rules.IdentityReference.Value|Select-Object -Unique).Count -ne 3 -or
 @($rules|Where-Object{$_.IdentityReference.Value -notin $allowed -or $_.IsInherited -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl -or $_.InheritanceFlags -ne ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit) -or $_.PropagationFlags -ne [Security.AccessControl.PropagationFlags]::None}).Count){throw 'Operational backup directory ACL refused.'}
function Assert-PrivateFile([string]$Path){
 $f=Get-Item -LiteralPath $Path;$a=Get-Acl -LiteralPath $Path;$r=@($a.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $f.Directory.FullName -cne $dir -or $a.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $sid -or $r.Count -ne 3 -or @($r.IdentityReference.Value|Select-Object -Unique).Count -ne 3 -or @($r|Where-Object{$_.IdentityReference.Value -notin $allowed -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl}).Count){throw 'Operational backup file ACL refused.'}
}
Assert-PrivateFile $marker;Assert-PrivateFile $plain
if([IO.File]::ReadAllText($marker) -cne "CUTOVER|$RunId|d1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07" -or (Get-FileHash -LiteralPath $plain).Hash -cne $PlainSha -or (Test-Path -LiteralPath $enc) -or (Test-Path -LiteralPath $round)){throw 'Operational backup inputs refused.'}
function Read-PinnedAst([string]$File,[string]$Hash){
 $f=Get-Item -LiteralPath $File
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $File).Hash -cne $Hash){throw 'Crypto implementation pin refused.'}
 $t=$null;$e=$null;$a=[System.Management.Automation.Language.Parser]::ParseFile($File,[ref]$t,[ref]$e)
 if($e.Count){throw 'Crypto parser refused.'};return $a
}
$readonly=Read-PinnedAst (Join-Path $PSScriptRoot 'RacBackupCryptoReadOnly.psm1') 'DD7508EA0540AE299D172B6474D4F17106809BD73219176C810D7277951A6E03'
$legacy=Read-PinnedAst (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1') 'F6ECC95F30C9BBE9D730A96E66EDB6814D530E90E1F162763DCF629B86B3BDC2'
foreach($n in @('Assert-RacReadOnlyKeyAcl','Get-RacBackupKeys')){
 $f=@($readonly.FindAll({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $n},$true))
 if($f.Count -ne 1){throw 'Read-only implementation anchor refused.'};. ([scriptblock]::Create($f[0].Extent.Text))
}
foreach($n in @('Test-RacFixedTimeEqual','Protect-RacBackupFile','Test-RacBackupEncryptedFile')){
 $f=@($legacy.FindAll({param($x)$x -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $n},$true))
 if($f.Count -ne 1){throw 'Legacy algorithm anchor refused.'};. ([scriptblock]::Create($f[0].Extent.Text))
}
Add-Type -AssemblyName System.Security
$keyDir=Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto';$keyPath=Join-Path $keyDir 'aes-hmac-key.dpapi'
$lease=$null
try{
 Assert-RacReadOnlyKeyAcl $keyDir $keyPath
 $lease=[IO.File]::Open($keyPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
 Assert-RacReadOnlyKeyAcl $keyDir $keyPath
 Protect-RacBackupFile -Source $plain -Destination $enc
 $actual=Test-RacBackupEncryptedFile -Path $enc -OriginalSha256 $PlainSha -RestoreDestination $round
 Assert-PrivateFile $enc;Assert-PrivateFile $round
 if($actual -cne $PlainSha -or (Get-FileHash -LiteralPath $round).Hash -cne $PlainSha){throw 'Operational backup roundtrip refused.'}
 "OPERATIONAL_CRYPTO_ROUNDTRIP_OK|$((Get-FileHash -LiteralPath $enc).Hash)"
}finally{if($lease){$lease.Dispose()}}