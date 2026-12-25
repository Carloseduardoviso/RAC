# Review-only draft. No live path until RED/GREEN, exact candidate image pin and root review.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ApiImageId,[switch]$Execute)
$ErrorActionPreference='Stop'
if($ApiImageId -cnotmatch '^sha256:[0-9a-f]{64}$'){
    throw 'Expected exact API image ID.'
}
if($ApiImageId -cne 'sha256:999f9fd96ff4560ea69afbe8a5df338ed21c7d9e2b23809f39fbbaa880dfd0df'){
    throw 'API image must match rebuilt revision a544c457.'
}
$run=[guid]::NewGuid().ToString('N')
$prefix='rac-candidate-'+$run
$plan=[ordered]@{
    Run=$run; Network=$prefix+'-network'; OwnerLabel='rac.candidate.run='+$run
    SqlAlias='rac-candidate-sql-'+$run; Sql=$prefix+'-sql'; ApiAlias=$prefix+'-api'; WebAlias=$prefix+'-web'
    Database='RAC_Candidate_'+$run; BootstrapLogin='rac_bootstrap_'+$run
    RuntimeLogin='rac_runtime_'+$run; Owner='racown_'+$run
    SqlVolume=$prefix+'-sql-data'; BootstrapVolume=$prefix+'-bootstrap-secret'
    ApiVolume=$prefix+'-api-secret'; ProbeVolume=$prefix+'-probe-secret'
    SqlImage='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'
    WebImage='sha256:0f466312ea81dc639216a7e8f0f2126e5bf714da1a47f896023e55cf02f23054'
    ApiImage=$ApiImageId; MigrationCount=62
    NetworkInternal=$true; HostPorts=0; OperationalDatabase=$false; ExternalEgress=$false
    CandidateStarted=$false
}
# Deliberately no enable switch until the concrete orchestrator has been reviewed.
if($Execute){throw 'Candidate startup execution is disabled pending guard verification.'}
[pscustomobject]$plan

# The following functions are the concrete resource/command skeleton. None is invoked
# by this review-only file. A later reviewed runner must use them with its generated
# plan, pinned published CLI and owned resource registry; never with an operational target.

function New-CandidateSecret {
    $bytes=New-Object byte[] 24
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
        'RAC-Candidate!'+([BitConverter]::ToString($bytes).Replace('-','').ToLowerInvariant())
    } finally {
        $rng.Dispose()
        [Array]::Clear($bytes,0,$bytes.Length)
    }
}

function Invoke-CandidateDocker([string[]]$Arguments) {
    # Native output intentionally retained in memory only; no secret-bearing native output.
    $old=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        $result=@(& docker @Arguments 2>&1)
        if($LASTEXITCODE -ne 0){throw 'Candidate Docker command rejected.'}
        return $result
    } finally {$ErrorActionPreference=$old}
}

function Assert-CandidateImage([string]$Image) {
    if($Image -cnotmatch '^sha256:[0-9a-f]{64}$'){throw 'Invalid image pin.'}
    $id=Invoke-CandidateDocker @('image','inspect','--format','{{.Id}}',$Image)
    if(($id -join '').Trim() -cne $Image){throw 'Image pin missing or mismatched.'}
}

function Assert-OwnedContainer([string]$Id,[string]$ExpectedName,[string]$Run) {
    if($Id -cnotmatch '^[0-9a-f]{64}$'){throw 'Invalid container ID.'}
    $row=Invoke-CandidateDocker @('inspect','--format','{{.Id}}|{{.Name}}|{{json .Config.Labels}}',$Id)
    $parts=($row -join '').Split('|',3)
    if($parts.Count -ne 3 -or $parts[0] -cne $Id -or $parts[1] -cne ('/'+$ExpectedName)){
        throw 'Candidate container identity mismatch.'
    }
    $labels=$parts[2]|ConvertFrom-Json
    if($labels.'rac.candidate.run' -cne $Run){throw 'Candidate ownership label mismatch.'}
}

function Get-CandidateSqlProvisioning([hashtable]$Plan,[string]$BootstrapSecret,[string]$RuntimeSecret) {
    # No caller-selected identifiers. All derived from the canonical run GUID.
    if($Plan.Run -cnotmatch '^[0-9a-f]{32}$' -or $Plan.Database -cne ('RAC_Candidate_'+$Plan.Run) -or $Plan.BootstrapLogin -cne ('rac_bootstrap_'+$Plan.Run) -or $Plan.RuntimeLogin -cne ('rac_runtime_'+$Plan.Run) -or $BootstrapSecret -cnotmatch '^RAC-Candidate![0-9a-f]{48}$' -or $RuntimeSecret -cnotmatch '^RAC-Candidate![0-9a-f]{48}$' -or $BootstrapSecret -ceq $RuntimeSecret){throw 'Candidate provisioning scope invalid.'}
    $d=$Plan.Database;$b=$Plan.BootstrapLogin;$r=$Plan.RuntimeLogin;$g=$Plan.Run
    # Written only to the owner-only temporary directory, copied to the GUID SQL container.
    # Never print this text; it contains generated synthetic secrets.
    @"
IF DB_NAME() <> N'master' OR DB_ID(N'$d') IS NOT NULL THROW 51000, 'Unexpected bootstrap target', 1;
CREATE DATABASE [$d];
GO
CREATE LOGIN [$b] WITH PASSWORD=N'$BootstrapSecret', CHECK_POLICY=ON, CHECK_EXPIRATION=OFF;
CREATE LOGIN [$r] WITH PASSWORD=N'$RuntimeSecret', CHECK_POLICY=ON, CHECK_EXPIRATION=OFF;
GO
USE [$d];
EXEC sys.sp_addextendedproperty @name=N'RAC_Candidate_RunId',@value=N'$g';
CREATE USER [$b] FOR LOGIN [$b];
ALTER ROLE [db_owner] ADD MEMBER [$b];
CREATE USER [$r] FOR LOGIN [$r];
GO
"@
}

