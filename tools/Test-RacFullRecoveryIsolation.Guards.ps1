#Requires -Version 5.1
$ErrorActionPreference='Stop'
$runner=Join-Path $PSScriptRoot 'Test-RacFullRecoveryIsolation.ps1'
$script:dockerCalls=0
# The guard suite never starts Docker. Any attempted Docker operation is failure.
function docker { $script:dockerCalls++; throw 'UNEXPECTED_DOCKER' }
function Assert-Case([bool]$condition,[string]$name) {
 if(!$condition){throw "FAIL $name"}
 Write-Host "PASS $name"
}
function Assert-Rejected([scriptblock]$operation,[string]$expected) {
 $rejected=$false
 try { & $operation | Out-Null } catch { $rejected=$_.Exception.Message -match $expected }
 Assert-Case $rejected $expected
}
$plan=& $runner
Assert-Case ($plan.Mode -eq 'PLAN_ONLY' -and !$plan.RealOrders -and !$plan.TestnetOrders) 'default is plan only'
Assert-Case ($plan.Schema -eq '30d8e9ab0c19d1fde29be2692b26fd3c9d674b00' -and $plan.Api -match '^sha256:' -and $plan.Web -match '^sha256:') 'pinned image/schema plan'
Assert-Rejected { & $runner -Execute } 'Reviewed schema'
Assert-Rejected { & $runner -Execute -SchemaSqlPath 'nonexistent.sql' -SchemaSha256 'bad' } 'Reviewed schema'
$fake=New-TemporaryFile
try {
 'SELECT 1;' | Set-Content -LiteralPath $fake.FullName
 $hash=(Get-FileHash -LiteralPath $fake.FullName).Hash
 Assert-Rejected { & $runner -Execute -SchemaSqlPath $fake.FullName -SchemaSha256 $hash } 'Schema file rejected'
 ('-- synthetic filler' + ('x'*1500) + [Environment]::NewLine + ':CONNECT bad') | Set-Content -LiteralPath $fake.FullName
 $hash=(Get-FileHash -LiteralPath $fake.FullName).Hash
 Assert-Rejected { & $runner -Execute -SchemaSqlPath $fake.FullName -SchemaSha256 ('A'*64) } 'Schema file rejected'
 Assert-Rejected { & $runner -Execute -SchemaSqlPath $fake.FullName -SchemaSha256 $hash } 'sqlcmd meta-command'
 ('-- synthetic filler' + ('x'*1500)) | Set-Content -LiteralPath $fake.FullName
 $hash=(Get-FileHash -LiteralPath $fake.FullName).Hash
 Assert-Rejected { & $runner -Execute -SchemaSqlPath $fake.FullName -SchemaSha256 $hash } 'reviewed pinned artifact'
} finally { Remove-Item -LiteralPath $fake.FullName }
Assert-Case ($script:dockerCalls -eq 0) 'zero Docker calls'
