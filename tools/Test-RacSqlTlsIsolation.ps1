[CmdletBinding()]
param([switch]$Execute)
if (!$Execute) { throw 'Specify -Execute to run the disposable SQL TLS drill.' }
$ErrorActionPreference='Continue'
if ($env:COMPUTERNAME -ne 'DESKTOP-MI73RHO') {throw 'Host incorreto'}
$id=[guid]::NewGuid().ToString('N').Substring(0,12)
$net="rac-tls-drill-$id"; $server="$net-sql"; $client="$net-client"; $wrong="$net-wrong"
$dir=Join-Path $env:TEMP $net
$img='mcr.microsoft.com/mssql/server:2022-latest'
$openssl='C:\Program Files\Git\usr\bin\openssl.exe'
$ca=Join-Path $dir 'ca.crt';$caKey=Join-Path $dir 'ca.key';$crt=Join-Path $dir 'server.crt';$key=Join-Path $dir 'server.key';$csr=Join-Path $dir 'server.csr';$ext=Join-Path $dir 'extensions.txt';$conf=Join-Path $dir 'mssql.conf'
$priorSa=[Environment]::GetEnvironmentVariable('MSSQL_SA_PASSWORD','Process')
$priorSqlcmd=[Environment]::GetEnvironmentVariable('SQLCMDPASSWORD','Process')
$env:MSSQL_SA_PASSWORD='Aa1!'+[guid]::NewGuid().ToString('N')
$runtime='Bb2!'+[guid]::NewGuid().ToString('N')
$createdNet=$false;$createdServer=$false;$createdClient=$false;$createdWrong=$false
function Check([string]$label){if($LASTEXITCODE -ne 0){throw "$label failed (exit $LASTEXITCODE)"}}
try {
 New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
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
} finally {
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
