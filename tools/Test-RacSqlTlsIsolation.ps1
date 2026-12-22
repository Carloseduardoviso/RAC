[CmdletBinding()]
param([switch]$Execute)
if (!$Execute) { throw 'Specify -Execute to run the disposable SQL TLS drill.' }
$ErrorActionPreference='Continue'
if ($env:COMPUTERNAME -ne 'DESKTOP-MI73RHO') {throw 'Host incorreto'}
$id=[guid]::NewGuid().ToString('N').Substring(0,12)
$net="rac-tls-drill-$id"; $server="$net-sql"; $client="$net-client"; $wrong="$net-wrong"
$dir=Join-Path $env:TEMP $net
$dotnetClient="$net-dotnet"; $dotnetWrong="$net-dotnet-wrong"
$img='mcr.microsoft.com/mssql/server:2022-latest'
$openssl='C:\Program Files\Git\usr\bin\openssl.exe'
$ca=Join-Path $dir 'ca.crt';$caKey=Join-Path $dir 'ca.key';$crt=Join-Path $dir 'server.crt';$key=Join-Path $dir 'server.key';$csr=Join-Path $dir 'server.csr';$ext=Join-Path $dir 'extensions.txt';$conf=Join-Path $dir 'mssql.conf'
$priorSa=[Environment]::GetEnvironmentVariable('MSSQL_SA_PASSWORD','Process')
$priorSqlcmd=[Environment]::GetEnvironmentVariable('SQLCMDPASSWORD','Process')
$env:MSSQL_SA_PASSWORD='Aa1!'+[guid]::NewGuid().ToString('N')
$runtime='Bb2!'+[guid]::NewGuid().ToString('N')
$createdNet=$false;$createdServer=$false;$createdClient=$false;$createdWrong=$false;$createdDotnet=$false;$createdDotnetWrong=$false
function Check([string]$label){if($LASTEXITCODE -ne 0){throw "$label failed (exit $LASTEXITCODE)"}}
try {
 New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
 $publish=Join-Path $dir 'publish'
 $probeProject=Join-Path $PSScriptRoot 'RAC.SqlTlsProbe/RAC.SqlTlsProbe.csproj'
 dotnet publish $probeProject -c Release -o $publish --nologo
 Check 'RAC SqlClient probe build'
 & $openssl req -x509 -newkey rsa:2048 -nodes -keyout $caKey -out $ca -days 1 -subj '/CN=RAC Synthetic TLS CA' -addext 'basicConstraints=critical,CA:TRUE' 2>$null
 Check 'Synthetic CA'
 & $openssl req -newkey rsa:2048 -nodes -keyout $key -out $csr -subj '/CN=rac-sql-tls-drill' 2>$null
 Check 'Synthetic CSR'
 Set-Content -LiteralPath $ext -Encoding Ascii -ErrorAction Stop -Value @('basicConstraints=critical,CA:FALSE','keyUsage=critical,digitalSignature,keyEncipherment','extendedKeyUsage=serverAuth','subjectAltName=DNS:rac-sql-tls-drill')
 & $openssl x509 -req -in $csr -CA $ca -CAkey $caKey -CAcreateserial -out $crt -days 1 -extfile $ext 2>$null
 Check 'Synthetic server certificate'
 & $openssl verify -CAfile $ca -verify_hostname rac-sql-tls-drill $crt; Check 'Certificate hostname'
 Set-Content -LiteralPath $conf -Encoding Ascii -ErrorAction Stop -Value @('[network]','forceencryption = 1','tlscert = /var/opt/mssql/server.crt','tlskey = /var/opt/mssql/server.key','tlsprotocols = 1.2')
 docker network create --internal $net | Out-Null; Check 'Internal network'; $createdNet=$true
 $boot='chown mssql:mssql /var/opt/mssql/server.crt /var/opt/mssql/server.key /var/opt/mssql/mssql.conf && chmod 600 /var/opt/mssql/server.key && exec su -s /bin/sh -c /opt/mssql/bin/sqlservr mssql'
 docker create --pull never --name $server --network $net --network-alias rac-sql-tls-drill --memory 3g --user 0 -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_MEMORY_LIMIT_MB=1536 -e MSSQL_SA_PASSWORD --entrypoint /bin/sh $img -c $boot | Out-Null
 Check 'Disposable SQL create';$createdServer=$true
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
 docker create --pull never --name $client --network $net --user 0 -e SQLCMDPASSWORD --entrypoint /bin/sh $img -c $clientBoot | Out-Null; Check 'Trusted client create';$createdClient=$true
 docker cp $ca "${client}:/tmp/rac-ca.crt" | Out-Null; Check 'CA staging'
 docker start -a $client
 if((docker inspect --format '{{.State.ExitCode}}' $client) -ne '0'){throw 'Trusted TLS query failed'}
 Write-Output 'TRUSTED_TLS_DEDICATED_LOGIN_OK'
 $untrustedBoot=@'
exec /opt/mssql-tools18/bin/sqlcmd -S rac-sql-tls-drill -U rac_tls_probe -N -b -l 5 -d RAC_TlsDrill -Q 'SELECT 1;'
'@
 docker create --pull never --name $wrong --network $net -e SQLCMDPASSWORD --entrypoint /bin/sh $img -c $untrustedBoot | Out-Null; Check 'Untrusted client create';$createdWrong=$true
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
 $sdk='mcr.microsoft.com/dotnet/sdk:10.0'
 $dotnetBoot='cp /tmp/rac-ca.crt /usr/local/share/ca-certificates/rac-ca.crt && update-ca-certificates >/dev/null && exec dotnet /tmp/probe/RAC.SqlTlsProbe.dll'
 docker create --pull never --name $dotnetClient --network $net --user 0 -e RAC_SQLSERVER_CONNECTION_FILE=/tmp/synthetic-connection.txt --entrypoint /bin/sh $sdk -c $dotnetBoot | Out-Null; Check 'RAC trusted client create';$createdDotnet=$true
 docker cp $ca "${dotnetClient}:/tmp/rac-ca.crt" | Out-Null; Check 'RAC CA staging'
 docker cp $publish "${dotnetClient}:/tmp/probe" | Out-Null; Check 'RAC publish staging'
 docker cp $connectionFile "${dotnetClient}:/tmp/synthetic-connection.txt" | Out-Null; Check 'RAC synthetic file staging'
 $result=docker start -a $dotnetClient 2>&1
 $exit=docker inspect --format '{{.State.ExitCode}}' $dotnetClient
 if($exit -ne '0' -or ($result -join ' ') -notmatch 'RAC_SQLCLIENT_PROTECTED_RUNTIME_OK'){throw 'RAC protected runtime TLS verification failed'}
 Write-Output 'RAC_SQLCLIENT_PROTECTED_RUNTIME_OK'
 docker create --pull never --name $dotnetWrong --network $net -e RAC_SQLSERVER_CONNECTION_FILE=/tmp/synthetic-connection.txt --entrypoint dotnet $sdk /tmp/probe/RAC.SqlTlsProbe.dll | Out-Null; Check 'RAC untrusted client create';$createdDotnetWrong=$true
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
} finally {
 if($createdDotnetWrong){docker rm -f $dotnetWrong | Out-Null}
 if($createdDotnet){docker rm -f $dotnetClient | Out-Null}
 if($createdWrong){docker rm -f $wrong | Out-Null}
 if($createdClient){docker rm -f $client | Out-Null}
 if($createdServer){docker rm -fv $server | Out-Null}
 if($createdNet){docker network rm $net | Out-Null}
 if(Test-Path -LiteralPath $dir){Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction Stop}
 [Environment]::SetEnvironmentVariable('MSSQL_SA_PASSWORD',$priorSa,'Process')
 [Environment]::SetEnvironmentVariable('SQLCMDPASSWORD',$priorSqlcmd,'Process')
 $remaining=@(docker ps -a --filter "name=$net" --format '{{.Names}}'); Check 'Container cleanup verification'
 $remainingNet=@(docker network ls --filter "name=$net" --format '{{.Name}}'); Check 'Network cleanup verification'
 if ($remaining.Count -ne 0 -or $remainingNet.Count -ne 0 -or (Test-Path -LiteralPath $dir)) {throw 'Disposable cleanup incomplete'}
 Write-Output 'DISPOSABLE_CLEANUP_COMPLETED'
}
Write-Output 'TLS_DRILL_OK'
