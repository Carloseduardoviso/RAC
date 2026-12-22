[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][string]$ExpectedApiImage,
 [Parameter(Mandatory=$true)][string]$ExpectedKeyVolume,
 [Parameter(Mandatory=$true)][string]$ExpectedSqlTlsVolume,
 [Parameter(Mandatory=$true)][string]$ProtectedComposeEnv
)
$ErrorActionPreference='Stop'
if ($env:COMPUTERNAME -ne 'DESKTOP-MI73RHO') {throw 'Unexpected host'}
function Assert([bool]$condition,[string]$reason){if(!$condition){throw $reason}}
function DockerJson([string]$name){
 $raw=@(docker inspect $name 2>$null)
 Assert ($LASTEXITCODE -eq 0) 'Required container not found'
 return ($raw -join "`n"|ConvertFrom-Json)
}
$acl=& (Join-Path $PSScriptRoot 'Test-RacSecretAcl.ps1') -Path $ProtectedComposeEnv
Assert ($acl -contains 'RAC_SECRET_ACL_OK') 'Protected Compose environment ACL failed'
$api=DockerJson 'rac-isolated-api-1'
$sql=DockerJson 'rac-isolated-sql-1'
Assert ($api.State.Health.Status -eq 'healthy' -and $sql.State.Health.Status -eq 'healthy') 'SQL or API unhealthy'
$imageId=(docker image inspect $ExpectedApiImage --format '{{.Id}}')
Assert ($LASTEXITCODE -eq 0 -and $api.Image -eq $imageId -and $api.Config.Image -eq $ExpectedApiImage) 'API image drifted'
$keys=@($api.Mounts|Where-Object Destination -eq '/home/app/.aspnet/DataProtection-Keys')
Assert ($keys.Count -eq 1 -and $keys[0].Name -eq $ExpectedKeyVolume) 'Encrypted DataProtection ring missing'
Assert (@($api.Config.Env|Where-Object {$_ -eq 'Rac__DataProtection__RequireEncryption=true'}).Count -eq 1) 'DataProtection encryption gate missing'
$check='grep -q encryptedSecret /home/app/.aspnet/DataProtection-Keys/key-*.xml'
docker exec rac-isolated-api-1 sh -c $check | Out-Null
Assert ($LASTEXITCODE -eq 0) 'DataProtection key encryption not verified'
$trust=@($api.Config.Env|Where-Object {$_ -like 'RAC_SQLSERVER_CONNECTION=*'})
Assert ($trust.Count -eq 0 -or ($trust.Count -eq 1 -and $trust[0] -eq 'RAC_SQLSERVER_CONNECTION=')) 'Legacy SQL connection remains configured'
Assert ($api.Config.Env -contains 'Rac__Sql__RequireProtectedRuntime=true') 'Protected SQL runtime gate missing'
Assert ($api.Config.Env -contains 'RAC_SQLSERVER_CONNECTION_FILE=/run/secrets/rac_sql_runtime') 'SQL secret file configuration missing'
$runtime=@($api.Mounts|Where-Object Destination -eq '/run/secrets/rac_sql_runtime')
Assert ($runtime.Count -eq 1 -and !$runtime[0].RW -and $runtime[0].Type -eq 'bind') 'SQL runtime secret mount invalid'
$runtimePath=$runtime[0].Source
if ($runtimePath -match '^/run/desktop/mnt/host/([a-zA-Z])/(.+)$') {
 $runtimePath=$Matches[1]+':\'+$Matches[2].Replace('/','\')
}
$runtimeAcl=& (Join-Path $PSScriptRoot 'Test-RacSecretAcl.ps1') -Path $runtimePath
Assert ($runtimeAcl -contains 'RAC_SECRET_ACL_OK') 'SQL runtime secret ACL failed'
$ca=@($api.Mounts|Where-Object Destination -eq '/run/secrets/rac_sql_trust_bundle.crt')
Assert ($ca.Count -eq 1 -and !$ca[0].RW) 'API SQL trust bundle mount invalid'
$tls=@($sql.Mounts|Where-Object Destination -eq '/var/opt/mssql/tls')
Assert ($tls.Count -eq 1 -and $tls[0].Name -eq $ExpectedSqlTlsVolume -and !$tls[0].RW) 'SQL TLS mount missing'
$data=@($sql.Mounts|Where-Object Destination -eq '/var/opt/mssql')
Assert ($data.Count -eq 1 -and $data[0].Name -eq 'rac-isolated_isolated-sql') 'SQL data volume drifted'
$command='export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -N -C -b -h -1 -W -Q "SET NOCOUNT ON; SELECT encrypt_option FROM sys.dm_exec_connections WHERE session_id=@@SPID"'
$encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($command))
$query=@(docker exec rac-isolated-sql-1 sh -c "echo $encoded | base64 -d | sh" 2>&1)
Assert ($LASTEXITCODE -eq 0 -and ($query -join ' ') -match '\bTRUE\b') 'SQL connection is not encrypted'
$raw=@(curl.exe -ksS --max-time 6 https://localhost:15443/api/health 2>$null)
Assert ($LASTEXITCODE -eq 0) 'API health route unavailable'
$health=($raw -join "`n")|ConvertFrom-Json
Assert ($health.environment -eq 'SIMULACAO_LOCAL' -and $health.realOrdersEnabled -eq $false -and $health.testnetOrderEnabled -eq $false) 'Finance safety gate not satisfied'
foreach($path in @('/api/auth/me','/api/state')) {
 $status=curl.exe -ksS --max-time 6 -o NUL -w '%{http_code}' ('https://localhost:15443'+$path)
 Assert ($status -eq '401') 'Anonymous API rejection failed'
}
$count=@(docker ps --filter 'label=com.docker.compose.project=rac-isolated' --format '{{.Names}}')
Assert ($count.Count -eq 9) 'Unexpected active container count'
Write-Output 'RAC_STAGE02_OPERATIONAL_SECURITY_OK'
