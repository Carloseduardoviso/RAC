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

