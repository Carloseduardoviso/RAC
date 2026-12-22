function Test-RacFixedTimeEqual([byte[]]$Left,[byte[]]$Right) {
    if ($Left.Length -ne $Right.Length) { return $false }
    $difference=0
    for ($i=0; $i -lt $Left.Length; $i++) {
        $difference=$difference -bor ($Left[$i] -bxor $Right[$i])
    }
    return ($difference -eq 0)
}
Add-Type -AssemblyName System.Security
function Get-RacBackupKeys {
    $root = Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto'
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    $identity=[Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl=New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true,$false)
    foreach($sid in @($identity,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))){
        $rule=[Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow')
        $acl.AddAccessRule($rule)
    }
    if((Get-Item -LiteralPath $root).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Backup key directory is a reparse point'}
    $current=[IO.Directory]::GetAccessControl($root,[Security.AccessControl.AccessControlSections]::Access)
    if($current.GetSecurityDescriptorSddlForm('Access') -ne $acl.GetSecurityDescriptorSddlForm('Access')){
        $current.SetSecurityDescriptorSddlForm($acl.GetSecurityDescriptorSddlForm('Access'),[Security.AccessControl.AccessControlSections]::Access)
        [IO.Directory]::SetAccessControl($root,$current)
    }
    $keyPath = Join-Path $root 'aes-hmac-key.dpapi'
    $raw=$rng=$null; $owned=$false
    $tmp="$keyPath.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        if (-not (Test-Path -LiteralPath $keyPath)) {
            $raw=New-Object byte[] 64
            $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
            $rng.GetBytes($raw)
            $protected=[Security.Cryptography.ProtectedData]::Protect($raw,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
            $file=[IO.File]::Open($tmp,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None); $owned=$true; try {$file.Write($protected,0,$protected.Length);$file.Flush($true)} finally {$file.Dispose()}
            try {[IO.File]::Move($tmp,$keyPath);$owned=$false} catch [IO.IOException] {if(-not [IO.File]::Exists($keyPath)){throw}}
            [Array]::Clear($raw,0,$raw.Length)
        }
        $protected=[IO.File]::ReadAllBytes($keyPath)
        $raw=[Security.Cryptography.ProtectedData]::Unprotect($protected,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
        if ($raw.Length -ne 64) {throw 'Invalid RAC backup key length'}
        $aes=New-Object byte[] 32; $mac=New-Object byte[] 32
        [Array]::Copy($raw,0,$aes,0,32); [Array]::Copy($raw,32,$mac,0,32)
        return ,@($aes,$mac)
    } finally {
        if($null -ne $raw){[Array]::Clear($raw,0,$raw.Length)}
        if($null -ne $rng){$rng.Dispose()}
        if($owned -and (Test-Path -LiteralPath $tmp)){Remove-Item -LiteralPath $tmp -Force}
    }
}
function Protect-RacBackupFile([string]$Source,[string]$Destination) {
    $keys=$aesKey=$macKey=$aes=$input=$output=$crypto=$encryptor=$hmac=$stream=$out=$null
    $owned=$false; $tmp="$Destination.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $keys=Get-RacBackupKeys; $aesKey=$keys[0]; $macKey=$keys[1]
        $aes=[Security.Cryptography.Aes]::Create(); $aes.KeySize=256; $aes.Mode='CBC'; $aes.Padding='PKCS7'; $aes.Key=$aesKey; $aes.GenerateIV()
        $input=[IO.File]::OpenRead($Source); $output=[IO.File]::Open($tmp,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        $owned=$true; $output.Write($aes.IV,0,$aes.IV.Length); $encryptor=$aes.CreateEncryptor()
        $crypto=New-Object Security.Cryptography.CryptoStream($output,$encryptor,[Security.Cryptography.CryptoStreamMode]::Write)
        $input.CopyTo($crypto); $crypto.FlushFinalBlock(); $crypto.Dispose(); $output.Dispose(); $input.Dispose()
        $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey); $stream=[IO.File]::OpenRead($tmp); $tag=$hmac.ComputeHash($stream); $stream.Dispose()
        $out=[IO.File]::Open($tmp,[IO.FileMode]::Append); $out.Write($tag,0,$tag.Length); $out.Dispose()
        [IO.File]::Move($tmp,$Destination);$owned=$false
    } finally {
        foreach($resource in @($crypto,$out,$stream,$output,$input,$encryptor,$hmac,$aes)){if($null -ne $resource){$resource.Dispose()}}
        foreach($key in @($aesKey,$macKey)){if($null -ne $key){[Array]::Clear($key,0,$key.Length)}}
        if($owned -and (Test-Path -LiteralPath $tmp)){Remove-Item -LiteralPath $tmp -Force}
    }
}
function Test-RacBackupEncryptedFile([string]$Path,[string]$OriginalSha256,[string]$RestoreDestination = "") {
    $ErrorActionPreference='Stop'
    $stream=$hmac=$aesKey=$macKey=$aes=$out=$crypto=$decryptor=$null
    $owned=$false
    $tmp="$Path.verify.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $keys=Get-RacBackupKeys; $aesKey=$keys[0]; $macKey=$keys[1]
        $stream=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        $length=$stream.Length
        if($length -lt 64 -or (($length-48)%16) -ne 0){throw 'Invalid encrypted backup length'}
        $iv=New-Object byte[] 16
        if($stream.Read($iv,0,16) -ne 16){throw 'Truncated IV'}
        $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey)
        $stream.Position=0; $buffer=New-Object byte[] 65536; $remaining=$length-32
        while($remaining -gt 0){$n=$stream.Read($buffer,0,[Math]::Min($buffer.Length,$remaining));if($n -le 0){throw 'Encrypted backup truncated'};$hmac.TransformBlock($buffer,0,$n,$buffer,0)|Out-Null;$remaining-=$n}
        $hmac.TransformFinalBlock([byte[]]@(),0,0)|Out-Null
        $tag=New-Object byte[] 32
        if($stream.Read($tag,0,32) -ne 32 -or !(Test-RacFixedTimeEqual $tag $hmac.Hash)){throw 'Encrypted backup HMAC mismatch'}
        $stream.Position=16; $remaining=$length-48
        $aes=[Security.Cryptography.Aes]::Create();$aes.Key=$aesKey;$aes.IV=$iv;$aes.Mode='CBC';$aes.Padding='PKCS7'
        $out=[IO.File]::Open($tmp,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None);$owned=$true
        $decryptor=$aes.CreateDecryptor()
        $crypto=New-Object Security.Cryptography.CryptoStream($out,$decryptor,[Security.Cryptography.CryptoStreamMode]::Write)
        while($remaining -gt 0){$n=$stream.Read($buffer,0,[Math]::Min($buffer.Length,$remaining));if($n -le 0){throw 'Ciphertext truncated'};$crypto.Write($buffer,0,$n);$remaining-=$n}
        $crypto.FlushFinalBlock();$crypto.Dispose();$crypto=$null;$out.Dispose();$out=$null
        $actual=(Get-FileHash -LiteralPath $tmp -Algorithm SHA256).Hash
        if($OriginalSha256 -and $actual -ne $OriginalSha256){throw 'Decrypted backup SHA256 mismatch'}
        if($RestoreDestination){[IO.File]::Copy($tmp,$RestoreDestination,$false)}
        return $actual
    } finally {
        foreach($resource in @($crypto,$out,$decryptor,$aes,$hmac,$stream)){if($null -ne $resource){try{$resource.Dispose()}catch{Write-Warning 'Backup verification resource cleanup failed'}}}
        foreach($key in @($aesKey,$macKey)){if($null -ne $key){[Array]::Clear($key,0,$key.Length)}}
        if($owned -and (Test-Path -LiteralPath $tmp)){Remove-Item -LiteralPath $tmp -Force}
    }
}
Export-ModuleMember -Function Protect-RacBackupFile,Test-RacBackupEncryptedFile

