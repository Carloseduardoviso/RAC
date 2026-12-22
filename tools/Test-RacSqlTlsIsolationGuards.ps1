[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
# Extract only guard functions from the drill. Never execute its body or use Docker.
$source=Join-Path $PSScriptRoot 'Test-RacSqlTlsIsolation.ps1'
$tokens=$null;$errors=$null
$ast=[System.Management.Automation.Language.Parser]::ParseFile($source,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Drill parser rejected source'}
foreach($name in @('Check','LocalImage','RegisterContainer')){
 $nodes=@($ast.FindAll({param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true))
 if($nodes.Count -ne 1){throw "Missing unique guard $name"}
 . ([scriptblock]::Create($nodes[0].Extent.Text))
}
$id='synthetic'
$net='synthetic-network'
$cid='a'*64
$iid='sha256:'+('b'*64)
$ownedContainers=[System.Collections.Generic.List[string]]::new()
$mode='good'
function docker {
 $global:LASTEXITCODE=0
 $format=[string]$args[2]
 if($args[0] -eq 'image'){
  if($args[1] -ne 'inspect'){throw 'Unexpected image command'}
  if($mode -eq 'missing-image'){$global:LASTEXITCODE=1;return}
  if($args[3] -eq '{{.Id}}'){return $iid}
  if($args[3] -eq '{{json .Config}}'){
   if($mode -eq 'image-volume'){return '{"Volumes":{"/data":{}}}'}
   return '{}'
  }
 }
 if($args[0] -eq 'inspect' -and $args[3] -eq $cid){
  switch ($format){
   '{{json .Config.Labels}}' {
    if($mode -eq 'wrong-owner'){return '{"rac.tls.drill":"other"}'};return ('{"rac.tls.drill":"'+$id+'"}')
   }
   '{{json .HostConfig}}' {
    $config=@{NetworkMode=$net;PublishAllPorts=$false;PortBindings=@{};Binds=@();Privileged=$false;Memory=536870912;NanoCpus=500000000}
    switch($mode){
     'host-port'{$config.PortBindings=@{'1433/tcp'=@(@{HostPort='1433'})}}
     'unlimited-cpu'{$config.NanoCpus=0}
     'unlimited-memory'{$config.Memory=0}
     'foreign-net'{$config.NetworkMode='other'}
     'privileged'{$config.Privileged=$true}
     'bind'{$config.Binds=@('/foo:/bar')}
    }
    return ($config | ConvertTo-Json -Compress -Depth 6)
   }
   '{{json .Mounts}}' {
    if($mode -eq 'volume'){return '[{"Type":"volume","Name":"other"}]'}
    return '[]'
   }
  }
 }
 throw 'Unexpected Docker command in synthetic guard test'
}
function ExpectDenied([scriptblock]$action,[string]$expected){
 try{& $action;throw 'Guard accepted invalid case'}
 catch{if($_.Exception.Message -notlike "*$expected*"){throw}}
}
if((LocalImage 'synthetic-tag') -ne $iid){throw 'Pinned image mismatch'}
RegisterContainer $cid
if($ownedContainers.Count -ne 1 -or $ownedContainers[0] -ne $cid){throw 'Container ID not tracked'}
$mode='missing-image';ExpectDenied {LocalImage 'synthetic-tag'} 'Local image'
$mode='image-volume';ExpectDenied {LocalImage 'synthetic-tag'} 'declares volumes'
$mode='wrong-owner';ExpectDenied {RegisterContainer $cid} 'Ownership check failed'
foreach($mode in @('host-port','unlimited-cpu','unlimited-memory','foreign-net','privileged','bind')){
 ExpectDenied {RegisterContainer $cid} 'Unsafe container configuration'
}
$mode='volume';ExpectDenied {RegisterContainer $cid} 'persistent mounts'
$mode='good';ExpectDenied {RegisterContainer 'unexpected'} 'Invalid container identity'
Write-Output 'TLS_DRILL_SYNTHETIC_GUARDS_OK (13 cases; no real Docker commands)'
