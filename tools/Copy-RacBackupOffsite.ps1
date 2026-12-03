[CmdletBinding(SupportsShouldProcess=$true, ConfirmImpact='Medium')]
param(
    [Parameter(Mandatory=$true)][ValidateNotNullOrEmpty()][string]$Destination,
    [string]$SourceDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'backups'),
    [switch]$All
)
$ErrorActionPreference = 'Stop'
$destinationPath = [IO.Path]::GetFullPath($Destination)
if ($destinationPath -notmatch '^\\\\') {
    $driveLetter = [IO.Path]::GetPathRoot($destinationPath).TrimEnd('\').TrimEnd(':')
    if ($driveLetter.Length -ne 1) { throw 'Destination must be a UNC share or a verified USB disk path.' }
    $partition = Get-Partition -DriveLetter $driveLetter -ErrorAction Stop
    $disk = Get-Disk -Number $partition.DiskNumber -ErrorAction Stop
    if ($disk.BusType -ne 'USB') { throw "Refusing local fixed disk '$driveLetter`:'. Detected bus type: $($disk.BusType). Use a UNC network share or USB disk." }
}
if (!(Test-Path -LiteralPath $destinationPath -PathType Container)) { throw "Offsite destination is not accessible: $destinationPath" }
if (!(Test-Path -LiteralPath $SourceDirectory -PathType Container)) { throw "Backup source directory not found: $SourceDirectory" }
$backupFiles = @(Get-ChildItem -LiteralPath $SourceDirectory -Filter '*.bak.enc' -File | Sort-Object LastWriteTime -Descending)
if (!$backupFiles.Count) { throw 'No encrypted .bak.enc files found.' }
if (!$All) { $backupFiles = @($backupFiles | Select-Object -First 1) }
$copyList = @()
foreach ($file in $backupFiles) {
    $sidecar = "$($file.FullName).sha256"
    if (!(Test-Path -LiteralPath $sidecar -PathType Leaf)) { throw "Missing SHA-256 sidecar for $($file.Name)" }
    $expected = (Get-Content -LiteralPath $sidecar -Raw).Trim()
    $actual = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    if ($expected -ne $actual) { throw "Source SHA-256 mismatch: $($file.Name)" }
    $copyList += [pscustomobject]@{ Source=$file.FullName; Name=$file.Name; Hash=$actual; Sidecar=$sidecar }
}
$targetDirectory = Join-Path $destinationPath 'RAC-Backups'
if (!(Test-Path -LiteralPath $targetDirectory)) { New-Item -ItemType Directory -Path $targetDirectory -Force | Out-Null }
foreach ($item in $copyList) {
    $targetFile = Join-Path $targetDirectory $item.Name
    $targetSidecar = "$targetFile.sha256"
    if ($PSCmdlet.ShouldProcess($targetFile, 'Copy encrypted RAC backup and verify SHA-256')) {
        Copy-Item -LiteralPath $item.Source -Destination $targetFile -Force
        Copy-Item -LiteralPath $item.Sidecar -Destination $targetSidecar -Force
        $targetHash = (Get-FileHash -LiteralPath $targetFile -Algorithm SHA256).Hash
        $targetExpected = (Get-Content -LiteralPath $targetSidecar -Raw).Trim()
        if ($targetHash -ne $item.Hash -or $targetExpected -ne $item.Hash) { throw "Offsite verification failed: $($item.Name)" }
        Write-Output "VERIFIED $($item.Name) SHA256=$targetHash"
    }
}
if ($PSCmdlet.ShouldProcess($targetDirectory, 'Write offsite transfer manifest')) {
    $manifest = [pscustomobject]@{ CreatedAt=(Get-Date).ToUniversalTime().ToString('o'); Computer=$env:COMPUTERNAME; Source='RAC encrypted backups'; Files=@($copyList | ForEach-Object { [pscustomobject]@{ Name=$_.Name; SHA256=$_.Hash } }) }
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $targetDirectory 'transfer-manifest.json') -Encoding UTF8
}
Write-Output "OFFSITE_COPY_VERIFIED count=$($copyList.Count) destination=$targetDirectory"
Write-Warning 'This script copies encrypted database backups only. Keep the recovery package and its password in separate secure locations.'
