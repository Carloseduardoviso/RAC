#Requires -Version 5.1
[CmdletBinding()]
param([string]$Runner=(Join-Path $PSScriptRoot 'Test-RacFullRecoveryIsolation.ps1'))
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
# Import only selected function definitions from the AST, never the runner body.
$tokens=$null;$errors=$null
$ast=[System.Management.Automation.Language.Parser]::ParseFile($Runner,[ref]$tokens,[ref]$errors)
if($errors.Count -ne 0){throw 'Runner parse failed.'}
$needed=@('Assert-DrillLabel','Assert-OwnedNetwork','Assert-OwnedVolume','Assert-OwnedContainer','Remove-OwnedContainer')
$definitions=@($ast.FindAll({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in $needed},$false))
if($definitions.Count -ne $needed.Count){throw 'Ownership helpers missing; cannot verify safely.'}
foreach($definition in $definitions){. ([scriptblock]::Create($definition.Extent.Text))}
$run='0123456789abcdef0123456789abcdef'
$network='rac-drill-'+$run+'-net'
$networkId='a'*64
$volume='rac-drill-'+$run+'-volume'
$item=[pscustomobject]@{Id=('b'*64);Name=('rac-drill-'+$run+'-api');Volume=''}
$containers=[Collections.Generic.List[object]]::new()
$containers.Add($item)
$script:labels='{"rac.drill.id":"'+$run+'"}'
$script:networkMeta="$networkId $network true"
$script:volumeMeta=$volume
$script:containerMeta="$($item.Id) /$($item.Name)"
$script:removes=0
function Invoke-Docker([string[]]$Arguments){
 if(($Arguments -join ' ') -match '\{\{index|rac\.drill\.id'){throw 'Native template quote regression.'}
 switch($Arguments[0]){
  'network'{
   if($Arguments[1] -ne 'inspect' -or $Arguments[-1] -ne $network){throw 'Unexpected network operation.'}
   switch($Arguments[3]){
    '{{.ID}} {{.Name}} {{.Internal}}' {return $script:networkMeta}
    '{{json .Labels}}' {return $script:labels}
    default {throw 'Bad network template.'}
   }
  }
  'volume'{
   if($Arguments[1] -ne 'inspect' -or $Arguments[-1] -ne $volume){throw 'Unexpected volume operation.'}
   switch($Arguments[3]){
    '{{.Name}}' {return $script:volumeMeta}
    '{{json .Labels}}' {return $script:labels}
    default {throw 'Bad volume template.'}
   }
  }
  'container'{
   if($Arguments[1] -ne 'inspect' -or $Arguments[-1] -ne $item.Id){throw 'Unexpected container operation.'}
   switch($Arguments[3]){
    '{{.Id}} {{.Name}}' {return $script:containerMeta}
    '{{json .Config.Labels}}' {return $script:labels}
    default {throw 'Bad container template.'}
   }
  }
  'rm'{
   if($Arguments.Count -ne 3 -or $Arguments[1] -ne '-f' -or $Arguments[2] -ne $item.Id){throw 'Unexpected remove target.'}
   $script:removes++
   return $item.Id
  }
  default {throw 'Unexpected Docker operation.'}
 }
}
function Expect-Reject([scriptblock]$body,[string]$name){
 $failed=$false
 try{& $body}catch{$failed=$true}
 if(!$failed){throw "FAIL $name"}
 "PASS $name"
}
Assert-OwnedNetwork; 'PASS network ID/name/internal/label'
Assert-OwnedVolume $volume; 'PASS volume name/label'
Assert-OwnedContainer $item; 'PASS container ID/name/label'
$script:networkMeta="$networkId $network false"
Expect-Reject {Assert-OwnedNetwork} 'non-internal network rejected'
$script:networkMeta=('c'*64)+" $network true"
Expect-Reject {Assert-OwnedNetwork} 'wrong network ID rejected'
$script:networkMeta="$networkId $network true"
$script:volumeMeta='foreign-volume'
Expect-Reject {Assert-OwnedVolume $volume} 'wrong volume identity rejected'
$script:volumeMeta=$volume
$script:labels='{"rac.drill.id":"foreign"}'
Expect-Reject {Remove-OwnedContainer $item} 'wrong label rejected before removal'
$script:labels='{}'
Expect-Reject {Remove-OwnedContainer $item} 'missing label rejected before removal'
$script:labels='{bad-json'
Expect-Reject {Remove-OwnedContainer $item} 'malformed label rejected before removal'
$script:labels='{"rac.drill.id":"'+$run+'"}'
$script:containerMeta="$($item.Id) /foreign-name"
Expect-Reject {Remove-OwnedContainer $item} 'wrong name rejected before removal'
$script:containerMeta=('c'*64)+" /$($item.Name)"
Expect-Reject {Remove-OwnedContainer $item} 'wrong container ID rejected before removal'
if($script:removes -ne 0){throw 'Unauthorized mock remove occurred.'}
'PASS zero remove operations on mismatch'
$script:containerMeta="$($item.Id) /$($item.Name)"
Remove-OwnedContainer $item
if($script:removes -ne 1 -or $containers.Count -ne 0){throw 'Owned mock removal not tracked.'}
'PASS exact owned ID removal tracked'
