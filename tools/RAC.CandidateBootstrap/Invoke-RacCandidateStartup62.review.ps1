# Review-only actual lifecycle draft. Execution is explicitly disabled pending root review.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ApiImageId,
      [Parameter(Mandatory)][string]$PublishPath,
      [Parameter(Mandatory)][string]$PublishSha,
      [switch]$ExecuteSynthetic)
$ErrorActionPreference='Stop'
if(!$ExecuteSynthetic){throw 'Explicit synthetic rehearsal required.'}
throw 'Candidate lifecycle disabled pending guard, artifact and root review.'
# Remove the preceding unconditional guard only in a separately reviewed revision.

if($env:COMPUTERNAME -ne 'DESKTOP-MI73RHO'){throw 'Wrong host.'}
$helper=Join-Path $PSScriptRoot 'StartupHarness.review.ps1'
if((Get-FileHash -LiteralPath $helper).Hash -cne '4659E731CBA231B8FC3600BFDA580C79104A010C1CCE614906D5F3257D57F2D0' -or
   (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'CandidateScope.cs')).Hash -cne 'C957FE89BB21F8E4C1DE33E46CC200AF21C4E185D1B78D7B1AB3BD591FBA370B' -or
   (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'Program.cs')).Hash -cne '175AF1E2A4CAB15CD8A1BCE5BC4B9887A056D2002111D3D8F36352710B222380'){throw 'Candidate source pin mismatch.'}