function Convert-RacSecureStringToBytes([Security.SecureString]$Secure) {
    $ptr=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { $plain=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr); return [Text.Encoding]::UTF8.GetBytes($plain) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}
function New-RacRecoveryPackage([string]$Path,[Security.SecureString]$Password) {
    $keys=$raw=$pass=$derived=$aesKey=$macKey=$rng=$kdf=$aes=$encryptor=$hmac=$null
    try {
    $keys=Get-RacBackupKeys; $raw=[byte[]]($keys[0]+$keys[1]); $pass=Convert-RacSecureStringToBytes $Password
    $salt=New-Object byte[] 16; $rng=[Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($salt); $rng.Dispose()
    $iterations=600000; $kdf=New-Object Security.Cryptography.Rfc2898DeriveBytes($pass,$salt,$iterations); $derived=$kdf.GetBytes(64); $kdf.Dispose()
    $aesKey=$derived[0..31]; $macKey=$derived[32..63]; $aes=[Security.Cryptography.Aes]::Create(); $aes.KeySize=256; $aes.Mode='CBC'; $aes.Padding='PKCS7'; $aes.Key=$aesKey; $aes.GenerateIV()
    $encryptor=$aes.CreateEncryptor(); $cipher=$encryptor.TransformFinalBlock($raw,0,$raw.Length); $encryptor.Dispose()
    $header=[Text.Encoding]::ASCII.GetBytes('RACKEY01'); $iterBytes=[BitConverter]::GetBytes([int]$iterations); $payload=[byte[]]($header+$iterBytes+$salt+$aes.IV+$cipher)
    $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey); $tag=$hmac.ComputeHash($payload); $hmac.Dispose(); $package=[byte[]]($payload+$tag)
    $parent=Split-Path -Parent $Path; if(!(Test-Path $parent)){New-Item -ItemType Directory -Path $parent -Force|Out-Null}; $output=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None); try {$output.Write($package,0,$package.Length)} finally {$output.Dispose()}
    } finally {
        foreach ($secret in @($raw,$pass,$derived,$aesKey,$macKey)) {if($null -ne $secret){[Array]::Clear($secret,0,$secret.Length)}}
        if($null -ne $keys){foreach($key in $keys){[Array]::Clear($key,0,$key.Length)}}
        foreach ($resource in @($rng,$kdf,$aes,$encryptor,$hmac)){if($null -ne $resource){$resource.Dispose()}}
    }
}
function Test-RacRecoveryPackage([string]$Path,[Security.SecureString]$Password) {
    $bytes=[IO.File]::ReadAllBytes($Path); if($bytes.Length -lt 120){throw 'Recovery package truncated'}
    $header=[Text.Encoding]::ASCII.GetString($bytes,0,8); if($header -ne 'RACKEY01'){throw 'Invalid recovery package format'}
    $iterations=[BitConverter]::ToInt32($bytes,8); if($iterations -lt 300000 -or $iterations -gt 2000000){throw 'Invalid KDF work factor'}
    $salt=New-Object byte[] 16;[Array]::Copy($bytes,12,$salt,0,16);$iv=New-Object byte[] 16;[Array]::Copy($bytes,28,$iv,0,16)
    $cipherLength=$bytes.Length-8-4-16-16-32; if($cipherLength -ne 80){throw 'Invalid wrapped key payload length'}
    $pass=$derived=$aesKey=$macKey=$raw=$current=$currentRaw=$kdf=$hmac=$aes=$decryptor=$null
    try {
    $pass=Convert-RacSecureStringToBytes $Password;$kdf=New-Object Security.Cryptography.Rfc2898DeriveBytes($pass,$salt,$iterations);$derived=$kdf.GetBytes(64);$kdf.Dispose();$aesKey=$derived[0..31];$macKey=$derived[32..63]
    $payloadLength=$bytes.Length-32;$payload=New-Object byte[] $payloadLength;[Array]::Copy($bytes,0,$payload,0,$payloadLength);$tag=New-Object byte[] 32;[Array]::Copy($bytes,$payloadLength,$tag,0,32)
    $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey);$expected=$hmac.ComputeHash($payload);$hmac.Dispose();if(!(Test-RacFixedTimeEqual $tag $expected)){throw 'Recovery package password invalid or file tampered'}
    $cipher=New-Object byte[] $cipherLength;[Array]::Copy($bytes,44,$cipher,0,$cipherLength);$aes=[Security.Cryptography.Aes]::Create();$aes.Key=$aesKey;$aes.IV=$iv;$aes.Mode='CBC';$aes.Padding='PKCS7';$decryptor=$aes.CreateDecryptor();$raw=$decryptor.TransformFinalBlock($cipher,0,$cipher.Length);$decryptor.Dispose();$aes.Dispose()
    if($raw.Length -ne 64){throw 'Recovered key material has invalid length'}
    $current=Get-RacBackupKeys; $currentRaw=[byte[]]($current[0]+$current[1]); $ok=(Test-RacFixedTimeEqual $raw $currentRaw); [Array]::Clear($currentRaw,0,$currentRaw.Length)

    if(!$ok){throw 'Recovery package key does not match current backup key'};return $true
    } finally {
        foreach($secret in @($raw,$pass,$derived,$aesKey,$macKey,$currentRaw)){if($null -ne $secret){[Array]::Clear($secret,0,$secret.Length)}}
        if($null -ne $current){foreach($key in $current){[Array]::Clear($key,0,$key.Length)}}
        foreach($resource in @($decryptor,$aes,$hmac,$kdf)){if($null -ne $resource){$resource.Dispose()}}
    }
}
function Export-RacBackupRecoveryPackage([string]$Path) {
    $p1=Read-Host 'Digite uma senha forte para o pacote de recuperacao' -AsSecureString
    $p2=Read-Host 'Confirme a senha' -AsSecureString
    $b1=Convert-RacSecureStringToBytes $p1;$b2=Convert-RacSecureStringToBytes $p2
    try {if(!(Test-RacFixedTimeEqual $b1 $b2)){throw 'As senhas nao conferem'};if($b1.Length -lt 16){throw 'Use uma senha de pelo menos 16 bytes UTF-8'};New-RacRecoveryPackage -Path $Path -Password $p1;if(!(Test-RacRecoveryPackage -Path $Path -Password $p1)){throw 'Recovery package validation failed'};Write-Output "Recovery package created and validated: $Path"}
    finally {[Array]::Clear($b1,0,$b1.Length);[Array]::Clear($b2,0,$b2.Length);$p1.Dispose();$p2.Dispose()}
}
Export-ModuleMember -Function Protect-RacBackupFile,Test-RacBackupEncryptedFile,Export-RacBackupRecoveryPackage,Test-RacRecoveryPackage,New-RacRecoveryPackage

