Add-Type -AssemblyName System.Security
function Get-RacBackupKeys {
    $root = Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto'
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    $keyPath = Join-Path $root 'aes-hmac-key.dpapi'
    if (-not (Test-Path -LiteralPath $keyPath)) {
        $aes = New-Object byte[] 32; $mac = New-Object byte[] 32
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($aes); $rng.GetBytes($mac); $rng.Dispose()
        $raw = $aes + $mac
        $protected = [Security.Cryptography.ProtectedData]::Protect($raw,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
        [IO.File]::WriteAllBytes($keyPath,$protected)
        [Array]::Clear($raw,0,$raw.Length)
    }
    $protected = [IO.File]::ReadAllBytes($keyPath)
    $raw = [Security.Cryptography.ProtectedData]::Unprotect($protected,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    if ($raw.Length -ne 64) { throw 'Invalid RAC backup key length' }
    return ,@($raw[0..31],$raw[32..63])
}
function Protect-RacBackupFile([string]$Source,[string]$Destination) {
    $keys = Get-RacBackupKeys; $aesKey=$keys[0]; $macKey=$keys[1]
    $aes=[Security.Cryptography.Aes]::Create(); $aes.KeySize=256; $aes.Mode=[Security.Cryptography.CipherMode]::CBC; $aes.Padding=[Security.Cryptography.PaddingMode]::PKCS7; $aes.Key=$aesKey; $aes.GenerateIV()
    $tmp="$Destination.tmp"; $input=[IO.File]::OpenRead($Source); $output=[IO.File]::Create($tmp)
    try {
        $output.Write($aes.IV,0,$aes.IV.Length); $crypto=New-Object Security.Cryptography.CryptoStream($output,$aes.CreateEncryptor(),[Security.Cryptography.CryptoStreamMode]::Write)
        $input.CopyTo($crypto); $crypto.FlushFinalBlock(); $crypto.Dispose(); $output.Dispose(); $input.Dispose()
        $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey); $stream=[IO.File]::OpenRead($tmp); $tag=$hmac.ComputeHash($stream); $stream.Dispose(); $hmac.Dispose()
        $out=[IO.File]::Open($tmp,[IO.FileMode]::Append); $out.Write($tag,0,$tag.Length); $out.Dispose(); Move-Item -LiteralPath $tmp -Destination $Destination -Force
    } finally { if(!$input.SafeFileHandle.IsClosed){$input.Dispose()}; if(!$output.SafeFileHandle.IsClosed){$output.Dispose()}; if(Test-Path $tmp){Remove-Item $tmp -Force}; $aes.Dispose(); [Array]::Clear($aesKey,0,$aesKey.Length); [Array]::Clear($macKey,0,$macKey.Length) }
}
function Test-RacBackupEncryptedFile([string]$Path,[string]$OriginalSha256) {
    $keys=Get-RacBackupKeys; $aesKey=$keys[0]; $macKey=$keys[1]; $length=(Get-Item -LiteralPath $Path).Length
    if($length -lt 64){throw 'Encrypted backup file too short'}
    $stream=[IO.File]::OpenRead($Path); $iv=New-Object byte[] 16; [void]$stream.Read($iv,0,16); $cipherLength=$length-48; $cipherHashStream=$stream
    $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey); $stream.Position=0; $buffer=New-Object byte[] 65536; $remaining=$length-32
    while($remaining -gt 0){$n=$stream.Read($buffer,0,[Math]::Min($buffer.Length,$remaining));if($n -le 0){throw 'Encrypted backup truncated'};$hmac.TransformBlock($buffer,0,$n,$buffer,0)|Out-Null;$remaining-=$n};$hmac.TransformFinalBlock([byte[]]@(),0,0)|Out-Null;$expected=$hmac.Hash
    $stream.Position=$length-32; $tag=New-Object byte[] 32; [void]$stream.Read($tag,0,32); if([Convert]::ToBase64String($tag) -ne [Convert]::ToBase64String($expected)){throw 'Encrypted backup HMAC mismatch'}
    $stream.Dispose(); $hmac.Dispose()
    $tmp="$Path.verify.tmp"; $input=[IO.File]::OpenRead($Path);$input.Position=16;$remaining=$cipherLength;$aes=[Security.Cryptography.Aes]::Create();$aes.Key=$aesKey;$aes.IV=$iv;$aes.Mode='CBC';$aes.Padding='PKCS7';$out=[IO.File]::Create($tmp);$crypto=New-Object Security.Cryptography.CryptoStream($out,$aes.CreateDecryptor(),[Security.Cryptography.CryptoStreamMode]::Write)
    try{$buffer=New-Object byte[] 65536;while($remaining -gt 0){$n=$input.Read($buffer,0,[Math]::Min($buffer.Length,$remaining));if($n -le 0){throw 'Ciphertext truncated'};$crypto.Write($buffer,0,$n);$remaining-=$n};$crypto.FlushFinalBlock();$crypto.Dispose();$out.Dispose();$input.Dispose();$actual=(Get-FileHash -LiteralPath $tmp -Algorithm SHA256).Hash;if($actual -ne $OriginalSha256){throw 'Decrypted backup SHA256 mismatch'};return $actual} finally {if(!$input.SafeFileHandle.IsClosed){$input.Dispose()};if(!$out.SafeFileHandle.IsClosed){$out.Dispose()};if(Test-Path $tmp){Remove-Item $tmp -Force};$aes.Dispose();[Array]::Clear($aesKey,0,$aesKey.Length);[Array]::Clear($macKey,0,$macKey.Length)}
}
Export-ModuleMember -Function Protect-RacBackupFile,Test-RacBackupEncryptedFile

