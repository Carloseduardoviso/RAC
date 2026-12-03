[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'RacBackupCrypto.psm1') -Force
$fullPath = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $fullPath) { throw "Destination already exists; refusing overwrite: $fullPath" }
Export-RacBackupRecoveryPackage -Path $fullPath
if (!(Test-Path -LiteralPath $fullPath -PathType Leaf)) { throw 'Recovery package was not created' }
$hash = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash
Set-Content -LiteralPath "$fullPath.sha256" -Value $hash -Encoding ASCII
if ((Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash -ne $hash) { Remove-Item -LiteralPath $fullPath -Force; Remove-Item -LiteralPath "$fullPath.sha256" -Force; throw 'Recovery package SHA-256 verification failed' }
Write-Output "Recovery package SHA256: $hash"