function Restore-RacBackupRecoveryPackage([string]$Path,[Security.SecureString]$Password,[string]$DestinationKeyPath) {
    if (Test-Path -LiteralPath $DestinationKeyPath) { throw "Refusing to overwrite existing key: $DestinationKeyPath" }
    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt 156) { throw 'Recovery package truncated' }
    if ([Text.Encoding]::ASCII.GetString($bytes,0,8) -ne 'RACKEY01') { throw 'Invalid recovery package format' }
    $iterations = [BitConverter]::ToInt32($bytes,8)
    if ($iterations -lt 300000 -or $iterations -gt 2000000) { throw 'Invalid KDF work factor' }
    $salt = New-Object byte[] 16; [Array]::Copy($bytes,12,$salt,0,16)
    $iv = New-Object byte[] 16; [Array]::Copy($bytes,28,$iv,0,16)
    $cipherLength = $bytes.Length - 8 - 4 - 16 - 16 - 32
    if ($cipherLength -ne 80) { throw 'Invalid wrapped key payload length' }
    $pass=$derived=$aesKey=$macKey=$raw=$kdf=$hmac=$aes=$decryptor=$null
    try {
    $pass = Convert-RacSecureStringToBytes $Password
    $kdf = New-Object Security.Cryptography.Rfc2898DeriveBytes($pass,$salt,$iterations)
    $derived = $kdf.GetBytes(64); $kdf.Dispose()
    $aesKey = $derived[0..31]; $macKey = $derived[32..63]
    $payloadLength = $bytes.Length - 32
    $payload = New-Object byte[] $payloadLength; [Array]::Copy($bytes,0,$payload,0,$payloadLength)
    $tag = New-Object byte[] 32; [Array]::Copy($bytes,$payloadLength,$tag,0,32)
    $hmac = New-Object Security.Cryptography.HMACSHA256(,$macKey)
    $expected = $hmac.ComputeHash($payload); $hmac.Dispose()
    if (!(Test-RacFixedTimeEqual $tag $expected)) { throw 'Recovery package password invalid or file tampered' }
    $cipher = New-Object byte[] $cipherLength; [Array]::Copy($bytes,44,$cipher,0,$cipherLength)
    $aes = [Security.Cryptography.Aes]::Create(); $aes.Key = $aesKey; $aes.IV = $iv; $aes.Mode = 'CBC'; $aes.Padding = 'PKCS7'
    $decryptor = $aes.CreateDecryptor(); $raw = $decryptor.TransformFinalBlock($cipher,0,$cipher.Length); $decryptor.Dispose(); $aes.Dispose()
    if ($raw.Length -ne 64) { throw 'Recovered key material has invalid length' }
    $protected = [Security.Cryptography.ProtectedData]::Protect($raw,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    $parent = Split-Path -Parent $DestinationKeyPath
    if (!(Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $output=[IO.File]::Open($DestinationKeyPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None); try { $output.Write($protected,0,$protected.Length) } finally { $output.Dispose() }
    return $DestinationKeyPath
    } finally {
        foreach ($secret in @($raw,$pass,$derived,$aesKey,$macKey)) { if ($null -ne $secret) { [Array]::Clear($secret,0,$secret.Length) } }
        foreach ($resource in @($decryptor,$aes,$hmac,$kdf)) { if ($null -ne $resource) { $resource.Dispose() } }
    }
}

Export-ModuleMember -Function Protect-RacBackupFile,Test-RacBackupEncryptedFile,Export-RacBackupRecoveryPackage,Test-RacRecoveryPackage,New-RacRecoveryPackage,Restore-RacBackupRecoveryPackage
