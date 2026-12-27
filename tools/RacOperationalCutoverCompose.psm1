#Requires -Version 7.0
Set-StrictMode -Version Latest
$script:repo='C:\Users\Carlos Eduardo\source\repos\RAC'
$script:local='C:\Users\Carlos Eduardo\AppData\Local'
$script:envFile="$script:local\RAC-Isolated\secure-compose-env\compose.env"
$script:envSha='05154AD81A7A4C886F46CAE2AACC4B6FAF9C264EF348579331F5A2DABFDDCCC2'
$script:files=@(
 @("$script:repo\docker-compose.full.yaml",'4CFD9E47672E70DCA173616A8E2DD14E0316718941D3B8D42C4A9CAA8DF314A0'),
 @("$script:repo\compose.api.keys.yaml",'84BBA04EE7937C0034A62E7964B1FB62FEC084664C8D94A16B80AD14221BA762'),
 @("$script:repo\compose.api.egress-existing.yaml",'B642B6BCC88B3856C52D7FA9E304D9704DCD158A785972C0A3E5ACA49DC91339'),
 @("$script:repo\compose.agents.paper.yaml",'B2E7A32AEEE3B00E414E054F014650DC7AFFA19F154D5C058EA677A55B938C0B'),
 @("$script:local\RAC\compose.release-844ea88.yaml",'3F64652F5ADE01BA5264C691E1229D6AE97BBC22D3A650F3101AF4F818B6560A'),
 @("$script:local\RAC-Isolated\dp-protected-37640362ecf8\compose.dp-activated.yaml",'DD2F3F552E15308B39BBAA86E4FC82968BBD2BED14592271257B64B29830AF81'),
 @("$script:local\RAC-Isolated\sql-protected-e0fbbdc80724\compose.sql-tls-proposed.yaml",'87951DE811209DD5933104B677DFBE3EE13A98B5103A7D5A3B29008F589BB8C8'),
 @("$script:local\RAC-Isolated\sql-protected-e0fbbdc80724\compose.api-verified-sql-tls.yaml",'9B1D1E012F715D24D6BA35F6F78FA6F63E2204F8044D1C508A3683007394BE8D'),
 @("$script:local\RAC-Isolated\secure-compose-env\runtime-a087f844dff64253a387765ae06b3b6b\compose.runtime.yaml",'2646046F5DE052D899851E53127678803A4855B90DC562F2129A1F7397C218B5'),
 @("$script:local\RAC-Isolated\stage07-dynamic-db5e1515278848b2a864b2802ee6e0d1\compose.gabriel-dynamic.yaml",'BD71D6B888D7A401E446896CB9412734A775FE230DACC29F91A05FEB07B5D57A'))
$script:chains=@{api=@(0..9);web=@(0..4);sql=@(0,5,6)}
$script:configHashes=@{api='7ca9e8471ed4264c6ab53fe1f653f6ac4cd728ddde795bd1ab4f1dd75cd70f50';web='a873221d75222c8f5f3264aaabf50343b19a86e7af01a303f8dde35caa8c041f';sql='c72a8e0fe0af114c2c06d79a7be431f88248b063201196a6084da930dfc3eb5a'}
$script:ids=@{api='561b6f91ae8e7c0d1824167e3283241215d9b6c407955bb2a4cd5e1c149b5826';web='0ce525aeb99f30b8f9cc829a78e1a9e4e4f00c5ed36ad52dec1c0983e991ffa0';sql='d1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07'}
$script:originalImages=@{api='sha256:1ab07043a5b8a32ca3f9fbfcc6d68ac71be38583821fc1550b77ce7b8aa6ddc7';web='sha256:0e1e0095bb5a72054dd2a88bf0e9c35e0c8be76f2f816e3d3b10f2f6690c9ff1';sql='sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f'}
$script:candidateImages=@{api='sha256:9919cc694ddf345f1565d1352fc3db9b454224c6200045c6dabe80252a62f32b';web='sha256:d0e700306929bd8219f742457785a4392252121ff12c04da5d6bb48857f30199'}
$script:overlays=@{
 api=@("$script:local\RAC-Viso-Audit\operational-compose-pins-20261226\candidate-api.yaml",'70F761890742F0825FE338ED10873200F8B4AA147EAC9D44FE31F6DD6BB31475')
 web=@("$script:local\RAC-Viso-Audit\operational-compose-pins-20261226\candidate-web.yaml",'839A3F17CC9589FC88CDF3818BDFB33D44BE2AD29065D95EF6CCB566219D61A4')}
