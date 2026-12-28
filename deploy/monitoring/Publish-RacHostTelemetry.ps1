param(
    [Parameter(Mandatory=$true)][string]$ToolDirectory,
    [Parameter(Mandatory=$true)][string]$MetricsDirectory,
    [Parameter(Mandatory=$true)][string]$DriveRoot
)
$ErrorActionPreference = 'Stop'
if ($DriveRoot -notmatch '^[A-Za-z]:\\$') { throw 'Local drive root required' }
if (-not [IO.Path]::IsPathRooted($ToolDirectory) -or -not [IO.Path]::IsPathRooted($MetricsDirectory)) {
    throw 'Explicit absolute directories required'
}
$dll = Join-Path $ToolDirectory 'RAC.HostTelemetry.dll'
if (-not (Test-Path -LiteralPath $dll -PathType Leaf) -or
    -not (Test-Path -LiteralPath $MetricsDirectory -PathType Container)) {
    throw 'Telemetry tool or metrics directory unavailable'
}
$document = (& dotnet $dll collect $DriveRoot | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($document)) { throw 'Host collection failed' }
$lines = @($document | & dotnet $dll prometheus)
if ($LASTEXITCODE -ne 0 -or $lines.Count -lt 4 -or $lines.Count -gt 7) { throw 'Host metrics unavailable' }
$destination=Join-Path $MetricsDirectory 'rac-host.prom'
$tmp=Join-Path $MetricsDirectory ('rac-host-'+[Guid]::NewGuid().ToString('N')+'.tmp')
try {
    [IO.File]::WriteAllText($tmp,(($lines -join "`n")+"`n"),[Text.UTF8Encoding]::new($false))
    if ([IO.File]::Exists($destination)) {
        [IO.File]::Replace($tmp,$destination,($destination+'.bak'))
    } else {
        [IO.File]::Move($tmp,$destination)
    }
} finally {
    if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) }
}
