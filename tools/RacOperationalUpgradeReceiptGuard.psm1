#Requires -Version 5.1
Set-StrictMode -Version Latest
# Pure declared-receipt validator. No I/O, connection, SQL generation or execution.
$script:Baseline='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB'
$script:Complete='8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0'
$script:Forward='87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23'
$script:Role='251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF'
$script:Probe='432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB'
$script:Source='ba40a889a5400a1ec1e7a868a301bf32b898e52e'
$script:CandidateSource='97924368f34fec4be2e120e8fdaf29f4b506c0f6'
$script:CandidateApiImage='sha256:9919cc694ddf345f1565d1352fc3db9b454224c6200045c6dabe80252a62f32b'
$script:CandidateWebImage='sha256:d0e700306929bd8219f742457785a4392252121ff12c04da5d6bb48857f30199'
function Assert-Fields([hashtable]$r,[string[]]$required) {
 if($null -eq $r -or $r.Count -ne $required.Count){throw 'Receipt field count mismatch.'}
 foreach($k in $required){if(-not ($r.Keys -ccontains $k) -or $null -eq $r[$k]){throw "Receipt missing exact $k."}}
}
function Assert-Text($value,[string]$expected,[string]$name) {
 if($value -isnot [string] -or $value -cne $expected){throw "Receipt rejected: $name."}
}
function Assert-Format($value,[string]$pattern,[string]$name) {
 if($value -isnot [string] -or $value -cnotmatch $pattern){throw "Receipt format rejected: $name."}
}
function Assert-Int($value,[int]$expected,[string]$name) {
 if($value -isnot [int] -or $value -ne $expected){throw "Receipt integer rejected: $name."}
}
function Assert-Bools([hashtable]$r,[string[]]$keys,[bool]$expected) {
 foreach($k in $keys){if($r[$k] -isnot [bool] -or $r[$k] -ne $expected){throw "Receipt boolean rejected: $k."}}
}
function Assert-HashFields([hashtable]$r,[string[]]$keys) {foreach($k in $keys){Assert-Format $r[$k] '\A[A-F0-9]{64}\z' $k}}
function Assert-OrderState([hashtable]$r) {
 Assert-Bools $r @('RealOrdersEnabled','TestnetOrderEnabled','PaperRunning') $false
 Assert-Bools $r @('PaperRiskLocked') $true
}
function Assert-TargetIdentity([hashtable]$r,[hashtable]$base) {
 foreach($k in @('RunId','DatabaseGuid','SqlContainerId')){Assert-Text $r[$k] $base[$k] $k}
 Assert-Int $r.DatabaseId $base.DatabaseId 'DatabaseId'
}
function Assert-TargetHistory([hashtable]$r,[int]$count,[string]$hash) {
 Assert-Int $r.HistoryCount $count 'HistoryCount';Assert-Text $r.HistorySha $hash 'HistorySha'
}
function Assert-RacOperationalPreflight {
 [CmdletBinding()]
 param([Parameter(Mandatory=$true)][hashtable]$Receipt,[Parameter(Mandatory=$true)][DateTimeOffset]$NowUtc)
 $r=$Receipt
 Assert-Fields $r @('RunId','HostName','DockerContext','Database','DatabaseId','DatabaseGuid','SqlContainerId','SourceCommit','CandidateSourceCommit','MaintenanceAuthorized','OriginalHealthy','BaselineDbccPassed','SqlSecurityStateVerified','ForwardSha','RoleSha','ProbeSha','BaselineHistorySha','BaselineCount','BaselineTableCount','BaselineRowsSha','BaselineAclSha','BaselineMembershipSha','BaselineSchemaSha','OrderStateSha','OriginalApiImageId','OriginalWebImageId','CandidateApiImageId','CandidateWebImageId','CandidateImagesRehearsed','RollbackImagesRetained','ServiceSpecificConfigValidated','DedicatedRuntimeMapped','TlsDpProtectionPreserved','RealOrdersEnabled','TestnetOrderEnabled','PaperRunning','PaperRiskLocked','WritersInventoried','WritersQuiesced','OtherWriterSessions','QuiescedUtc','BackupStartedUtc','BackupCompletedUtc','BackupDatabaseGuid','BackupHistorySha','BackupRowsSha','BackupSha','BackupCopyOnly','BackupChecksum','BackupVerifyOnly','BackupEncrypted','BackupRoundTripVerified','BackupRestoreProcedureValidated','BackupBaselineRestoredAndVerified')
 Assert-Format $r.RunId '\A[0-9a-f]{32}\z' 'RunId'
 Assert-Text $r.HostName 'DESKTOP-MI73RHO' 'HostName';Assert-Text $r.DockerContext 'desktop-linux' 'DockerContext'
 Assert-Text $r.Database 'RAC_Isolated' 'Database';if($r.DatabaseId -isnot [int] -or $r.DatabaseId -le 4){throw 'Receipt system database or invalid id.'}
 Assert-Format $r.DatabaseGuid '\A[0-9a-f]{32}\z' 'DatabaseGuid';Assert-Format $r.SqlContainerId '\A[0-9a-f]{64}\z' 'SqlContainerId'
 Assert-Text $r.SourceCommit $script:Source 'SourceCommit';Assert-Text $r.CandidateSourceCommit $script:CandidateSource 'CandidateSourceCommit'
 Assert-Text $r.ForwardSha $script:Forward 'ForwardSha';Assert-Text $r.RoleSha $script:Role 'RoleSha';Assert-Text $r.ProbeSha $script:Probe 'ProbeSha'
 Assert-Text $r.BaselineHistorySha $script:Baseline 'BaselineHistorySha';Assert-Int $r.BaselineCount 49 'BaselineCount';Assert-Int $r.BaselineTableCount 65 'BaselineTableCount'
 Assert-HashFields $r @('BaselineRowsSha','BaselineAclSha','BaselineMembershipSha','BaselineSchemaSha','OrderStateSha','BackupSha')
 $images=@($r.OriginalApiImageId,$r.OriginalWebImageId,$r.CandidateApiImageId,$r.CandidateWebImageId)
 foreach($id in $images){Assert-Format $id '\Asha256:[a-f0-9]{64}\z' 'ImageId'}
 Assert-Text $r.CandidateApiImageId $script:CandidateApiImage 'CandidateApiImageId';Assert-Text $r.CandidateWebImageId $script:CandidateWebImage 'CandidateWebImageId'
 if(@($images|Select-Object -Unique).Count -ne 4){throw 'Expected distinct pinned rollback and candidate image ids.'}
 Assert-Bools $r @('MaintenanceAuthorized','OriginalHealthy','BaselineDbccPassed','SqlSecurityStateVerified','CandidateImagesRehearsed','RollbackImagesRetained','ServiceSpecificConfigValidated','DedicatedRuntimeMapped','TlsDpProtectionPreserved','WritersInventoried','WritersQuiesced','BackupCopyOnly','BackupChecksum','BackupVerifyOnly','BackupEncrypted','BackupRoundTripVerified','BackupRestoreProcedureValidated','BackupBaselineRestoredAndVerified') $true
 Assert-OrderState $r;Assert-Int $r.OtherWriterSessions 0 'OtherWriterSessions'
 if($NowUtc.Offset -ne [TimeSpan]::Zero){throw 'Expected UTC clock.'}
 foreach($k in @('QuiescedUtc','BackupStartedUtc','BackupCompletedUtc')){
  if($r[$k] -isnot [DateTimeOffset] -or $r[$k].Offset -ne [TimeSpan]::Zero -or $r[$k] -gt $NowUtc){throw "Receipt timestamp rejected: $k."}
 }
 if($r.BackupStartedUtc -lt $r.QuiescedUtc -or $r.BackupCompletedUtc -lt $r.BackupStartedUtc -or ($NowUtc-$r.QuiescedUtc).TotalMinutes -gt 30){throw 'Receipt backup outside fresh quiesced window.'}
 Assert-Text $r.BackupDatabaseGuid $r.DatabaseGuid 'BackupDatabaseGuid'
 Assert-Text $r.BackupHistorySha $script:Baseline 'BackupHistorySha';Assert-Text $r.BackupRowsSha $r.BaselineRowsSha 'BackupRowsSha'
 'PREFLIGHT_RECEIPTS_CONSISTENT_NOT_EXECUTION_AUTHORITY'
}
function Assert-RacOperationalBeforeCommit {
 [CmdletBinding()]
 param([Parameter(Mandatory=$true)][hashtable]$Preflight,[Parameter(Mandatory=$true)][hashtable]$Receipt,[Parameter(Mandatory=$true)][DateTimeOffset]$NowUtc)
 Assert-RacOperationalPreflight -Receipt $Preflight -NowUtc $NowUtc|Out-Null
 $r=$Receipt
 Assert-Fields $r @('RunId','DatabaseGuid','DatabaseId','SqlContainerId','SameConnection','ExclusiveAdminLockHeld','TransactionCount','TransactionState','SameQuiescedWriters','HistoryCount','HistorySha','TableCount','ExistingRowsSha','MembershipSha','OrderStateSha','NewTablesEmpty','ProfileV2Effective','AppendOnlyMetadataVerified','InertObjectsDenied','NoUnexpectedAclChanges','AllThirteenBatchesVerified','RealOrdersEnabled','TestnetOrderEnabled','PaperRunning','PaperRiskLocked')
 Assert-TargetIdentity $r $Preflight;Assert-Int $r.TransactionCount 1 'TransactionCount';Assert-Int $r.TransactionState 1 'TransactionState'
 Assert-TargetHistory $r 62 $script:Complete;Assert-Int $r.TableCount 82 'TableCount'
 Assert-Text $r.ExistingRowsSha $Preflight.BaselineRowsSha 'ExistingRowsSha';Assert-Text $r.MembershipSha $Preflight.BaselineMembershipSha 'MembershipSha';Assert-Text $r.OrderStateSha $Preflight.OrderStateSha 'OrderStateSha'
 Assert-Bools $r @('SameConnection','ExclusiveAdminLockHeld','SameQuiescedWriters','NewTablesEmpty','ProfileV2Effective','AppendOnlyMetadataVerified','InertObjectsDenied','NoUnexpectedAclChanges','AllThirteenBatchesVerified') $true
 Assert-OrderState $r
 'TRANSACTION_RECEIPTS_CONSISTENT_NOT_EXECUTION_AUTHORITY'
}
function Assert-RacOperationalRollback {
 [CmdletBinding()]
 param([Parameter(Mandatory=$true)][hashtable]$Preflight,[Parameter(Mandatory=$true)][hashtable]$Receipt,[Parameter(Mandatory=$true)][DateTimeOffset]$NowUtc)
 Assert-RacOperationalPreflight -Receipt $Preflight -NowUtc $NowUtc|Out-Null
 $r=$Receipt;Assert-Fields $r @('RunId','DatabaseGuid','DatabaseId','SqlContainerId','TransactionCount','HistoryCount','HistorySha','TableCount','RowsSha','AclSha','MembershipSha','SchemaSha','OrderStateSha','DbccPassed','NoNewObjects','WritersStillQuiesced')
 Assert-TargetIdentity $r $Preflight;Assert-Int $r.TransactionCount 0 'TransactionCount';Assert-TargetHistory $r 49 $script:Baseline;Assert-Int $r.TableCount 65 'TableCount'
 foreach($mapping in @(@('RowsSha','BaselineRowsSha'),@('AclSha','BaselineAclSha'),@('MembershipSha','BaselineMembershipSha'),@('SchemaSha','BaselineSchemaSha'),@('OrderStateSha','OrderStateSha'))){Assert-Text $r[$mapping[0]] $Preflight[$mapping[1]] $mapping[0]}
 Assert-Bools $r @('DbccPassed','NoNewObjects','WritersStillQuiesced') $true
 'ROLLBACK_RECEIPTS_CONSISTENT_NOT_EXECUTION_AUTHORITY'
}
function Assert-RacOperationalReadiness {
 [CmdletBinding()]
 param([Parameter(Mandatory=$true)][hashtable]$Preflight,[Parameter(Mandatory=$true)][hashtable]$Receipt,[Parameter(Mandatory=$true)][DateTimeOffset]$NowUtc)
 Assert-RacOperationalPreflight -Receipt $Preflight -NowUtc $NowUtc|Out-Null
 $r=$Receipt;Assert-Fields $r @('RunId','DatabaseGuid','DatabaseId','SqlContainerId','HistoryCount','HistorySha','ApiImageId','WebImageId','ApiHealthy','WebHealthy','TlsProtectedRuntime','DbccPassed','OwnerAuthenticated','AnonymousDenied','DataProtectionPreserved','MonitoringWorkerProof','MainWorkerProof','OrderStateSha','RealOrdersEnabled','TestnetOrderEnabled','PaperRunning','PaperRiskLocked')
 Assert-TargetIdentity $r $Preflight;Assert-TargetHistory $r 62 $script:Complete
 Assert-Text $r.ApiImageId $Preflight.CandidateApiImageId 'ApiImageId';Assert-Text $r.WebImageId $Preflight.CandidateWebImageId 'WebImageId';Assert-Text $r.OrderStateSha $Preflight.OrderStateSha 'OrderStateSha'
 Assert-Bools $r @('ApiHealthy','WebHealthy','TlsProtectedRuntime','DbccPassed','OwnerAuthenticated','AnonymousDenied','DataProtectionPreserved','MonitoringWorkerProof','MainWorkerProof') $true
 Assert-OrderState $r
 'READINESS_RECEIPTS_CONSISTENT_NOT_HOMOLOGATION'
}
Export-ModuleMember -Function Assert-RacOperationalPreflight,Assert-RacOperationalBeforeCommit,Assert-RacOperationalRollback,Assert-RacOperationalReadiness
