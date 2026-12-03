[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Package,
    [Parameter(Mandatory=$true)][string]$DestinationKeyPath
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1') -Force
$packagePath = [IO.Path]::GetFullPath($Package)
if (!(Test-Path -LiteralPath $packagePath -PathType Leaf)) { throw "Recovery package not found: $packagePath" }
$hashPath = "$packagePath.sha256"
if (!(Test-Path -LiteralPath $hashPath -PathType Leaf)) { throw 'Recovery package SHA-256 sidecar not found' }
$expectedHash = (Get-Content -LiteralPath $hashPath -Raw).Trim()
$actualHash = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash
if ($expectedHash -ne $actualHash) { throw 'Recovery package SHA-256 mismatch' }
if (Test-Path -LiteralPath $DestinationKeyPath) { throw "Destination key already exists; refusing overwrite: $DestinationKeyPath" }
$password = Read-Host 'Digite a senha do pacote de recuperacao' -AsSecureString
try {
    Restore-RacBackupRecoveryPackage -Path $packagePath -Password $password -DestinationKeyPath $DestinationKeyPath | Out-Null
    Write-Output "Recovery key restored and DPAPI-protected: $DestinationKeyPath"
}
finally { $password.Dispose() }