function Convert-RacSecureStringToBytes([Security.SecureString]$Secure) {
    $ptr=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { $plain=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr); return [Text.Encoding]::UTF8.GetBytes($plain) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}
function New-RacRecoveryPackage([string]$Path,[Security.SecureString]$Password) {
    $keys=Get-RacBackupKeys; $raw=[byte[]]($keys[0]+$keys[1]); $pass=Convert-RacSecureStringToBytes $Password
    $salt=New-Object byte[] 16; $rng=[Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($salt); $rng.Dispose()
    $iterations=600000; $kdf=New-Object Security.Cryptography.Rfc2898DeriveBytes($pass,$salt,$iterations); $derived=$kdf.GetBytes(64); $kdf.Dispose()
    $aesKey=$derived[0..31]; $macKey=$derived[32..63]; $aes=[Security.Cryptography.Aes]::Create(); $aes.KeySize=256; $aes.Mode='CBC'; $aes.Padding='PKCS7'; $aes.Key=$aesKey; $aes.GenerateIV()
    $encryptor=$aes.CreateEncryptor(); $cipher=$encryptor.TransformFinalBlock($raw,0,$raw.Length); $encryptor.Dispose()
    $header=[Text.Encoding]::ASCII.GetBytes('RACKEY01'); $iterBytes=[BitConverter]::GetBytes([int]$iterations); $payload=[byte[]]($header+$iterBytes+$salt+$aes.IV+$cipher)
    $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey); $tag=$hmac.ComputeHash($payload); $hmac.Dispose(); $package=[byte[]]($payload+$tag)
    $parent=Split-Path -Parent $Path; if(!(Test-Path $parent)){New-Item -ItemType Directory -Path $parent -Force|Out-Null}; [IO.File]::WriteAllBytes($Path,$package)
    [Array]::Clear($raw,0,$raw.Length);[Array]::Clear($pass,0,$pass.Length);[Array]::Clear($derived,0,$derived.Length);[Array]::Clear($aesKey,0,$aesKey.Length);[Array]::Clear($macKey,0,$macKey.Length);$aes.Dispose()
}
function Test-RacRecoveryPackage([string]$Path,[Security.SecureString]$Password) {
    $bytes=[IO.File]::ReadAllBytes($Path); if($bytes.Length -lt 120){throw 'Recovery package truncated'}
    $header=[Text.Encoding]::ASCII.GetString($bytes,0,8); if($header -ne 'RACKEY01'){throw 'Invalid recovery package format'}
    $iterations=[BitConverter]::ToInt32($bytes,8); if($iterations -lt 300000 -or $iterations -gt 2000000){throw 'Invalid KDF work factor'}
    $salt=New-Object byte[] 16;[Array]::Copy($bytes,12,$salt,0,16);$iv=New-Object byte[] 16;[Array]::Copy($bytes,28,$iv,0,16)
    $cipherLength=$bytes.Length-8-4-16-16-32; if($cipherLength -ne 80){throw 'Invalid wrapped key payload length'}
    $pass=Convert-RacSecureStringToBytes $Password;$kdf=New-Object Security.Cryptography.Rfc2898DeriveBytes($pass,$salt,$iterations);$derived=$kdf.GetBytes(64);$kdf.Dispose();$aesKey=$derived[0..31];$macKey=$derived[32..63]
    $payloadLength=$bytes.Length-32;$payload=New-Object byte[] $payloadLength;[Array]::Copy($bytes,0,$payload,0,$payloadLength);$tag=New-Object byte[] 32;[Array]::Copy($bytes,$payloadLength,$tag,0,32)
    $hmac=New-Object Security.Cryptography.HMACSHA256(,$macKey);$expected=$hmac.ComputeHash($payload);$hmac.Dispose();if([Convert]::ToBase64String($tag) -ne [Convert]::ToBase64String($expected)){throw 'Recovery package password invalid or file tampered'}
    $cipher=New-Object byte[] $cipherLength;[Array]::Copy($bytes,44,$cipher,0,$cipherLength);$aes=[Security.Cryptography.Aes]::Create();$aes.Key=$aesKey;$aes.IV=$iv;$aes.Mode='CBC';$aes.Padding='PKCS7';$decryptor=$aes.CreateDecryptor();$raw=$decryptor.TransformFinalBlock($cipher,0,$cipher.Length);$decryptor.Dispose();$aes.Dispose()
    if($raw.Length -ne 64){throw 'Recovered key material has invalid length'}
    $protected=[Security.Cryptography.ProtectedData]::Protect($raw,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser);$keyPath=Join-Path (Join-Path $env:LOCALAPPDATA 'RAC-Isolated\backup-crypto') 'recovery-test.dpapi';[IO.File]::WriteAllBytes($keyPath,$protected)
    $check=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyPath),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser);$ok=([Convert]::ToBase64String($check) -eq [Convert]::ToBase64String((Get-RacBackupKeys)[0]+(Get-RacBackupKeys)[1]));Remove-Item $keyPath -Force
    [Array]::Clear($raw,0,$raw.Length);[Array]::Clear($check,0,$check.Length);[Array]::Clear($pass,0,$pass.Length);[Array]::Clear($derived,0,$derived.Length);[Array]::Clear($aesKey,0,$aesKey.Length);[Array]::Clear($macKey,0,$macKey.Length)
    if(!$ok){throw 'Recovery package key does not match current backup key'};return $true
}
function Export-RacBackupRecoveryPackage([string]$Path) {
    $p1=Read-Host 'Digite uma senha forte para o pacote de recuperacao' -AsSecureString
    $p2=Read-Host 'Confirme a senha' -AsSecureString
    $b1=Convert-RacSecureStringToBytes $p1;$b2=Convert-RacSecureStringToBytes $p2
    try {if([Convert]::ToBase64String($b1) -ne [Convert]::ToBase64String($b2)){throw 'As senhas nao conferem'};if($b1.Length -lt 16){throw 'Use uma senha de pelo menos 16 bytes UTF-8'};New-RacRecoveryPackage -Path $Path -Password $p1;if(!(Test-RacRecoveryPackage -Path $Path -Password $p1)){throw 'Recovery package validation failed'};Write-Output "Recovery package created and validated: $Path"}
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
    $pass = Convert-RacSecureStringToBytes $Password
    $kdf = New-Object Security.Cryptography.Rfc2898DeriveBytes($pass,$salt,$iterations)
    $derived = $kdf.GetBytes(64); $kdf.Dispose()
    $aesKey = $derived[0..31]; $macKey = $derived[32..63]
    $payloadLength = $bytes.Length - 32
    $payload = New-Object byte[] $payloadLength; [Array]::Copy($bytes,0,$payload,0,$payloadLength)
    $tag = New-Object byte[] 32; [Array]::Copy($bytes,$payloadLength,$tag,0,32)
    $hmac = New-Object Security.Cryptography.HMACSHA256(,$macKey)
    $expected = $hmac.ComputeHash($payload); $hmac.Dispose()
    if ([Convert]::ToBase64String($tag) -ne [Convert]::ToBase64String($expected)) { throw 'Recovery package password invalid or file tampered' }
    $cipher = New-Object byte[] $cipherLength; [Array]::Copy($bytes,44,$cipher,0,$cipherLength)
    $aes = [Security.Cryptography.Aes]::Create(); $aes.Key = $aesKey; $aes.IV = $iv; $aes.Mode = 'CBC'; $aes.Padding = 'PKCS7'
    $decryptor = $aes.CreateDecryptor(); $raw = $decryptor.TransformFinalBlock($cipher,0,$cipher.Length); $decryptor.Dispose(); $aes.Dispose()
    if ($raw.Length -ne 64) { throw 'Recovered key material has invalid length' }
    $protected = [Security.Cryptography.ProtectedData]::Protect($raw,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    $parent = Split-Path -Parent $DestinationKeyPath
    if (!(Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    [IO.File]::WriteAllBytes($DestinationKeyPath,$protected)
    [Array]::Clear($raw,0,$raw.Length); [Array]::Clear($pass,0,$pass.Length)
    [Array]::Clear($derived,0,$derived.Length); [Array]::Clear($aesKey,0,$aesKey.Length); [Array]::Clear($macKey,0,$macKey.Length)
    return $DestinationKeyPath
}

Export-ModuleMember -Function Protect-RacBackupFile,Test-RacBackupEncryptedFile,Export-RacBackupRecoveryPackage,Test-RacRecoveryPackage,New-RacRecoveryPackage,Restore-RacBackupRecoveryPackage
