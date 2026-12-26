#Requires -Version 5.1
Set-StrictMode -Version Latest
# Read-only DPAPI adapter. Never executes the legacy provisioning/ACL repair function.
function Assert-RacReadOnlyKeyAcl([string]$Directory,[string]$Path){
 $id=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
 $allowed=@($id,'S-1-5-18','S-1-5-32-544')
 $d=Get-Item -LiteralPath $Directory;$f=Get-Item -LiteralPath $Path
 if(!$d.PSIsContainer -or $f.PSIsContainer -or $f.Directory.FullName -cne $d.FullName -or
  ($d.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Read-only key path refused.'}
 $a=Get-Acl -LiteralPath $Directory;$r=@($a.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if(!$a.AreAccessRulesProtected -or !$a.AreAccessRulesCanonical -or $a.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $id -or $r.Count -ne 3 -or @($r.IdentityReference.Value|Select-Object -Unique).Count -ne 3 -or
  @($r|Where-Object{$_.IdentityReference.Value -notin $allowed -or $_.IsInherited -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl -or
    $_.InheritanceFlags -ne ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit) -or $_.PropagationFlags -ne [Security.AccessControl.PropagationFlags]::None}).Count){throw 'Read-only key directory ACL refused.'}
 $a=Get-Acl -LiteralPath $Path;$r=@($a.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 # Existing key inherits exactly the protected directory's three rules, no explicit ACE.
 if($a.AreAccessRulesProtected -or !$a.AreAccessRulesCanonical -or $a.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $id -or $r.Count -ne 3 -or @($r.IdentityReference.Value|Select-Object -Unique).Count -ne 3 -or
  @($r|Where-Object{$_.IdentityReference.Value -notin $allowed -or !$_.IsInherited -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl -or
    $_.InheritanceFlags -ne [Security.AccessControl.InheritanceFlags]::None -or $_.PropagationFlags -ne [Security.AccessControl.PropagationFlags]::None}).Count){throw 'Read-only key file ACL refused.'}
}
function Invoke-RacBackupCryptoReadOnly {
 [CmdletBinding()]
 param([Parameter(Mandatory)][ValidateSet('SourceDecrypt','FreshRoundtrip','SelfTest')][string]$Mode,
       [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$RunId,
       [Parameter(Mandatory)][ValidatePattern('\A[A-F0-9]{64}\z')][string]$ExpectedSha)
 if($PSVersionTable.PSVersion.Major -ne 5 -or $env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or [IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne 'C:\Users\Carlos Eduardo\AppData\Local'){throw 'Physical local PS5.1 required.'}
 $fixtureRoot='C:\Users\Carlos Eduardo\AppData\Local\RAC-Viso-Audit\Stage02-OperationalSql62'
 if((Split-Path -Parent $PSScriptRoot) -cne $fixtureRoot){throw 'Read-only adapter checkout refused.'}
 $dir=Join-Path $env:LOCALAPPDATA "RAC-Viso-OperationalFixture-$RunId"
 $marker=Join-Path $dir 'owner.marker'
 # Independently verify the fixture ACL even if called outside the helper.
 $fixtureInfo=Get-Item -LiteralPath $dir;$fixtureAcl=Get-Acl -LiteralPath $dir
 $fixtureOwner=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;$fixtureAllowed=@($fixtureOwner,'S-1-5-18','S-1-5-32-544')
 $fixtureRules=@($fixtureAcl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
 if(!$fixtureInfo.PSIsContainer -or ($fixtureInfo.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$fixtureAcl.AreAccessRulesProtected -or !$fixtureAcl.AreAccessRulesCanonical -or $fixtureAcl.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $fixtureOwner -or $fixtureRules.Count -ne 3 -or @($fixtureRules.IdentityReference.Value|Select-Object -Unique).Count -ne 3 -or
  @($fixtureRules|Where-Object{$_.IdentityReference.Value -notin $fixtureAllowed -or $_.IsInherited -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl -or $_.InheritanceFlags -ne ([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit) -or $_.PropagationFlags -ne [Security.AccessControl.PropagationFlags]::None}).Count){throw 'Adapter fixture ACL refused.'}
 function Assert-FixtureInput([string]$path){
  $f=Get-Item -LiteralPath $path;$a=Get-Acl -LiteralPath $path;$r=@($a.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
  if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $f.Directory.FullName -cne $dir -or $a.GetOwner([Security.Principal.SecurityIdentifier]).Value -cne $fixtureOwner -or $r.Count -ne 3 -or @($r.IdentityReference.Value|Select-Object -Unique).Count -ne 3 -or
   @($r|Where-Object{$_.IdentityReference.Value -notin $fixtureAllowed -or $_.AccessControlType -ne 'Allow' -or $_.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl}).Count){throw 'Adapter fixture input refused.'}
 }
 Assert-FixtureInput $marker
 $markerInfo=Get-Item -LiteralPath $marker
 if($markerInfo.PSIsContainer -or ($markerInfo.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($markerInfo.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or [IO.File]::ReadAllText($marker) -cne $RunId){throw 'Fixture marker refused.'}
 $cipher=Join-Path $PSScriptRoot 'RacBackupCrypto.psm1';$c=Get-Item -LiteralPath $cipher
 if($c.PSIsContainer -or ($c.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($c.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
  (Get-FileHash -LiteralPath $cipher).Hash -cne 'F6ECC95F30C9BBE9D730A96E66EDB6814D530E90E1F162763DCF629B86B3BDC2'){throw 'Legacy cipher source pin refused.'}
 # Execute only the three known exact function definitions from the byte-pinned
 # original, not its module code (which contains Get-RacBackupKeys provision/repair).
 $tokens=$null;$parseErrors=$null;$ast=[System.Management.Automation.Language.Parser]::ParseFile($cipher,[ref]$tokens,[ref]$parseErrors)
 if($parseErrors.Count){throw 'Legacy cipher AST refused.'}
 foreach($name in @('Test-RacFixedTimeEqual','Protect-RacBackupFile','Test-RacBackupEncryptedFile')){
  $found=@($ast.FindAll({param($node)$node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name},$false))
  if($found.Count -ne 1){throw 'Legacy cipher function anchor refused.'}
  . ([scriptblock]::Create($found[0].Extent.Text))
 }
 Add-Type -AssemblyName System.Security
 $keyDir=if($Mode -eq 'SelfTest'){$dir}else{Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto'}
 $keyPath=if($Mode -eq 'SelfTest'){Join-Path $keyDir 'synthetic.key.dpapi'}else{Join-Path $keyDir 'aes-hmac-key.dpapi'}
 $lease=$null;$syntheticCreated=$false
 # The only provider visible to the pinned crypto functions reads from a held,
 # read-only lease. No file write, creation, ACL modification or key export.
 function Get-RacBackupKeys {
  Assert-RacReadOnlyKeyAcl $keyDir $keyPath
  if($null -eq $lease -or !$lease.CanRead -or $lease.CanWrite -or $lease.Name -cne $keyPath -or $lease.Length -le 0 -or $lease.Length -gt 65536){throw 'Read-only key lease refused.'}
  $protected=$raw=$aesKey=$macKey=$null;$success=$false
  try {
   $protected=New-Object byte[] ([int]$lease.Length);$lease.Position=0;$offset=0
   while($offset -lt $protected.Length){$n=$lease.Read($protected,$offset,$protected.Length-$offset);if($n -le 0){throw 'Read-only key lease truncated.'};$offset+=$n}
   $raw=[Security.Cryptography.ProtectedData]::Unprotect($protected,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
   if($raw.Length -ne 64){throw 'Invalid existing backup key length.'}
   $aesKey=New-Object byte[] 32;$macKey=New-Object byte[] 32
   [Array]::Copy($raw,0,$aesKey,0,32);[Array]::Copy($raw,32,$macKey,0,32)
   $success=$true;return ,@($aesKey,$macKey)
  }finally{
   foreach($x in @($protected,$raw)){if($null -ne $x){[Array]::Clear($x,0,$x.Length)}}
   if(!$success){foreach($x in @($aesKey,$macKey)){if($null -ne $x){[Array]::Clear($x,0,$x.Length)}}}
  }
 }
 try{
  if($Mode -eq 'SelfTest'){
   # No operational key path is consulted in SelfTest; generate temporary,
   # independent protected synthetic bytes only in the owned fixture directory.
   if(Test-Path -LiteralPath $keyPath){throw 'Synthetic key collision.'}
   $raw=$protected=$rng=$stream=$null
   try{$raw=New-Object byte[] 64;$rng=[Security.Cryptography.RandomNumberGenerator]::Create();$rng.GetBytes($raw)
    $protected=[Security.Cryptography.ProtectedData]::Protect($raw,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    $stream=[IO.File]::Open($keyPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None);$syntheticCreated=$true;$stream.Write($protected,0,$protected.Length);$stream.Flush($true)
   }finally{if($stream){$stream.Dispose()};if($rng){$rng.Dispose()};foreach($x in @($raw,$protected)){if($null -ne $x){[Array]::Clear($x,0,$x.Length)}}}
  }
  Assert-RacReadOnlyKeyAcl $keyDir $keyPath
  $lease=[IO.File]::Open($keyPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
  Assert-RacReadOnlyKeyAcl $keyDir $keyPath
  if($Mode -eq 'SourceDecrypt'){
   $enc=Join-Path $dir 'copy.bak.enc';$plain=Join-Path $dir 'copy.bak'
   Assert-FixtureInput $enc
   if($ExpectedSha -cne '66211AA28D1E3108FCB09022828149ADAB533F5189D6592ABE15058B9657DAC6' -or (Get-FileHash -LiteralPath $enc).Hash -cne $ExpectedSha -or (Test-Path -LiteralPath $plain)){throw 'Source artifact refused.'}
   $actual=Test-RacBackupEncryptedFile -Path $enc -OriginalSha256 '' -RestoreDestination $plain
   if($actual -notmatch '\A[A-F0-9]{64}\z' -or (Get-FileHash -LiteralPath $plain).Hash -cne $actual){throw 'Source read-only decrypt proof refused.'}
  }elseif($Mode -eq 'FreshRoundtrip'){
   $plain=Join-Path $dir 'fresh.bak';$enc=Join-Path $dir 'fresh.bak.enc';$round=Join-Path $dir 'fresh.round.bak'
   Assert-FixtureInput $plain
   if((Get-FileHash -LiteralPath $plain).Hash -cne $ExpectedSha -or (Test-Path -LiteralPath $enc) -or (Test-Path -LiteralPath $round)){throw 'New fixture backup input refused.'}
   Protect-RacBackupFile -Source $plain -Destination $enc
   $actual=Test-RacBackupEncryptedFile -Path $enc -OriginalSha256 $ExpectedSha -RestoreDestination $round
   if($actual -cne $ExpectedSha -or (Get-FileHash -LiteralPath $round).Hash -cne $actual){throw 'Fresh read-only roundtrip proof refused.'}
  }else{
   $plain=Join-Path $dir 'synthetic.bin';$enc=Join-Path $dir 'synthetic.enc';$round=Join-Path $dir 'synthetic.round.bin';$tamper=Join-Path $dir 'synthetic.tampered.enc'
   Assert-FixtureInput $plain
   if((Get-Item -LiteralPath $plain).Length -ne 64 -or (Get-FileHash -LiteralPath $plain).Hash -cne $ExpectedSha -or (Test-Path -LiteralPath $enc) -or (Test-Path -LiteralPath $round) -or (Test-Path -LiteralPath $tamper)){throw 'Synthetic input refused.'}
   Protect-RacBackupFile -Source $plain -Destination $enc
   # Format: 16 IV + 80 CBC ciphertext (64 + PKCS7 block) + 32 HMAC.
   if((Get-Item -LiteralPath $enc).Length -ne 128){throw 'Legacy format proof refused.'}
   $actual=Test-RacBackupEncryptedFile -Path $enc -OriginalSha256 $ExpectedSha -RestoreDestination $round
   if($actual -cne $ExpectedSha -or (Get-FileHash -LiteralPath $round).Hash -cne $actual){throw 'Synthetic exact crypto roundtrip refused.'}
   [IO.File]::Copy($enc,$tamper,$false)
   $stream=[IO.File]::Open($tamper,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
   try{$stream.Position=18;$b=$stream.ReadByte();$stream.Position=18;$stream.WriteByte([byte]($b -bxor 1));$stream.Flush($true)}finally{$stream.Dispose()}
   $rejected=$false
   try{Test-RacBackupEncryptedFile -Path $tamper -OriginalSha256 $ExpectedSha|Out-Null}catch{if($_.Exception.Message -ceq 'Encrypted backup HMAC mismatch'){$rejected=$true}else{throw}}
   if(!$rejected){throw 'Tamper was not rejected.'}
   $lease.Dispose();$lease=$null
   # Negative ACL test exclusively modifies the generated synthetic key file,
   # removing inherited rules and leaving current user only, then requires rejection.
   $a=Get-Acl -LiteralPath $keyPath;$a.SetAccessRuleProtection($true,$false)
   foreach($rule in @($a.GetAccessRules($true,$false,[Security.Principal.SecurityIdentifier]))){$a.RemoveAccessRuleAll($rule)}
   $owner=[Security.Principal.WindowsIdentity]::GetCurrent().User
   $a.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($owner,'FullControl','None','None','Allow'));Set-Acl -LiteralPath $keyPath -AclObject $a
   $rejected=$false;try{Assert-RacReadOnlyKeyAcl $keyDir $keyPath}catch{if($_.Exception.Message -ceq 'Read-only key file ACL refused.'){$rejected=$true}else{throw}}
   if(!$rejected){throw 'ACL negative test was not rejected.'}
  }
  return $actual
 }finally{
  if($lease){$lease.Dispose()}
  if($syntheticCreated){
   # Test-only key path is fixed to the owned GUID directory; never remove real key.
   $f=Get-Item -LiteralPath $keyPath
   if($Mode -cne 'SelfTest' -or $f.Directory.FullName -cne $dir -or $f.Name -cne 'synthetic.key.dpapi' -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Synthetic key cleanup scope refused.'}
   Remove-Item -LiteralPath $keyPath -Force
  }
 }
}
Export-ModuleMember -Function Invoke-RacBackupCryptoReadOnly
