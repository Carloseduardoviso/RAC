[CmdletBinding()]
param([switch]$Execute)
if (!$Execute) { throw 'Specify -Execute to run the disposable SQL TLS drill.' }
$ErrorActionPreference='Continue'
if ($env:COMPUTERNAME -ne 'DESKTOP-MI73RHO') {throw 'Host incorreto'}
function AssertCapacity{
 $cpu=(Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
 $mem=(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
 if($null -eq $cpu -or $null -eq $mem -or $cpu -ge 80 -or $mem -lt 5242880){throw "Resource guard: CPU=$cpu FREE_KB=$mem"}
 Write-Output "RESOURCE_GUARD_OK CPU=$cpu FREE_KB=$mem"
}
AssertCapacity
$id=[guid]::NewGuid().ToString('N')
$net="rac-tls-drill-$id"; $server="$net-sql"; $client="$net-client"; $wrong="$net-wrong"
$dir=Join-Path $env:TEMP $net
$dotnetClient="$net-dotnet"; $dotnetWrong="$net-dotnet-wrong"
$img='mcr.microsoft.com/mssql/server:2022-latest'
$openssl='C:\Program Files\Git\usr\bin\openssl.exe'
$ca=Join-Path $dir 'ca.crt';$caKey=Join-Path $dir 'ca.key';$crt=Join-Path $dir 'server.crt';$key=Join-Path $dir 'server.key';$csr=Join-Path $dir 'server.csr';$ext=Join-Path $dir 'extensions.txt';$conf=Join-Path $dir 'mssql.conf'
$owner="rac.tls.drill=$id"
$sdk='mcr.microsoft.com/dotnet/sdk:10.0'
$ownedContainers=[System.Collections.Generic.List[string]]::new()
$ownedNetwork=$null
$dirCreated=$false
function LocalImage([string]$tag){
 $imageId=docker image inspect --format '{{.Id}}' $tag
 Check "Local image $tag"
 if($imageId -notmatch '^sha256:[a-f0-9]{64}$'){throw "Invalid image identity"}
 $config=(docker image inspect --format '{{json .Config}}' $imageId | ConvertFrom-Json)
 Check "Local image metadata"
 if($config.Volumes -and @($config.Volumes.PSObject.Properties).Count -gt 0){throw "Image declares volumes; refusing drill"}
 return $imageId
}
function RegisterContainer([string]$containerId){
 if ($containerId -notmatch '^[a-f0-9]{64}$'){throw "Invalid container identity"}
 $ownedContainers.Add($containerId)
 $owned=(docker inspect --format '{{json .Config.Labels}}' $containerId | ConvertFrom-Json).'rac.tls.drill'
 Check "Container identity"
 if($owned -ne $id){throw "Ownership check failed"}
 $details=(docker inspect --format '{{json .HostConfig}}' $containerId | ConvertFrom-Json)
 Check "Container constraints"
 if($details.NetworkMode -ne $net -or $details.PublishAllPorts -or ($details.PortBindings -and @($details.PortBindings.PSObject.Properties).Count -gt 0) -or $details.Binds -or $details.Privileged -or $details.Memory -le 0 -or $details.NanoCpus -le 0){throw "Unsafe container configuration"}
 $mounts=(docker inspect --format '{{json .Mounts}}' $containerId | ConvertFrom-Json)
 Check "Container mounts"
 if($mounts){throw "Container has persistent mounts"}
}
$env:MSSQL_SA_PASSWORD='Aa1!'+[guid]::NewGuid().ToString('N')
$runtime='Bb2!'+[guid]::NewGuid().ToString('N')

function Check([string]$label){if($LASTEXITCODE -ne 0){throw "$label failed (exit $LASTEXITCODE)"}}
try {
 $img=LocalImage $img
 $sdk=LocalImage $sdk
 New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null; $dirCreated=$true
 $publish=Join-Path $dir 'publish'
 $probeProject=Join-Path $PSScriptRoot 'RAC.SqlTlsProbe/RAC.SqlTlsProbe.csproj'
 dotnet restore $probeProject -m:2 -p:NuGetAudit=false --source "$env:USERPROFILE\.nuget\packages"
 Check "Offline probe restore"
 dotnet publish $probeProject -c Release -m:2 --no-restore -o $publish --nologo
 Check 'RAC SqlClient probe build'
 AssertCapacity
 & $openssl req -x509 -newkey rsa:2048 -nodes -keyout $caKey -out $ca -days 1 -subj '/CN=RAC Synthetic TLS CA' -addext 'basicConstraints=critical,CA:TRUE' 2>$null
 Check 'Synthetic CA'
 & $openssl req -newkey rsa:2048 -nodes -keyout $key -out $csr -subj '/CN=rac-sql-tls-drill' 2>$null
 Check 'Synthetic CSR'
 Set-Content -LiteralPath $ext -Encoding Ascii -ErrorAction Stop -Value @('basicConstraints=critical,CA:FALSE','keyUsage=critical,digitalSignature,keyEncipherment','extendedKeyUsage=serverAuth','subjectAltName=DNS:rac-sql-tls-drill')
 & $openssl x509 -req -in $csr -CA $ca -CAkey $caKey -CAcreateserial -out $crt -days 1 -extfile $ext 2>$null
 Check 'Synthetic server certificate'
 & $openssl verify -CAfile $ca -verify_hostname rac-sql-tls-drill $crt; Check 'Certificate hostname'
 Set-Content -LiteralPath $conf -Encoding Ascii -ErrorAction Stop -Value @('[network]','forceencryption = 1','tlscert = /var/opt/mssql/server.crt','tlskey = /var/opt/mssql/server.key','tlsprotocols = 1.2')
 $ownedNetwork=docker network create --internal --label $owner $net; Check 'Internal network'
 if($ownedNetwork -notmatch '^[a-f0-9]{64}$'){throw "Invalid network identity"}
 $networkOwner=(docker network inspect --format '{{json .Labels}}' $ownedNetwork | ConvertFrom-Json).'rac.tls.drill'
 Check "Network ownership"
 if($networkOwner -ne $id -or (docker network inspect --format '{{.Internal}}' $ownedNetwork) -ne 'true'){throw "Unsafe network"}
 $boot='chown mssql:mssql /var/opt/mssql/server.crt /var/opt/mssql/server.key /var/opt/mssql/mssql.conf && chmod 600 /var/opt/mssql/server.key && exec su -s /bin/sh -c /opt/mssql/bin/sqlservr mssql'
 $containerId=docker create --pull never --label $owner --cpus 1.5 --name $server --network $net --network-alias rac-sql-tls-drill --memory 3g --user 0 -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_MEMORY_LIMIT_MB=1536 -e MSSQL_SA_PASSWORD --entrypoint /bin/sh $img -c $boot
 Check 'Disposable SQL create'; RegisterContainer $containerId; $server=$containerId
 foreach($f in @($crt,$key,$conf)){docker cp $f "${server}:/var/opt/mssql/" | Out-Null; Check 'Certificate staging'}
 docker start $server | Out-Null; Check 'Disposable SQL start'
 $env:SQLCMDPASSWORD=$env:MSSQL_SA_PASSWORD
 $ready=$false
 for($i=0;$i -lt 30;$i++){
  docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -l 2 -Q 'SET NOCOUNT ON; SELECT 1;' 2>$null | Out-Null
  if($LASTEXITCODE -eq 0){$ready=$true;break};Start-Sleep -Seconds 2
 }
 if(!$ready){docker inspect --format '{{.State.Status}} {{.State.ExitCode}}' $server;throw 'Disposable SQL did not become ready'}
 Write-Output 'ISOLATED_SQL_READY'
 $sql="CREATE DATABASE RAC_TlsDrill; CREATE LOGIN rac_tls_probe WITH PASSWORD=N'$runtime', CHECK_POLICY=ON; ALTER LOGIN rac_tls_probe WITH DEFAULT_DATABASE=RAC_TlsDrill;"
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q $sql | Out-Null; Check 'Synthetic login'
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d RAC_TlsDrill -Q 'CREATE USER rac_tls_probe FOR LOGIN rac_tls_probe; CREATE TABLE dbo.Probe (Id int NOT NULL); GRANT SELECT ON dbo.Probe TO rac_tls_probe;' | Out-Null; Check 'Synthetic restricted identity'
 $env:SQLCMDPASSWORD=$runtime
 $clientBoot=@'
cp /tmp/rac-ca.crt /usr/local/share/ca-certificates/rac-ca.crt && update-ca-certificates >/dev/null && exec /opt/mssql-tools18/bin/sqlcmd -S rac-sql-tls-drill -U rac_tls_probe -N -b -l 5 -d RAC_TlsDrill -Q 'SET NOCOUNT ON; SELECT COUNT(*) AS ReadOnlyProbe FROM dbo.Probe;'
'@
 $containerId=docker create --pull never --label $owner --cpus 0.5 --memory 512m --name $client --network $net --user 0 -e SQLCMDPASSWORD --entrypoint /bin/sh $img -c $clientBoot; Check 'Trusted client create'; RegisterContainer $containerId; $client=$containerId
 docker cp $ca "${client}:/tmp/rac-ca.crt" | Out-Null; Check 'CA staging'
 docker start -a $client
 if((docker inspect --format '{{.State.ExitCode}}' $client) -ne '0'){throw 'Trusted TLS query failed'}
 Write-Output 'TRUSTED_TLS_DEDICATED_LOGIN_OK'
 $untrustedBoot=@'
exec /opt/mssql-tools18/bin/sqlcmd -S rac-sql-tls-drill -U rac_tls_probe -N -b -l 5 -d RAC_TlsDrill -Q 'SELECT 1;'
'@
 $containerId=docker create --pull never --label $owner --cpus 0.5 --memory 512m --name $wrong --network $net -e SQLCMDPASSWORD --entrypoint /bin/sh $img -c $untrustedBoot; Check 'Untrusted client create'; RegisterContainer $containerId; $wrong=$containerId
 $failure=docker start -a $wrong 2>&1
 $exit=docker inspect --format '{{.State.ExitCode}}' $wrong
 if($exit -eq '0' -or ($failure -join ' ') -notmatch 'certificate|SSL Provider'){throw 'Untrusted TLS rejection not proven'}
 Write-Output 'UNTRUSTED_CA_REJECTED'
 # Create only synthetic schema objects required by the real permission probe.
 $env:SQLCMDPASSWORD=$env:MSSQL_SA_PASSWORD
 $schemaSql="CREATE SCHEMA rac AUTHORIZATION dbo;"
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d RAC_TlsDrill -Q $schemaSql | Out-Null; Check 'Synthetic RAC schema'
 # Profile v2 requires every migrated append-only table and its enabled UPDATE/DELETE trigger.
 $tables=@('BrokerAccountMetadataEvents','CollectiveMemoryReviews','HumanScientificDecisions','ImprovementDecisions','ImprovementEvidenceIntegrity',
 'ImprovementTransitionAttestations','ImprovementTransitionRequests','IndependentResearchEvidence','IndependentResearchFreezes',
 'IndependentReviewerDeclarations','OrganizationComputeBudgetChanges','OrganizationDepartmentEvents','OrganizationEvaluationPolicyChanges',
 'OrganizationHumanApprovals','OrganizationLeadershipDemandEvidence','OrganizationLeadershipProposalEvidence','OrganizationLifecycle',
 'OrganizationTrainingAssessments','ScientificAssessments')
 $schemaSql=($tables | ForEach-Object {"CREATE TABLE rac.[$_] (Id int NOT NULL);"}) -join ' '
 $schemaSql+=' CREATE TABLE rac.AgentMessages (Id int NOT NULL); CREATE TABLE rac.BrokerAccountMetadata (Id int NOT NULL); CREATE TABLE dbo.__EFMigrationsHistory (MigrationId nvarchar(150) NOT NULL);'
 foreach($table in $tables) {
  $schemaSql+=" EXEC(N'CREATE TRIGGER rac.[TR_${table}_AppendOnly] ON rac.[$table] AFTER UPDATE, DELETE AS THROW 51020, ''Synthetic audit.'', 1;');"
 }
 $schemaSql+=" EXEC(N'CREATE TRIGGER rac.TR_BrokerAccountMetadata_IdentityAudit ON rac.BrokerAccountMetadata AFTER INSERT, UPDATE, DELETE AS INSERT INTO rac.BrokerAccountMetadataEvents(Id) SELECT Id FROM inserted;');"
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d RAC_TlsDrill -Q $schemaSql | Out-Null; Check 'Synthetic RAC tables'
 $role=Join-Path (Split-Path $PSScriptRoot -Parent) 'deploy/sql/runtime-role.sql'
 docker cp $role "${server}:/tmp/runtime-role.sql" | Out-Null; Check 'Runtime role staging'
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d RAC_TlsDrill -i /tmp/runtime-role.sql | Out-Null; Check 'Runtime role apply'
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d RAC_TlsDrill -Q 'ALTER ROLE rac_runtime ADD MEMBER rac_tls_probe;' | Out-Null; Check 'Synthetic role membership'
 $connectionFile=Join-Path $dir 'synthetic-connection.txt'
 Set-Content -LiteralPath $connectionFile -Encoding Ascii -ErrorAction Stop -Value "Server=rac-sql-tls-drill;Database=RAC_TlsDrill;User ID=rac_tls_probe;Password=$runtime;Encrypt=True;TrustServerCertificate=False;Connect Timeout=5"

 $dotnetBoot='cp /tmp/rac-ca.crt /usr/local/share/ca-certificates/rac-ca.crt && update-ca-certificates >/dev/null && exec dotnet /tmp/probe/RAC.SqlTlsProbe.dll'
 $containerId=docker create --pull never --label $owner --cpus 0.5 --memory 512m --name $dotnetClient --network $net --user 0 -e RAC_SQLSERVER_CONNECTION_FILE=/tmp/synthetic-connection.txt --entrypoint /bin/sh $sdk -c $dotnetBoot; Check 'RAC trusted client create'; RegisterContainer $containerId; $dotnetClient=$containerId
 docker cp $ca "${dotnetClient}:/tmp/rac-ca.crt" | Out-Null; Check 'RAC CA staging'
 docker cp $publish "${dotnetClient}:/tmp/probe" | Out-Null; Check 'RAC publish staging'
 docker cp $connectionFile "${dotnetClient}:/tmp/synthetic-connection.txt" | Out-Null; Check 'RAC synthetic file staging'
 $result=docker start -a $dotnetClient 2>&1
 $exit=docker inspect --format '{{.State.ExitCode}}' $dotnetClient
 if($exit -ne '0' -or ($result -join ' ') -notmatch 'RAC_SQLCLIENT_PROTECTED_RUNTIME_OK'){throw 'RAC protected runtime TLS verification failed'}
 Write-Output 'RAC_SQLCLIENT_PROTECTED_RUNTIME_OK'
 $containerId=docker create --pull never --label $owner --cpus 0.5 --memory 512m --name $dotnetWrong --network $net -e RAC_SQLSERVER_CONNECTION_FILE=/tmp/synthetic-connection.txt --entrypoint dotnet $sdk /tmp/probe/RAC.SqlTlsProbe.dll; Check 'RAC untrusted client create'; RegisterContainer $containerId; $dotnetWrong=$containerId
 docker cp $publish "${dotnetWrong}:/tmp/probe" | Out-Null; Check 'RAC negative publish staging'
 docker cp $connectionFile "${dotnetWrong}:/tmp/synthetic-connection.txt" | Out-Null; Check 'RAC negative file staging'
 $result=docker start -a $dotnetWrong 2>&1
 $exit=docker inspect --format '{{.State.ExitCode}}' $dotnetWrong
 if($exit -ne '1' -or ($result -join ' ') -notmatch 'RAC_SQLCLIENT_CONNECTION_REJECTED'){throw 'RAC untrusted CA rejection failed'}
 Write-Output 'RAC_SQLCLIENT_UNTRUSTED_CA_REJECTED'
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d RAC_TlsDrill -Q 'ALTER ROLE db_ddladmin ADD MEMBER rac_tls_probe;' | Out-Null; Check 'Synthetic excess privilege'
 $result=docker start -a $dotnetClient 2>&1
 $exit=docker inspect --format '{{.State.ExitCode}}' $dotnetClient
 if($exit -ne '1' -or ($result -join ' ') -notmatch 'RAC_SQLCLIENT_PERMISSION_REJECTED'){throw 'RAC excessive permission rejection failed'}
 Write-Output 'RAC_SQLCLIENT_EXCESS_PRIVILEGE_REJECTED'
 docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d RAC_TlsDrill -Q 'ALTER ROLE db_ddladmin DROP MEMBER rac_tls_probe;' | Out-Null; Check 'Revert synthetic excess privilege'
 $result=docker start -a $dotnetClient 2>&1
 if((docker inspect --format '{{.State.ExitCode}}' $dotnetClient) -ne '0' -or ($result -join ' ') -notmatch 'RAC_SQLCLIENT_PROTECTED_RUNTIME_OK'){throw 'Restored privilege gate failed'}
 Write-Output 'RAC_SQLCLIENT_RESTORED_PRIVILEGE_OK'

 # Renew synthetic CA and leaf together, on the same isolated server and database.
 $renewDir=Join-Path $dir 'renewal'
 New-Item -ItemType Directory -Path $renewDir -ErrorAction Stop | Out-Null
 $ca2=Join-Path $renewDir 'ca.crt';$caKey2=Join-Path $renewDir 'ca.key'
 $crt2=Join-Path $renewDir 'server.crt';$key2=Join-Path $renewDir 'server.key';$csr2=Join-Path $renewDir 'server.csr'
 & $openssl req -x509 -newkey rsa:2048 -nodes -keyout $caKey2 -out $ca2 -days 1 -subj '/CN=RAC Synthetic TLS Renewal CA' -addext 'basicConstraints=critical,CA:TRUE' 2>$null
 Check 'Synthetic renewal CA'
 & $openssl req -newkey rsa:2048 -nodes -keyout $key2 -out $csr2 -subj '/CN=rac-sql-tls-drill' 2>$null
 Check 'Synthetic renewal CSR'
 & $openssl x509 -req -in $csr2 -CA $ca2 -CAkey $caKey2 -CAcreateserial -out $crt2 -days 1 -extfile $ext 2>$null
 Check 'Synthetic renewal leaf'
 & $openssl verify -CAfile $ca2 -verify_hostname rac-sql-tls-drill $crt2; Check 'Renewed hostname'
 function ReplaceSyntheticCertificate([string]$leaf,[string]$privateKey){
  docker stop -t 15 $server | Out-Null; Check 'Stop only disposable SQL'
  foreach($f in @($leaf,$privateKey)){docker cp $f "${server}:/var/opt/mssql/" | Out-Null; Check 'Stage disposable certificate'}
  docker start $server | Out-Null; Check 'Restart only disposable SQL'
  for($i=0;$i -lt 40;$i++){
   docker exec -e SQLCMDPASSWORD $server /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -l 2 -Q 'SET NOCOUNT ON; SELECT 1;' 2>$null | Out-Null
   if($LASTEXITCODE -eq 0){return};Start-Sleep -Seconds 2
  }
  throw 'Disposable SQL did not restart'
 }
 function AssertProbeExit([string]$probe,[int]$expected,[string]$marker){
  $output=docker start -a $probe 2>&1
  $actual=docker inspect --format '{{.State.ExitCode}}' $probe
  Check 'Probe exit inspection'
  if($actual -ne ([string]$expected) -or ($output -join ' ') -notmatch [regex]::Escape($marker)){throw "Expected probe result $marker"}
 }
 $renewClient="$net-renewed"
 $containerId=docker create --pull never --label $owner --cpus 0.5 --memory 512m --name $renewClient --network $net --user 0 -e RAC_SQLSERVER_CONNECTION_FILE=/tmp/synthetic-connection.txt --entrypoint /bin/sh $sdk -c $dotnetBoot; Check 'Renewal client create'; RegisterContainer $containerId; $renewClient=$containerId
 docker cp $ca2 "${renewClient}:/tmp/rac-ca.crt" | Out-Null; Check 'Renewal CA staging'
 docker cp $publish "${renewClient}:/tmp/probe" | Out-Null; Check 'Renewal probe staging'
 docker cp $connectionFile "${renewClient}:/tmp/synthetic-connection.txt" | Out-Null; Check 'Renewal synthetic file staging'
 # New trust store cannot validate the original server.
 AssertProbeExit $renewClient 1 'RAC_SQLCLIENT_CONNECTION_REJECTED'
 ReplaceSyntheticCertificate $crt2 $key2
 AssertProbeExit $dotnetClient 1 'RAC_SQLCLIENT_CONNECTION_REJECTED'
 AssertProbeExit $renewClient 0 'RAC_SQLCLIENT_PROTECTED_RUNTIME_OK'
 Write-Output 'RAC_SQLCLIENT_CERTIFICATE_RENEWAL_OK'
 ReplaceSyntheticCertificate $crt $key
 AssertProbeExit $renewClient 1 'RAC_SQLCLIENT_CONNECTION_REJECTED'
 AssertProbeExit $dotnetClient 0 'RAC_SQLCLIENT_PROTECTED_RUNTIME_OK'
 Write-Output 'RAC_SQLCLIENT_CERTIFICATE_ROLLBACK_OK'
} finally {
 $failures=[System.Collections.Generic.List[string]]::new()
 foreach($containerId in $ownedContainers){
  $actualOwner=(docker inspect --format '{{json .Config.Labels}}' $containerId | ConvertFrom-Json).'rac.tls.drill'
  if($LASTEXITCODE -ne 0 -or $actualOwner -ne $id){$failures.Add("Container ownership check failed");continue}
  docker rm -fv $containerId | Out-Null
  if($LASTEXITCODE -ne 0){$failures.Add("Container removal failed")}
 }
 if($ownedNetwork){
  $actualOwner=(docker network inspect --format '{{json .Labels}}' $ownedNetwork | ConvertFrom-Json).'rac.tls.drill'
  if($LASTEXITCODE -eq 0 -and $actualOwner -eq $id){
   docker network rm $ownedNetwork | Out-Null
   if($LASTEXITCODE -ne 0){$failures.Add("Network removal failed")}
  } else {$failures.Add("Network ownership check failed")}
 }
 if($dirCreated -and (Test-Path -LiteralPath $dir)){
  try{Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction Stop}catch{$failures.Add("Temporary directory removal failed")}
 }
 Remove-Item Env:MSSQL_SA_PASSWORD,Env:SQLCMDPASSWORD -ErrorAction SilentlyContinue
 $remaining=@(docker ps -a --filter "label=$owner" --format '{{.ID}}'); Check 'Container cleanup verification'
 $remainingNet=@(docker network ls --filter "label=$owner" --format '{{.ID}}'); Check 'Network cleanup verification'
 if ($failures.Count -ne 0 -or $remaining.Count -ne 0 -or $remainingNet.Count -ne 0 -or ($dirCreated -and (Test-Path -LiteralPath $dir))) {throw "Disposable cleanup incomplete: $($failures -join '; ') (id=$id)"}
 Write-Output 'DISPOSABLE_CLEANUP_COMPLETED'
}
Write-Output 'TLS_DRILL_OK'
