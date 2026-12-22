[CmdletBinding()]
param([switch]$Execute)
$ErrorActionPreference='Stop'
if(-not $Execute){throw 'Explicit -Execute required for isolated container drill.'}
$runner=Join-Path $PSScriptRoot 'Invoke-RacAlertmanagerDeliveryIsolation.ps1'
if(-not (Test-Path -LiteralPath $runner)){throw 'Isolated delivery runner missing.'}
$result=& $runner -Execute
if($result.Scope -ne 'SYNTHETIC_INTERNAL_ONLY' -or $result.OperationalHomologation -ne $false -or
   $result.FiringDelivered -ne $true -or $result.ResolvedDelivered -ne $true -or
   $result.UnrelatedAlertDiscarded -ne $true -or $result.CleanupVerified -ne $true){
    throw 'Isolated delivery evidence did not meet expected criteria.'
}
$result | ConvertTo-Json -Compress
Write-Output 'SYNTHETIC_ALERT_DELIVERY_OK'
