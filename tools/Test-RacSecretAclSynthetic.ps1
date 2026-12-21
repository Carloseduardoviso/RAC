[CmdletBinding()]
param([switch]$Execute)
$ErrorActionPreference='Stop'
if (!$Execute) {throw 'Specify -Execute for the synthetic ACL drill.'}
$dir=Join-Path $env:TEMP ('rac-acl-synthetic-'+[guid]::NewGuid().ToString('N'))
$path=Join-Path $dir 'synthetic.txt'
$current=[Security.Principal.WindowsIdentity]::GetCurrent().User
$everyone=[Security.Principal.SecurityIdentifier]::new('S-1-1-0')
$rights=[Security.AccessControl.FileSystemRights]::FullControl
$allow=[Security.AccessControl.AccessControlType]::Allow
$validator=Join-Path $PSScriptRoot 'Test-RacSecretAcl.ps1'
function Set-Restricted([string]$target,[bool]$directory) {
    if($directory){$acl=New-Object Security.AccessControl.DirectorySecurity}
    else{$acl=New-Object Security.AccessControl.FileSecurity}
    $acl.SetOwner($current)
    $acl.SetAccessRuleProtection($true,$false)
    if($directory){
        $rule=[Security.AccessControl.FileSystemAccessRule]::new($current,$rights,'ContainerInherit,ObjectInherit','None',$allow)
    } else {$rule=[Security.AccessControl.FileSystemAccessRule]::new($current,$rights,$allow)}
    $acl.AddAccessRule($rule)
    Set-Acl -LiteralPath $target -AclObject $acl
}
function Expect-Failure([string]$expected) {
    try { & $validator -Path $path; throw 'Validator accepted unsafe ACL.' }
    catch {
        if($_.Exception.Message -notlike "*$expected*"){throw}
        Write-Output "REJECTED $expected"
    }
}
try {
    New-Item -ItemType Directory -Path $dir | Out-Null
    Set-Restricted $dir $true
    Set-Content -LiteralPath $path -Value 'synthetic only' -Encoding Ascii
    Expect-Failure 'file ACL inheritance is enabled'
    Set-Restricted $path $false
    if ((& $validator -Path $path) -ne 'RAC_SECRET_ACL_OK') {throw 'Restricted ACL not accepted'}
    Write-Output 'APPROVED restricted file and parent'
    $acl=Get-Acl -LiteralPath $path
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($everyone,'Read',$allow))
    Set-Acl -LiteralPath $path -AclObject $acl
    Expect-Failure 'file ACL permits an unapproved identity'
    Set-Restricted $path $false
    $acl=Get-Acl -LiteralPath $dir
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($everyone,'Read',$allow))
    Set-Acl -LiteralPath $dir -AclObject $acl
    Expect-Failure 'parent directory ACL permits an unapproved identity'
    Set-Restricted $dir $true
    if ((& $validator -Path $path) -ne 'RAC_SECRET_ACL_OK') {throw 'Restored synthetic ACL not accepted'}
    Write-Output 'APPROVED restored synthetic ACL'
} finally {
    if(Test-Path -LiteralPath $dir){Remove-Item -LiteralPath $dir -Recurse -Force}
}
if(Test-Path -LiteralPath $dir){throw 'Synthetic cleanup incomplete'}
Write-Output 'RAC_SECRET_ACL_SYNTHETIC_OK'
