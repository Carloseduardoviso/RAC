#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$runner=Join-Path $PSScriptRoot 'Test-RacSql2022LoopbackReadiness.ps1'
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($runner,[ref]$tokens,[ref]$errors)
if(@($errors).Count -ne 0){throw 'Parser failed.'}
$passed=0
function Pass([string]$label){$script:passed++;Write-Output "PASS $label"}
function Reject([scriptblock]$action,[string]$label){$failed=$false;try{& $action|Out-Null}catch{$failed=$true};if(!$failed){throw "Expected rejection: $label"};Pass $label}
Pass 'PowerShell parser'
$plan=& $runner
if($plan.Mode -ne 'PLAN_ONLY' -or !$plan.SyntheticOnly -or $plan.Query -ne 'SELECT 1' -or $plan.Endpoint -ne 'tcp:127.0.0.1,1433' -or $plan.Network -ne 'none' -or $plan.Mounts -ne 0 -or $plan.PublishedPorts -ne 0){throw 'Plan scope mismatch.'}
Pass 'default plan only synthetic query'
$text=[IO.File]::ReadAllText($runner)
if($text -match '(?i)Test-RacBackupEncryptedFile|\.bak\.enc|RESTORE\s+DATABASE|--mount|--publish|--volume|--network\s+bridge'){throw 'Unexpected prohibited source/mount/restore command.'}
Pass 'no data source, decrypt, restore or mount commands'
foreach($fn in @('Assert-ReadinessOwned','Assert-ReadinessIsolation','Get-CopyReadyCommand','Classify-CopyReadyResult')){
 $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 . ([scriptblock]::Create($node.Extent.Text))
}
$command=Get-CopyReadyCommand;if($command -notmatch '-S tcp:127\.0\.0\.1,1433 ' -or $command -notmatch 'SELECT 1;' -or $command -match '-S localhost'){throw 'Numeric transport drift.'}
Pass 'literal numeric TCP transport'
foreach($case in @(
 @(0,@('1'),'READY'),@(0,@('extra'),'INVALID_RESPONSE'),
 @(1,@('Sqlcmd login timeout expired'),'TIMEOUT'),@(1,@('TCP Provider connection refused'),'NETWORK_UNAVAILABLE'),
 @(1,@('Login failed'),'AUTH_REJECTED'),@(1,@('SSL Provider certificate error'),'TLS_REJECTED'),
 @(1,@('sh: command not found'),'TRANSPORT_ERROR'),@(124,@(),'TIMEOUT'),@(1,@('unknown'),'CLIENT_FAILURE')
)){if((Classify-CopyReadyResult $case[0] $case[1]) -cne $case[2]){throw 'Readiness status drift.'}}
Pass 'safe closed status categories'
$run='0123456789abcdef0123456789abcdef';$name="rac-sql2022-ready-$run";$image='sha256:'+'a'*64;$containerId='b'*64;$labelKey='rac.sqlreadiness.run'
$script:labelRun=$run;$script:limits='3221225472 2000000000 false false';$script:mode='none';$script:net='{"none":{}}';$script:ports='{}';$script:binds='null';$script:mounts='[]'
function DockerText([string[]]$Arguments){
 switch -Wildcard ($Arguments[3]){
 '{{.Id}} {{.Name}} {{.Image}}'{return "$containerId /$name $image"}
 '{{json .Config.Labels}}'{return '{"rac.sqlreadiness.run":"'+$script:labelRun+'"}'}
 '{{.HostConfig.Memory}}*'{return $script:limits}
 '{{.HostConfig.NetworkMode}}'{return $script:mode}
 '{{json .NetworkSettings.Networks}}'{return $script:net}
 '{{json .HostConfig.PortBindings}}'{return $script:ports}
 '{{json .HostConfig.Binds}}'{return $script:binds}
 '{{json .Mounts}}'{return $script:mounts}
 default{throw 'Unexpected mocked metadata.'}
 }
}
Assert-ReadinessIsolation;Pass 'isolated numeric readiness container metadata'
$script:limits='3221225472 3000000000 false false';Reject {Assert-ReadinessIsolation} 'CPU cap drift rejected';Assert-ReadinessOwned;Pass 'owned cleanup still possible after cap drift';$script:limits='3221225472 2000000000 false false'
$script:mode='bridge';Reject {Assert-ReadinessIsolation} 'network mode rejected';$script:mode='none'
$script:net='{"alien":{}}';Reject {Assert-ReadinessIsolation} 'network attachment rejected';$script:net='{"none":{}}'
$script:ports='{"1433/tcp":[{}]}';Reject {Assert-ReadinessIsolation} 'published port rejected';$script:ports='{}'
$script:binds='["alien:/var/opt/mssql"]';Reject {Assert-ReadinessIsolation} 'host bind rejected';$script:binds='null'
$script:mounts='[{"Type":"volume","Name":"alien"}]';Reject {Assert-ReadinessIsolation} 'any mount rejected';$script:mounts='[]'
$script:labelRun='other';Reject {Assert-ReadinessOwned} 'foreign cleanup label rejected'
Write-Output "SYNTHETIC_PS_GUARDS=$passed"