$planObject=. $helper -ApiImageId $ApiImageId
$plan=@{};foreach($property in $planObject.PSObject.Properties){$plan[$property.Name]=$property.Value}
if($plan.Run -cnotmatch '^[0-9a-f]{32}$'){throw 'Run identity mismatch.'}
$run=$plan.Run;$label=$plan.OwnerLabel
$base=Join-Path $env:LOCALAPPDATA 'RAC-Viso-Audit'
$private=Join-Path $base ('candidate-startup-'+$run)
$expectedPublish=Join-Path $base 'candidate-bootstrap-62-auth-publish'
if([IO.Path]::GetFullPath($PublishPath) -cne $expectedPublish -or $PublishSha -cne 'B32C1ADC8AEB68B4E45C091E287BC148B743FD01A3CD39F02D4582195F82B504'){
    throw 'Unexpected publish artifact.'
}
function OpenSSLChecked([string]$step,[string[]]$arguments){
    $old=$ErrorActionPreference
    try{
        $ErrorActionPreference='Continue'
        $output=@(& $script:openssl @arguments 2>&1);$code=$LASTEXITCODE
        Write-Output ('CERT_PHASE='+$step+' EXIT='+$code)
        if($code -ne 0){throw 'Synthetic certificate step failed.'}
    }finally{$ErrorActionPreference=$old}
}
function DemandCapacity([long]$minKb){
    $good=0
    for($i=1;$i -le 15;$i++){
        $cpu=(Get-CimInstance Win32_Processor|Measure-Object LoadPercentage -Average).Average
        $ram=(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
        $heavy=@(Get-CimInstance Win32_Process|Where-Object{
            $_.Name -match '^(dotnet|msbuild|testhost|vstest.console)\.exe$' -and
            $_.CommandLine -notmatch '[/\-]nodemode:' -and $_.CommandLine -match 'build|test|restore|msbuild|testhost|vstest'
        }).Count
        Write-Output ('CAPACITY CPU={0} RAM={1:F2} HEAVY={2}' -f $cpu,($ram/1MB),$heavy)
        if($cpu -lt 80 -and $ram -ge $minKb -and $heavy -eq 0){$good++}else{$good=0}
        if($good -eq 2){return}
        if($i -lt 15){Start-Sleep 5}
    }
    throw 'Candidate insufficient capacity.'
}
function WritePrivate([string]$path,[string]$value){
    [IO.File]::WriteAllText($path,$value,[Text.UTF8Encoding]::new($false))
}
function GetManifest([string]$path){
    $root=[IO.Path]::GetFullPath($path).TrimEnd([char]92)+[char]92
    $files=@(Get-ChildItem -LiteralPath $path -File -Recurse)
    if($files.Count -lt 5 -or $files.Count -gt 1000){throw 'Unexpected publish inventory.'}
    $rows=@()
    foreach($file in $files){
        if(($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$file.FullName.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) -or $file.Extension -notin @('.dll','.json','.so','.dylib','.pdb')){
            throw 'Unexpected publish artifact file.'
        }
        if($file.Extension -eq '.json' -and $file.Name -notmatch '\.(deps|runtimeconfig)\.json$'){throw 'Unexpected JSON artifact.'}
        $relative=$file.FullName.Substring($root.Length).Replace('\','/')
        $rows+=($relative+'|'+(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash)
    }
    [Text.Encoding]::UTF8.GetBytes((($rows|Sort-Object) -join [char]10))
}
function HashManifest([string]$path){
    $hash=[Security.Cryptography.SHA256]::Create()
    try{([BitConverter]::ToString($hash.ComputeHash([byte[]](GetManifest $path)))).Replace('-','')}
    finally{$hash.Dispose()}
}
function ContainerState([string]$id){
    ((Invoke-CandidateDocker @('inspect','--format','{{json .State}}',$id)) -join '')|ConvertFrom-Json
}
function New-OwnedVolume([string]$name){
    $out=Invoke-CandidateDocker @('volume','create','--label',$label,$name)
    if(($out -join '').Trim() -cne $name){throw 'Volume identity mismatch.'}
    [void]$volumes.Add($name)
    $owner=((Invoke-CandidateDocker @('volume','inspect','--format','{{json .Labels}}',$name))-join '')|ConvertFrom-Json
    if($owner.'rac.candidate.run' -cne $run){throw 'Volume ownership mismatch.'}
}
function New-OwnedContainer([string[]]$arguments,[string]$name,[string]$network,[string[]]$allowedVolumes){
    $id=((Invoke-CandidateDocker $arguments)-join '').Trim()
    if($id -cnotmatch '^[0-9a-f]{64}$'){throw 'Container ID invalid.'}
    [void]$containers.Add([pscustomobject]@{Id=$id;Name=$name})
    Assert-OwnedContainer $id $name $run
    $cfg=((Invoke-CandidateDocker @('inspect','--format','{{json .HostConfig}}',$id))-join '')|ConvertFrom-Json
    if($cfg.NetworkMode -cne $network -or $cfg.Privileged -or $cfg.Binds -or $cfg.PublishAllPorts -or ($cfg.PortBindings -and @($cfg.PortBindings.PSObject.Properties).Count -gt 0) -or $cfg.Memory -le 0 -or $cfg.NanoCpus -le 0){throw 'Unsafe container.'}
    $mounts=@(((Invoke-CandidateDocker @('inspect','--format','{{json .Mounts}}',$id))-join '')|ConvertFrom-Json|Where-Object{$_})
    if($mounts.Count -ne $allowedVolumes.Count){throw 'Unexpected mount count.'}
    foreach($mount in $mounts){if($mount.Type -ne 'volume' -or $mount.Name -notin $allowedVolumes -or ($name -ne $plan.Sql -and $name -notmatch '-stage-' -and $mount.RW)){throw 'Unexpected mount.'}}
    return $id
}
function Stage-Volume([string]$volume,[string]$folder,[string]$kind){
    DemandCapacity 5242880
    New-OwnedVolume $volume
    $name='rac-candidate-'+$run+'-stage-'+$kind
    $boot='set -eu; install -d -m 700 -o 1654 -g 1654 /run/rac-candidate; cp -a /tmp/rac-stage/. /run/rac-candidate/; chown -R 1654:1654 /run/rac-candidate; find /run/rac-candidate -type d -exec chmod 700 {} +; find /run/rac-candidate -type f -exec chmod 600 {} +'
    $args=@('create','--pull','never','--label',$label,'--name',$name,'--network','none','--memory','256m','--cpus','0.5',
        '--user','0','--mount',('type=volume,src='+$volume+',dst=/run/rac-candidate'),'--entrypoint','/bin/sh',$plan.ApiImage,'-c',$boot)
    $id=New-OwnedContainer $args $name 'none' @($volume)
    Invoke-CandidateDocker @('cp',$folder,($id+':/tmp/rac-stage'))|Out-Null
    Invoke-CandidateDocker @('start','-a',$id)|Out-Null
    if((ContainerState $id).ExitCode -ne 0){throw 'Secret staging failed.'}
    Assert-OwnedContainer $id $name $run
    Invoke-CandidateDocker @('rm',$id)|Out-Null
    [void]$containers.Remove(($containers|Where-Object{$_.Id -eq $id}))
}
function Run-Cli([string]$volume,[string]$mode){
    DemandCapacity 5242880
    $name='rac-candidate-'+$run+'-'+$mode
    $args=@('create','--pull','never','--label',$label,'--name',$name,'--network',$plan.Network,'--memory','768m','--cpus','0.75',
        '--mount',('type=volume,src='+$volume+',dst=/run/rac-candidate,readonly'),'-e','SSL_CERT_FILE=/run/rac-candidate/ca.crt',
        '--entrypoint','dotnet',$plan.ApiImage,'/run/rac-candidate/cli/RAC.CandidateBootstrap.dll',$mode,$run)
    $id=New-OwnedContainer $args $name $plan.Network @($volume)
    try{$safe=@(Invoke-CandidateDocker @('start','-a',$id))}
    catch{
        $safe=@(Invoke-CandidateDocker @('logs',$id))
        foreach($line in $safe){if($line -cmatch '^RAC_CANDIDATE_[A-Z0-9_]+$'){Write-Output $line}}
        $state=ContainerState $id
        Write-Output ('CLI_FAILED_STATUS='+$state.Status+' EXIT='+$state.ExitCode)
        throw 'Candidate CLI rejected.'
    }
    foreach($line in $safe){if($line -cmatch '^RAC_CANDIDATE_[A-Z0-9_]+$'){Write-Output $line}}
    if((ContainerState $id).ExitCode -ne 0){throw 'Candidate CLI failed.'}
    Assert-OwnedContainer $id $name $run
    Invoke-CandidateDocker @('rm',$id)|Out-Null
    [void]$containers.Remove(($containers|Where-Object{$_.Id -eq $id}))
}
function Sql-File([string]$file,[string]$database){
    if($database -notin @('master',$plan.Database)){throw 'SQL target mismatch.'}
    $dest='/tmp/rac-candidate-script.sql'
    Invoke-CandidateDocker @('cp',$file,($sqlId+':'+$dest))|Out-Null
    Invoke-CandidateDocker @('exec','-e','SQLCMDPASSWORD',$sqlId,'/opt/mssql-tools18/bin/sqlcmd',
        '-S',$plan.SqlAlias,'-U','sa','-N','-b','-l','5','-d',$database,'-i',$dest)|Out-Null
}
function Get-OriginalProof {
    $rows=@(Invoke-CandidateDocker @('ps','--no-trunc','--filter','name=rac-isolated-','--format','{{.ID}}|{{.Names}}')|Sort-Object)
    if($rows.Count -ne 9){throw 'Original RAC container baseline missing.'}
    foreach($row in $rows){
        $pair=$row.Split('|',2);$state=ContainerState $pair[0]
        $health=if($null -eq $state.Health){'none'}else{$state.Health.Status}
        if($state.Status -ne 'running' -or $health -notin @('none','healthy')){throw 'Original RAC container unhealthy.'}
        if($pair[1] -in @('rac-isolated-api-1','rac-isolated-sql-1','rac-isolated-web-1') -and $health -ne 'healthy'){throw 'Original critical health missing.'}
        Write-Output ($row+'|'+$state.Status+'|'+$health)
    }
    $health=Invoke-RestMethod -Uri 'http://127.0.0.1:15081/api/health' -TimeoutSec 5
    if($health.environment -cne 'SIMULACAO_LOCAL' -or $health.realOrdersEnabled -isnot [bool] -or $health.realOrdersEnabled -or $health.testnetOrderEnabled -isnot [bool] -or $health.testnetOrderEnabled){throw 'Original RAC authority invalid.'}
}
function Assert-FreshNames {
    foreach($kind in @('container','volume','network')){
        $items=if($kind -eq 'container'){ @(Invoke-CandidateDocker @('ps','-a','--format','{{.Names}}')) }else{ @(Invoke-CandidateDocker @($kind,'ls','--format','{{.Name}}')) }
        if(@($items|Where-Object{$_ -like ('rac-candidate-'+$run+'*')}).Count -gt 0){throw 'Candidate name already exists.'}
        $owned=if($kind -eq 'container'){ @(Invoke-CandidateDocker @('ps','-a','--filter',('label='+$label),'--format','{{.ID}}')) }else{ @(Invoke-CandidateDocker @($kind,'ls','--filter',('label='+$label),'--format','{{.Name}}')) }
        if($owned.Count -ne 0){throw 'Candidate owner label already exists.'}
    }
}
function Stop-LogLensIfNeeded {
    if((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory -ge 8388608){return}
    $pairs=@(Invoke-CandidateDocker @('ps','-a','--filter','label=com.docker.compose.project=edwinat_loglens-desktop-extension','--format','{{.ID}}|{{.Names}}|{{.Labels}}'))
    if($pairs.Count -ne 2 -or @($pairs|Where-Object{$_ -match '^18cb6b81046f\|loglensbackend\|' -and $_ -match 'com\.docker\.compose\.service=loglensbackend(?:,|$)'}).Count -ne 1 -or @($pairs|Where-Object{$_ -match '^ee0f5c1d1322\|loglensdb\|' -and $_ -match 'com\.docker\.compose\.service=loglensdb(?:,|$)'}).Count -ne 1){throw 'LogLens identity mismatch.'}
    foreach($id in @($script:logBackend,$script:logDb)){
        if((ContainerState $id).Status -ne 'running'){throw 'LogLens was not running.'}
    }
    $script:logStopped=$true
    Invoke-CandidateDocker @('stop','-t','20',$script:logBackend)|Out-Null
    Invoke-CandidateDocker @('stop','-t','20',$script:logDb)|Out-Null
    Write-Output 'LOGLENS_STOPPED_AUTHORIZED'
}
function Restore-LogLens {
    $restored=$true
    if($script:logStopped){
        foreach($id in @($script:logDb,$script:logBackend)){
            try{
                if((ContainerState $id).Status -ne 'running'){Invoke-CandidateDocker @('start',$id)|Out-Null}
            }catch{$restored=$false}
            if($id -eq $script:logDb){Start-Sleep 5}
        }
    }
    $stable=0
    for($i=1;$i -le 12;$i++){
        $both=$true
        foreach($id in @($script:logDb,$script:logBackend)){
            try{
                $actual=((Invoke-CandidateDocker @('inspect','--format','{{.Id}}',$id))-join '').Trim()
                $state=ContainerState $id
                $health=if($null -eq $state.Health){'none'}else{$state.Health.Status}
                if($actual -cne $id -or $state.Status -ne 'running' -or $state.Restarting -or $health -notin @('none','healthy')){$both=$false}
            }catch{$both=$false}
        }
        if($both){$stable++}else{$stable=0}
        if($stable -ge 2){break}
        if($i -lt 12){Start-Sleep 5}
    }
    if($stable -lt 2){$restored=$false}
    Write-Output ('LOGLENS_RESTORED='+$restored)
    if(!$restored){$script:cleanupOk=$false}
}
function Demand-TlsRejected([string[]]$arguments) {
    $old=$ErrorActionPreference
    try{
        $ErrorActionPreference='Continue'
        $messages=@(& docker @arguments 2>&1)
        $exitCode=$LASTEXITCODE
        if($exitCode -eq 0 -or ($messages -join ' ') -notmatch '(?i)(certificate verify failed|certificate chain|certificate.*trust|hostname mismatch|target principal name is incorrect|self.signed certificate|certificate.*name mismatch)'){throw 'TLS negative not established.'}
    }finally{$ErrorActionPreference=$old}
}
function Get-TrustedSqlFailureClass([string]$message){
    if($message -match '(?i)(certificate|SSL Provider|TLS handshake|target principal name)'){return 'CERTIFICATE'}
    if($message -match '(?i)(script upgrade mode|not ready to accept new client connections|SQL Server is starting|database.+being recovered|error.+17187|error.+18401)'){return 'STARTUP'}
    if($message -match '(?i)(login failed|authentication failed|18456)'){return 'AUTH'}
    if($message -match '(?i)(timeout|timed out|time-out)'){return 'TIMEOUT'}
    if($message -match '(?i)(TCP Provider|connection refused|connection reset|network.related|server was not found|server is not accessible)'){return 'NETWORK'}
    return 'UNKNOWN'
}
function Invoke-TrustedSqlReadiness([string]$id){
    $old=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        for($attempt=1;$attempt -le 12;$attempt++){
            # Always same candidate SQL alias, same synthetic SA credential, mandatory TLS, no override.
            $messages=@(& docker exec -e SQLCMDPASSWORD $id /opt/mssql-tools18/bin/sqlcmd -S $plan.SqlAlias -U sa -N -b -l 5 -t 5 -h -1 -W -Q 'SET NOCOUNT ON; SELECT 1;' 2>&1)
            $code=$LASTEXITCODE
            if($code -eq 0){
                if(($messages -join '').Trim() -cne '1'){throw 'Unexpected trusted readiness receipt.'}
                Write-Output ('TLS_POSITIVE_ATTEMPT='+$attempt+' CLASS=OK EXIT=0')
                return
            }
            $class=Get-TrustedSqlFailureClass ($messages -join ' ')
            Write-Output ('TLS_POSITIVE_ATTEMPT='+$attempt+' CLASS='+$class+' EXIT='+$code)
            if($class -notin @('STARTUP','NETWORK','TIMEOUT')){throw 'Trusted TLS readiness refused.'}
            if($attempt -lt 12){Start-Sleep 5}
        }
        throw 'Trusted TLS readiness bounded timeout.'
    }finally{$ErrorActionPreference=$old}
}
# All resource IDs are recorded immediately and verified again before cleanup.
$containers=[Collections.Generic.List[object]]::new()
$volumes=[Collections.Generic.List[string]]::new()
$networkId=$null;$privateOwned=$false;$ok=$false;$cleanupOk=$true
$original=@(Get-OriginalProof)
if($original.Count -ne 9){throw 'RAC baseline missing.'}
if(((Invoke-CandidateDocker @('context','show')) -join '').Trim() -ne 'desktop-linux'){throw 'Wrong Docker context.'}
foreach($image in @($plan.SqlImage,$plan.ApiImage,$plan.WebImage)){Assert-CandidateImage $image}
if((HashManifest $PublishPath) -cne $PublishSha -or
    (Get-FileHash -LiteralPath (Join-Path $PublishPath 'RAC.CandidateBootstrap.dll')).Hash -cne 'E000AFC8321A2BA5B614D8CD6B30BB5BD0C45ED99D9D8520D315249B3D2BC697' -or
    (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'CandidateAuthRequest.cs')).Hash -cne '1579E651A6379DD81AE97E05447A6A69A03535B49716312EC0E142FDFC30EC07'){throw 'Publish manifest or auth helper mismatch.'}
$roleFile=Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'deploy\sql\runtime-role.sql'
if((Get-FileHash -LiteralPath $roleFile).Hash -cne '251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF'){throw 'Runtime role hash mismatch.'}
$logBackend='18cb6b81046f9dd8e5aefbf24557909e33d9fd3451a9d431b5a406cbac973a40'
$logDb='ee0f5c1d1322b6c8eb80de83b83d65809b07cd71a7df5d275ae8a9960f28d5f9'
$logStopped=$false;$phase='preflight'
Assert-FreshNames
try {
    Stop-LogLensIfNeeded
    DemandCapacity 8388608
    $phase='private-certs'
    if(Test-Path -LiteralPath $private){throw 'Private directory already exists.'}
    New-Item -ItemType Directory -Path $private|Out-Null
    $privateOwned=$true
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl=[Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    WritePrivate (Join-Path $private 'owner-marker') $run
    Set-Acl -LiteralPath $private -AclObject $acl
    $sa=New-CandidateSecret;$bootstrap=New-CandidateSecret;$runtime=New-CandidateSecret
    $owner=New-CandidateSecret;$dp=New-CandidateSecret
    if(@(@($sa,$bootstrap,$runtime,$owner,$dp)|Sort-Object -Unique).Count -ne 5){throw 'Synthetic secret collision.'}
    $openssl='C:\Program Files\Git\usr\bin\openssl.exe'
    if(!(Test-Path -LiteralPath $openssl)){throw 'OpenSSL not available.'}
    $ca=Join-Path $private 'ca.crt';$caKey=Join-Path $private 'ca.key'
    $cert=Join-Path $private 'server.crt';$key=Join-Path $private 'server.key'
    $csr=Join-Path $private 'server.csr';$ext=Join-Path $private 'extensions.txt'
    $config=Join-Path $private 'mssql.conf'
    OpenSSLChecked CA @('req','-x509','-newkey','rsa:2048','-nodes','-keyout',$caKey,'-out',$ca,'-days','1','-subj','/CN=RAC Candidate Synthetic CA','-addext','basicConstraints=critical,CA:TRUE')
    OpenSSLChecked CSR @('req','-newkey','rsa:2048','-nodes','-keyout',$key,'-out',$csr,'-subj',('/CN='+$plan.SqlAlias))
    WritePrivate $ext (@('basicConstraints=critical,CA:FALSE','keyUsage=critical,digitalSignature,keyEncipherment','extendedKeyUsage=serverAuth',('subjectAltName=DNS:'+$plan.SqlAlias)) -join [char]10)
    OpenSSLChecked SIGN @('x509','-req','-in',$csr,'-CA',$ca,'-CAkey',$caKey,'-CAcreateserial','-out',$cert,'-days','1','-extfile',$ext)
    OpenSSLChecked SAN @('verify','-CAfile',$ca,'-verify_hostname',$plan.SqlAlias,$cert)
    WritePrivate $config (@('[network]','forceencryption = 1','tlscert = /var/opt/mssql/server.crt','tlskey = /var/opt/mssql/server.key','tlsprotocols = 1.2')-join [char]10)
    $dpKey=Join-Path $private 'dp.key';$dpCert=Join-Path $private 'dp.crt';$dpPassword=Join-Path $private 'dp-password';$pfx=Join-Path $private 'dp.pfx'
    WritePrivate $dpPassword $dp
    OpenSSLChecked DP @('req','-x509','-newkey','rsa:2048','-nodes','-keyout',$dpKey,'-out',$dpCert,'-days','1','-subj','/CN=RAC Candidate Data Protection')
    OpenSSLChecked PFX @('pkcs12','-export','-in',$dpCert,'-inkey',$dpKey,'-out',$pfx,'-passout',('file:'+$dpPassword))
    $phase='network-sql-create'
    $networkId=((Invoke-CandidateDocker @('network','create','--internal','--label',$label,$plan.Network))-join '').Trim()
    if($networkId -cnotmatch '^[0-9a-f]{64}$'){throw 'Network ID mismatch.'}
    $net=((Invoke-CandidateDocker @('network','inspect','--format','{{.Id}}|{{.Internal}}|{{json .Labels}}',$networkId))-join '').Split('|',3)
    if($net[0] -cne $networkId -or $net[1] -ne 'true' -or ($net[2]|ConvertFrom-Json).'rac.candidate.run' -cne $run){throw 'Network isolation mismatch.'}
    New-OwnedVolume $plan.SqlVolume
    $env:MSSQL_SA_PASSWORD=$sa;$env:SQLCMDPASSWORD=$sa
    $sqlId=New-OwnedContainer (Get-CandidateSqlArguments $plan) $plan.Sql $plan.Network @($plan.SqlVolume)
    Remove-Item Env:MSSQL_SA_PASSWORD -ErrorAction SilentlyContinue
    foreach($file in @($cert,$key,$config)){Invoke-CandidateDocker @('cp',$file,($sqlId+':/var/opt/mssql/'))|Out-Null}
    Invoke-CandidateDocker @('cp',$ca,($sqlId+':/tmp/rac-ca.crt'))|Out-Null
    Invoke-CandidateDocker @('start',$sqlId)|Out-Null
    $phase='sql-tls-negative'
    $ready=$false
    for($i=1;$i -le 40;$i++){
        try{
            Invoke-CandidateDocker @('exec',$sqlId,'/bin/bash','-ec','exec 3<>/dev/tcp/127.0.0.1/1433; exec 3>&-')|Out-Null
            $ready=$true;break
        }catch{Start-Sleep 2}
    }
    if(!$ready){throw 'Candidate SQL TCP not ready.'}
    Demand-TlsRejected @('exec','-e','SQLCMDPASSWORD',$sqlId,'/opt/mssql-tools18/bin/sqlcmd',
        '-S','localhost','-U','sa','-N','-b','-l','5','-Q','SET NOCOUNT ON; SELECT 1;')
    Write-Output 'RAC_CANDIDATE_WRONG_HOST_CERT_REJECTED'
    $negativeName='rac-candidate-'+$run+'-negative-ca'
    $negArgs=@('create','--pull','never','--label',$label,'--name',$negativeName,'--network',$plan.Network,
        '--memory','384m','--cpus','0.5','-e','SQLCMDPASSWORD','--entrypoint','/opt/mssql-tools18/bin/sqlcmd',
        $plan.SqlImage,'-S',$plan.SqlAlias,'-U','sa','-N','-b','-l','5','-Q','SET NOCOUNT ON; SELECT 1;')
    $negativeId=New-OwnedContainer $negArgs $negativeName $plan.Network @()
    Demand-TlsRejected @('start','-a',$negativeId)
    if((ContainerState $negativeId).ExitCode -eq 0){throw 'Untrusted CA unexpectedly accepted.'}
    Write-Output 'RAC_CANDIDATE_UNTRUSTED_CA_REJECTED'
    Assert-OwnedContainer $negativeId $negativeName $run
    Invoke-CandidateDocker @('rm',$negativeId)|Out-Null
    [void]$containers.Remove(($containers|Where-Object{$_.Id -eq $negativeId}))
    $phase='sql-tls-positive'
    Invoke-TrustedSqlReadiness $sqlId
    Write-Output 'RAC_CANDIDATE_SQL_TLS_READY'
    $phase='sql-provision'
    $provision=Join-Path $private 'provision.sql'
    WritePrivate $provision (Get-CandidateSqlProvisioning $plan $bootstrap $runtime)
    Sql-File $provision 'master'

    $phase='secret-staging'
    foreach($kind in @('bootstrap','api','probe')){
        $stage=Join-Path $private $kind;New-Item -ItemType Directory -Path $stage|Out-Null
        Copy-Item -LiteralPath $ca -Destination (Join-Path $stage 'ca.crt')
        WritePrivate (Join-Path $stage 'run-id') $run
        if($kind -ne 'api'){
            WritePrivate (Join-Path $stage 'owner-password') $owner
            $cli=Join-Path $stage 'cli';New-Item -ItemType Directory -Path $cli|Out-Null
            Copy-Item -Path (Join-Path $PublishPath '*') -Destination $cli -Recurse
            if((HashManifest $cli) -cne $PublishSha){throw 'Staged CLI manifest mismatch.'}
        }
        switch($kind){
            'bootstrap' {
                WritePrivate (Join-Path $stage 'bootstrap-password') $bootstrap
                Stage-Volume $plan.BootstrapVolume $stage $kind
            }
            'api' {
                $connection='Server=tcp:'+$plan.SqlAlias+',1433;Database='+$plan.Database+';User Id='+$plan.RuntimeLogin+';Password='+$runtime+';Encrypt=True;TrustServerCertificate=False;Persist Security Info=False;'
                WritePrivate (Join-Path $stage 'runtime-connection') $connection
                Copy-Item -LiteralPath $dpPassword,$pfx -Destination $stage
                Stage-Volume $plan.ApiVolume $stage $kind
            }
            'probe' {Stage-Volume $plan.ProbeVolume $stage $kind}
        }
    }
    $phase='bootstrap-seed'
    Run-Cli $plan.BootstrapVolume 'seed'
    $phase='runtime-profile'
    $profile=Join-Path $private 'runtime-profile.sql'
    $guard="IF DB_NAME()<>N'$($plan.Database)' OR NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=0 AND name=N'RAC_Candidate_RunId' AND CONVERT(nvarchar(32),value)=N'$run') THROW 51000, 'Candidate scope mismatch', 1;"
    WritePrivate $profile ($guard+[char]10+[IO.File]::ReadAllText($roleFile)+[char]10+(Get-CandidateRuntimeGrant $plan))
    Sql-File $profile $plan.Database
    $labels=((Invoke-CandidateDocker @('volume','inspect','--format','{{json .Labels}}',$plan.BootstrapVolume))-join '')|ConvertFrom-Json
    if($labels.'rac.candidate.run' -cne $run){throw 'Bootstrap volume ownership mismatch.'}
    Invoke-CandidateDocker @('volume','rm',$plan.BootstrapVolume)|Out-Null
    [void]$volumes.Remove($plan.BootstrapVolume)
    DemandCapacity 5242880
    $phase='api-start'
    $apiId=New-OwnedContainer (Get-CandidateApiArguments $plan) $plan.ApiAlias $plan.Network @($plan.ApiVolume)
    $apiUser=((Invoke-CandidateDocker @('inspect','--format','{{.Config.User}}',$apiId))-join '').Trim()
    if($apiUser -ne '1654'){throw 'Candidate API user mismatch.'}
    Invoke-CandidateDocker @('start',$apiId)|Out-Null
    DemandCapacity 5242880
    $phase='web-start'
    $webId=New-OwnedContainer (Get-CandidateWebArguments $plan) $plan.WebAlias $plan.Network @()
    $webUser=((Invoke-CandidateDocker @('inspect','--format','{{.Config.User}}',$webId))-join '').Trim()
    if($webUser -ne '1654'){throw 'Candidate Web user mismatch.'}
    Invoke-CandidateDocker @('start',$webId)|Out-Null
    $phase='http-auth'
    Run-Cli $plan.ProbeVolume 'verify'
    $phase='worker-paper'
    # Observe the main Worker marker and PAPER monitor separately.
    $monitorOk=$false
    for($i=1;$i -le 35;$i++){
        $query="SET NOCOUNT ON; SELECT CASE WHEN (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)=62 AND NOT EXISTS(SELECT 1 FROM rac.Orders) AND NOT EXISTS(SELECT 1 FROM rac.Positions) AND NOT EXISTS(SELECT 1 FROM rac.TestnetOrders) AND NOT EXISTS(SELECT 1 FROM rac.PaperFills) AND NOT EXISTS(SELECT 1 FROM rac.PaperPositions) AND EXISTS(SELECT 1 FROM rac.PaperAccounts WHERE Running=0 AND RiskLocked=1) AND EXISTS(SELECT 1 FROM rac.PaperMonitorSamples) THEN 1 ELSE 0 END;"
        $result=Invoke-CandidateDocker @('exec','-e','SQLCMDPASSWORD',$sqlId,'/opt/mssql-tools18/bin/sqlcmd',
            '-S',$plan.SqlAlias,'-U','sa','-N','-b','-l','5','-d',$plan.Database,'-h','-1','-W','-Q',$query)
        if(($result -join '').Trim() -eq '1'){$monitorOk=$true;break}
        Start-Sleep 2
    }
    $markerCount=@((Invoke-CandidateDocker @('logs',$apiId))|Where-Object{$_ -match '^\s*RAC_WORKER_PAUSED_TICK_OK\s*$'}).Count
    if($markerCount -ne 1 -or !$monitorOk){throw 'Worker or PAPER proof incomplete.'}
    foreach($id in @($apiId,$webId,$sqlId)){
        $state=ContainerState $id
        if($state.Status -ne 'running'){throw 'Candidate service not running.'}
    }
    Write-Output 'RAC_CANDIDATE_WORKER_PAUSED_ONCE_OK'
    Write-Output 'RAC_CANDIDATE_PAPER_MONITOR_ZERO_ORDERS_OK'
    $ok=$true
}
catch {
    Write-Output ('RAC_CANDIDATE_FAILURE_PHASE='+$phase)
    throw 'Candidate startup failed.'
}
finally {
    try {
    Remove-Item Env:SQLCMDPASSWORD,Env:MSSQL_SA_PASSWORD -ErrorAction SilentlyContinue
    for($i=$containers.Count-1;$i -ge 0;$i--){
        $item=$containers[$i]
        try{
            Assert-OwnedContainer $item.Id $item.Name $run
            Invoke-CandidateDocker @('rm','-f',$item.Id)|Out-Null
        }catch{$cleanupOk=$false}
    }
    foreach($volume in $volumes){
        try{
            $labels=((Invoke-CandidateDocker @('volume','inspect','--format','{{json .Labels}}',$volume))-join '')|ConvertFrom-Json
            if($labels.'rac.candidate.run' -cne $run){throw 'Volume ownership mismatch.'}
            Invoke-CandidateDocker @('volume','rm',$volume)|Out-Null
        }catch{$cleanupOk=$false}
    }
    if($networkId){
        try{
            $labels=((Invoke-CandidateDocker @('network','inspect','--format','{{json .Labels}}',$networkId))-join '')|ConvertFrom-Json
            if($labels.'rac.candidate.run' -cne $run){throw 'Network ownership mismatch.'}
            Invoke-CandidateDocker @('network','rm',$networkId)|Out-Null
        }catch{$cleanupOk=$false}
    }
    if($privateOwned){
        try{
            if([IO.File]::ReadAllText((Join-Path $private 'owner-marker')) -cne $run){throw 'Private directory marker mismatch.'}
            Remove-Item -LiteralPath $private -Recurse -Force
        }catch{$cleanupOk=$false}
    }
    $after=@(Get-OriginalProof)
    $same=$after.Count -eq 9 -and @(Compare-Object $original $after).Count -eq 0
    if(!$same){$cleanupOk=$false}
    $remaining=@(Invoke-CandidateDocker @('ps','-a','--filter',('label='+$label),'--format','{{.ID}}'))
    $remainingVolumes=@(Invoke-CandidateDocker @('volume','ls','--filter',('label='+$label),'--format','{{.Name}}'))
    $remainingNetworks=@(Invoke-CandidateDocker @('network','ls','--filter',('label='+$label),'--format','{{.ID}}'))
    if($remaining.Count -ne 0 -or $remainingVolumes.Count -ne 0 -or $remainingNetworks.Count -ne 0 -or (Test-Path -LiteralPath $private)){$cleanupOk=$false}
    Write-Output ('RAC_CANDIDATE_CLEANUP_OK='+$cleanupOk)
    Write-Output ('RAC_ORIGINAL_IDS_UNCHANGED='+$same)
    }finally {Restore-LogLens}
}
if(!$ok -or !$cleanupOk){throw 'Candidate startup rehearsal not approved.'}
Write-Output 'RAC_CANDIDATE_STARTUP_62_OK'