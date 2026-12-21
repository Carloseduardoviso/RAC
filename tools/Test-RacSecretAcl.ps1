[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Path)
$ErrorActionPreference='Stop'
if ($env:OS -ne 'Windows_NT') {throw 'RAC secret ACL validation requires Windows.'}
$current=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$allowed=@($current,'S-1-5-18','S-1-5-32-544')

function Assert-RestrictedAcl($item,[string]$label) {
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "$label is a reparse point."
    }
    try { $acl=Get-Acl -LiteralPath $item.FullName -ErrorAction Stop }
    catch { throw "$label ACL could not be inspected." }
    if (!$acl.AreAccessRulesProtected) {throw "$label ACL inheritance is enabled."}
    $owner=$acl.GetOwner([Security.Principal.SecurityIdentifier]).Value
    if ($owner -notin $allowed) {throw "$label ACL owner is not approved."}
    $rules=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]))
    if (!$rules.Count) {throw "$label ACL is empty."}
    foreach($rule in $rules) {
        if ($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and
            $rule.IdentityReference.Value -notin $allowed) {
            throw "$label ACL permits an unapproved identity."
        }
    }
}

try { $item=Get-Item -LiteralPath $Path -Force -ErrorAction Stop }
catch {throw 'Secret file could not be located.'}
if ($item.PSIsContainer) {throw 'Secret path is not a file.'}
Assert-RestrictedAcl $item 'Secret file'
Assert-RestrictedAcl $item.Directory 'Secret parent directory'
# Ancestor junctions/symlinks can redirect a path even if the leaf ACL is correct.
$ancestor=$item.Directory
while ($ancestor) {
    if (($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'Secret path contains a reparse point.'
    }
    $ancestor=$ancestor.Parent
}
Write-Output 'RAC_SECRET_ACL_OK'