$script:matrix="$script:local\RAC\research\monthly\research-experiments-mvp16314239.json"
$script:metrics="$script:local\RAC-Isolated\metrics"
function Assert-FilePin([string]$Path,[string]$Sha){
 $f=Get-Item -LiteralPath $Path
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $Path).Hash -cne $Sha){throw 'Compose file pin refused.'}
}
function Read-Docker([string[]]$Arguments){
 $prior=$ErrorActionPreference;$ErrorActionPreference='Continue'
 try{$lines=@(& docker --context desktop-linux @Arguments 2>&1|ForEach-Object{[string]$_});$rc=$LASTEXITCODE}finally{$ErrorActionPreference=$prior}
 if($rc -ne 0){throw "Docker metadata command failed exit $rc."}
 $lines -join [Environment]::NewLine
}
function Get-Args([string]$Service,[bool]$Candidate){
 if($Service -cnotin @('api','web','sql') -or ($Candidate -and $Service -ceq 'sql')){throw 'Invalid compose service.'}
 $a=@('compose','--project-directory',$script:repo,'--env-file',$script:envFile,'-p','rac-isolated','--profile','initialized','--profile','monitoring')
 foreach($i in $script:chains[$Service]){$a+=@('-f',$script:files[$i][0])}
 if($Candidate){$a+=@('-f',$script:overlays[$Service][0])}
 return ,$a
}
function Normalize-Mount([string]$Value){
 if($Value -match '\A/run/desktop/mnt/host/([a-zA-Z])/(.+)\z'){
  return [IO.Path]::GetFullPath(($Matches[1].ToUpperInvariant()+':\'+$Matches[2].Replace('/','\')))
 }
 [IO.Path]::GetFullPath($Value.Replace('/','\'))
}
function Assert-RacOperationalComposePins {
 [CmdletBinding()]param()
 if($env:COMPUTERNAME -cne 'DESKTOP-MI73RHO' -or [IO.Path]::GetFullPath($env:LOCALAPPDATA) -cne $script:local){throw 'Wrong host/profile.'}
 if((Read-Docker @('context','inspect','desktop-linux','--format','{{.Endpoints.docker.Host}}')).Trim() -cne 'npipe:////./pipe/dockerDesktopLinuxEngine'){throw 'Docker context refused.'}
 Assert-FilePin $script:envFile $script:envSha
 foreach($f in $script:files){Assert-FilePin $f[0] $f[1]}
 foreach($s in @('api','web')){Assert-FilePin $script:overlays[$s][0] $script:overlays[$s][1]}
 $mat=(Read-Docker @('inspect','--format','{{range .Mounts}}{{if eq .Destination "/research/gabriel-matrix.json"}}{{.Source}}{{end}}{{end}}',$script:ids.api)).Trim()
 $met=(Read-Docker @('inspect','--format','{{range .Mounts}}{{if eq .Destination "/metrics"}}{{.Source}}{{end}}{{end}}','rac-isolated-container-metrics-1')).Trim()
 if((Normalize-Mount $mat) -cne $script:matrix -or (Normalize-Mount $met) -cne $script:metrics -or !(Test-Path -LiteralPath $script:matrix -PathType Leaf) -or !(Test-Path -LiteralPath $script:metrics -PathType Container)){throw 'Compose mount identity refused.'}
 $oldMatrix=$env:RAC_GABRIEL_MATRIX_PATH;$oldMetrics=$env:RAC_METRICS_DIR
 try{
  $env:RAC_GABRIEL_MATRIX_PATH=$script:matrix;$env:RAC_METRICS_DIR=$script:metrics
  foreach($s in @('api','web','sql')){
   $id=$script:ids[$s]
   $identity=(Read-Docker @('inspect','--format','{{.Id}}|{{.Image}}|{{.State.Running}}',$id)).Trim()
   if($identity -cne "$id|$($script:originalImages[$s])|true"){throw 'Original service identity refused.'}
   $l=(Read-Docker @('inspect','--format','{{json .Config.Labels}}',$id))|ConvertFrom-Json -AsHashtable
   $paths=@($script:chains[$s]|ForEach-Object{$script:files[$_][0]})
   if($l['com.docker.compose.project'] -cne 'rac-isolated' -or $l['com.docker.compose.service'] -cne $s -or $l['com.docker.compose.project.working_dir'] -cne $script:repo -or $l['com.docker.compose.project.config_files'] -cne ($paths -join ',') -or $l['com.docker.compose.config-hash'] -cne $script:configHashes[$s]){throw 'Original compose labels refused.'}
   $a=Get-Args $s $false
   $hash=(Read-Docker ($a+@('config','--hash',$s))).Trim()
   if($hash -cne "$s $($script:configHashes[$s])"){throw 'Effective original config hash refused.'}
   $orig=(Read-Docker ($a+@('config','--format','json')))|ConvertFrom-Json -AsHashtable
   $originalService=$orig.services[$s]
   if((Read-Docker @('image','inspect','--format','{{.Id}}',[string]$originalService.image)).Trim() -cne $script:originalImages[$s]){throw 'Original rollback image absent or drifted.'}
   if($s -ceq 'sql'){continue}
   $cand=(Read-Docker ((Get-Args $s $true)+@('config','--format','json')))|ConvertFrom-Json -AsHashtable
   $candidateService=$cand.services[$s]
   if([string]$candidateService.image -cne "rac-candidate-${s}:20261226-9792436" -or (Read-Docker @('image','inspect','--format','{{.Id}}',[string]$candidateService.image)).Trim() -cne $script:candidateImages[$s]){throw 'Candidate image absent or drifted.'}
   $candidateService.image=$originalService.image
   if((ConvertTo-Json -InputObject $candidateService -Depth 100 -Compress) -cne (ConvertTo-Json -InputObject $originalService -Depth 100 -Compress)){throw 'Candidate config differs beyond image.'}
  }
 }finally{$env:RAC_GABRIEL_MATRIX_PATH=$oldMatrix;$env:RAC_METRICS_DIR=$oldMetrics}
 [pscustomobject]@{OriginalServicePins=3;CandidateImageOnlyPins=2;ConfigHashVerified=$true;RollbackImagesRetained=$true;ServiceSpecificConfigValidated=$true;OriginalApiId=$script:ids.api;OriginalWebId=$script:ids.web;OriginalSqlId=$script:ids.sql;OriginalApiImage=$script:originalImages.api;OriginalWebImage=$script:originalImages.web;CandidateApiImage=$script:candidateImages.api;CandidateWebImage=$script:candidateImages.web}
}
Export-ModuleMember -Function Assert-RacOperationalComposePins