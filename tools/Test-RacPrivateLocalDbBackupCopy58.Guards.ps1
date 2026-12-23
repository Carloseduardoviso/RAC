#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$runner=Join-Path $PSScriptRoot 'Test-RacPrivateLocalDbBackupCopy58.ps1'
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($runner,[ref]$tokens,[ref]$errors)
if(@($errors).Count -ne 0){throw 'Parser failed.'}
$passed=0
function Pass([string]$label){$script:passed++;Write-Output "PASS $label"}
function Reject([scriptblock]$action,[string]$label){$failed=$false;try{& $action|Out-Null}catch{$failed=$true};if(!$failed){throw "Expected rejection: $label"};Pass $label}
Pass 'PowerShell parser'
$plan=& $runner
if($plan.Mode -ne 'PLAN_ONLY' -or $plan.Target -ne 58 -or $plan.ForwardMigrations -ne 9 -or $plan.DefaultLocalDB -or $plan.OperationalSql){throw 'Default scope mismatch.'}
Pass 'plan-only no instance/backup'
$text=[IO.File]::ReadAllText($runner)
$pre=$text.IndexOf('--verify-private-localdb-instance-58')
$copy=$text.IndexOf('[IO.File]::Copy($source,$encrypted,$false)')
$decrypt=$text.IndexOf('Test-RacBackupEncryptedFile -Path $encrypted')
if($pre -lt 0 -or $copy -le $pre -or $decrypt -le $copy -or $text -match '(?im)^\s*Invoke-CopyDocker\s+@\(.{0,8}create|MSSQLLocalDB.+stop|MSSQLLocalDB.+delete'){
 throw 'Private pre-decrypt or scope order drift.'
}
Pass 'instance preflight before real copy/decrypt'
foreach($fn in @('Assert-OwnedInstance','Get-PrivateInstanceAcl','Assert-InstanceTree','Protect-InstanceDirectory')){
 $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fn},$true)
 if(!$node){throw 'Guard function missing.'}
 . ([scriptblock]::Create($node.Extent.Text))
}
$run=[guid]::NewGuid().ToString('N');$instance="RAC_Copy58_$run";$instanceMade=$true
$beforeInstances=@('MSSQLLocalDB');$currentIdentity=[Security.Principal.WindowsIdentity]::GetCurrent();$currentSid=$currentIdentity.User
$allowedSids=@(@($currentSid.Value,'S-1-5-18','S-1-5-32-544')|Select-Object -Unique)
$script:mockVersion='17.0.4025.3';$script:mockShared='';$script:mockOwner=$currentIdentity.Name;$script:mockName=('"'+$instance+'"')
function Get-PrivateInstances {@($beforeInstances)+@($instance)}
function Invoke-PrivateLocalTool([string[]]$Arguments){
 [pscustomobject]@{Code=0;Lines=@("Name: $script:mockName","Version: $script:mockVersion","Shared name: $script:mockShared","Owner: $script:mockOwner")}
}
Assert-OwnedInstance;Pass 'exact quoted owned instance accepted'
$script:mockName=$instance;Assert-OwnedInstance;Pass 'exact unquoted owned instance accepted'
$script:mockName='foreign';Reject {Assert-OwnedInstance} 'wrong instance identity rejected';$script:mockName=('"'+$instance+'"')
$script:mockShared='shared';Reject {Assert-OwnedInstance} 'shared instance rejected';$script:mockShared=''
$script:mockVersion='16.0.1000.0';Reject {Assert-OwnedInstance} 'wrong engine version rejected';$script:mockVersion='17.0.4025.3'
$script:mockOwner='foreign';Reject {Assert-OwnedInstance} 'foreign owner rejected';$script:mockOwner=$currentIdentity.Name
$beforeInstances=@('MSSQLLocalDB',$instance);Reject {Assert-OwnedInstance} 'preexisting named instance rejected';$beforeInstances=@('MSSQLLocalDB')
$instanceDir=Join-Path $env:LOCALAPPDATA "RAC-Viso-LocalInstance-ACLTEST-$run"
if(Test-Path -LiteralPath $instanceDir){throw 'Synthetic ACL dir collision.'}
try{
 [IO.Directory]::CreateDirectory($instanceDir)|Out-Null
 [IO.File]::WriteAllText((Join-Path $instanceDir 'synthetic-system.txt'),'synthetic only')
 $ownerBefore=([IO.Directory]::GetAccessControl($instanceDir,[Security.AccessControl.AccessControlSections]::Owner)).GetOwner([Security.Principal.SecurityIdentifier]).Value
 Protect-InstanceDirectory
 Assert-InstanceTree
 $ownerAfter=([IO.Directory]::GetAccessControl($instanceDir,[Security.AccessControl.AccessControlSections]::Owner)).GetOwner([Security.Principal.SecurityIdentifier]).Value
 if($ownerBefore -ne $ownerAfter){throw 'Owner changed by DACL-only protection.'}
 Pass 'DACL-only protection preserves owner'
 Protect-InstanceDirectory
 Assert-InstanceTree
 Pass 'already protected ACL accepted without rewrite'
 [IO.File]::WriteAllText((Join-Path $instanceDir 'synthetic-after.txt'),'synthetic only')
 Assert-InstanceTree
 Pass 'real Windows root/system file ACL protection and inheritance'
}finally{
 if(Test-Path -LiteralPath $instanceDir){
  foreach($name in @('synthetic-system.txt','synthetic-after.txt')){
   $path=Join-Path $instanceDir $name;if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}
  }
  [IO.Directory]::Delete($instanceDir,$false)
 }
}
if(Test-Path -LiteralPath $instanceDir){throw 'Synthetic dir residue.'}
Pass 'synthetic private instance tree cleanup'
Write-Output "PRIVATE_PS_GUARDS=$passed"