function Get-CandidateRuntimeGrant([hashtable]$Plan) {
    if($Plan.Run -cnotmatch '^[0-9a-f]{32}$' -or $Plan.Database -cne ('RAC_Candidate_'+$Plan.Run) -or $Plan.RuntimeLogin -cne ('rac_runtime_'+$Plan.Run)){throw 'Candidate runtime scope invalid.'}
    $d=$Plan.Database;$r=$Plan.RuntimeLogin;$g=$Plan.Run
    @"
USE [$d];
IF DB_NAME()<>N'$d' OR NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=0 AND name=N'RAC_Candidate_RunId' AND CONVERT(nvarchar(32),value)=N'$g')
    THROW 51000, 'Candidate marker mismatch', 1;
IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)<>62 THROW 51000, 'Candidate migration count mismatch', 1;
IF DATABASE_PRINCIPAL_ID(N'rac_runtime') IS NULL THROW 51000, 'Profile missing', 1;
ALTER ROLE [rac_runtime] ADD MEMBER [$r];
GO
"@
}

function Get-CandidateApiArguments([hashtable]$Plan) {
    # Default image user preserved, no host ports, no host binds, no egress network.
    @('create','--pull','never','--label',$Plan.OwnerLabel,'--name',$Plan.ApiAlias,
      '--network',$Plan.Network,'--network-alias',$Plan.ApiAlias,'--memory','1024m','--cpus','1',
      '--mount',('type=volume,src='+$Plan.ApiVolume+',dst=/run/rac-candidate,readonly'),
      '-e','ASPNETCORE_ENVIRONMENT=Production','-e','Rac__Sql__RequireProtectedRuntime=true',
      '-e','RealOrdersEnabled=false','-e','TestnetOrdersEnabled=false','-e','Paper__IndividualMemoryEnabled=false',
      '-e','Specialists__Daniel__Enabled=false','-e','Specialists__Gabriel__Enabled=false',
      '-e','Specialists__Rafael__Enabled=false','-e','Specialists__Samuel__Enabled=false',
      '-e','Specialists__Miguel__Enabled=false','-e','Specialists__Lucas__Enabled=false',
      '-e','RAC_SQLSERVER_CONNECTION_FILE=/run/rac-candidate/runtime-connection',
      '-e','SSL_CERT_FILE=/run/rac-candidate/ca.crt','-e','Rac__DataProtection__RequireEncryption=true',
      '-e','Rac__DataProtection__CertificatePath=/run/rac-candidate/dp.pfx',
      '-e','Rac__DataProtection__PasswordFile=/run/rac-candidate/dp-password',$Plan.ApiImage)
}

function Get-CandidateWebArguments([hashtable]$Plan) {
    @('create','--pull','never','--label',$Plan.OwnerLabel,'--name',$Plan.WebAlias,
      '--network',$Plan.Network,'--network-alias',$Plan.WebAlias,'--memory','512m','--cpus','0.5',
      '-e','ASPNETCORE_ENVIRONMENT=Production','-e',('RacApi__BaseUrl=http://'+$Plan.ApiAlias+':8080'),
      $Plan.WebImage)
}

function Get-CandidateSqlArguments([hashtable]$Plan) {
    # The generated MSSQL_SA_PASSWORD is passed by environment variable name only, not value.
    # Before start, stage CA, leaf cert/key and mssql.conf; the config requires forceencryption.
    $boot='cp /tmp/rac-ca.crt /usr/local/share/ca-certificates/rac-ca.crt && update-ca-certificates >/dev/null && chown mssql:mssql /var/opt/mssql/server.crt /var/opt/mssql/server.key /var/opt/mssql/mssql.conf && chmod 600 /var/opt/mssql/server.key && exec su -s /bin/sh -c /opt/mssql/bin/sqlservr mssql'
    @('create','--pull','never','--label',$Plan.OwnerLabel,'--name',$Plan.Sql,
      '--network',$Plan.Network,'--network-alias',$Plan.SqlAlias,'--memory','3g','--cpus','1.5',
      '--mount',('type=volume,src='+$Plan.SqlVolume+',dst=/var/opt/mssql'),
      '--user','0','-e','ACCEPT_EULA=Y','-e','MSSQL_PID=Developer',
      '-e','MSSQL_MEMORY_LIMIT_MB=1536','-e','MSSQL_SA_PASSWORD',
      '--entrypoint','/bin/sh',$Plan.SqlImage,'-c',$boot)
}