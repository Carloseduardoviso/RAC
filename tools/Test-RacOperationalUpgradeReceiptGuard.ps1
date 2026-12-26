#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$module=Join-Path $PSScriptRoot 'RacOperationalUpgradeReceiptGuard.psm1'
if(Test-Path -LiteralPath $module){Import-Module $module -Force}
$script:passed=0
function Pass($n){$script:passed++;Write-Output "PASS $n"}
function Reject([scriptblock]$body,$n){$failed=$false;try{& $body|Out-Null}catch{$failed=$true};if(!$failed){throw "Expected rejection: $n"};Pass $n}
$now=[DateTimeOffset]'2026-12-25T15:40:00+00:00'
$pre=@{
 RunId='0123456789abcdef0123456789abcdef';HostName='DESKTOP-MI73RHO';DockerContext='desktop-linux';Database='RAC_Isolated';DatabaseId=7;DatabaseGuid='e8c61958f9346d099a69389bd2c5c248';SqlContainerId=('a'*64);
 SourceCommit='ba40a889a5400a1ec1e7a868a301bf32b898e52e';CandidateSourceCommit='97924368f34fec4be2e120e8fdaf29f4b506c0f6';MaintenanceAuthorized=$true;OriginalHealthy=$true;BaselineDbccPassed=$true;SqlSecurityStateVerified=$true;
 ForwardSha='87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23';RoleSha='251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF';ProbeSha='432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB';
 BaselineHistorySha='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB';BaselineCount=49;BaselineTableCount=65;BaselineRowsSha=('A'*64);BaselineAclSha=('B'*64);BaselineMembershipSha=('C'*64);BaselineSchemaSha=('D'*64);OrderStateSha=('E'*64);
 OriginalApiImageId=('sha256:'+('b'*64));OriginalWebImageId=('sha256:'+('c'*64));CandidateApiImageId='sha256:9919cc694ddf345f1565d1352fc3db9b454224c6200045c6dabe80252a62f32b';CandidateWebImageId='sha256:d0e700306929bd8219f742457785a4392252121ff12c04da5d6bb48857f30199';CandidateImagesRehearsed=$true;RollbackImagesRetained=$true;ServiceSpecificConfigValidated=$true;DedicatedRuntimeMapped=$true;TlsDpProtectionPreserved=$true;
 RealOrdersEnabled=$false;TestnetOrderEnabled=$false;PaperRunning=$false;PaperRiskLocked=$true;WritersInventoried=$true;WritersQuiesced=$true;OtherWriterSessions=0;
 QuiescedUtc=$now.AddMinutes(-4);BackupStartedUtc=$now.AddMinutes(-3);BackupCompletedUtc=$now.AddMinutes(-2);
 BackupDatabaseGuid='e8c61958f9346d099a69389bd2c5c248';BackupHistorySha='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB';BackupRowsSha=('A'*64);BackupSha=('F'*64);BackupCopyOnly=$true;BackupChecksum=$true;BackupVerifyOnly=$true;BackupEncrypted=$true;BackupRoundTripVerified=$true;BackupRestoreProcedureValidated=$true;BackupBaselineRestoredAndVerified=$true
}
function CheckPre($r){Assert-RacOperationalPreflight -Receipt $r -NowUtc $now}
if((CheckPre $pre) -ne 'PREFLIGHT_RECEIPTS_CONSISTENT_NOT_EXECUTION_AUTHORITY'){throw 'Expected inert receipt validator marker'}
Pass 'consistent preflight fixture'
foreach($case in @(
 @('HostName','OTHER'),@('DockerContext','default'),@('Database','RAC'),@('DatabaseId',4),@('DatabaseId','7'),@('DatabaseGuid','not-guid'),@('SqlContainerId','short'),@('RunId','unsafe'),
 @('MaintenanceAuthorized','true'),@('MaintenanceAuthorized',$false),@('OriginalHealthy',$false),@('BaselineDbccPassed',$false),@('SqlSecurityStateVerified',$false),@('SourceCommit',('a'*40)),@('CandidateSourceCommit',('b'*40)),@('CandidateSourceCommit','ba40a889a5400a1ec1e7a868a301bf32b898e52e'),@('CandidateApiImageId',('sha256:'+('d'*64))),@('CandidateWebImageId',('sha256:'+('e'*64))),@('CandidateApiImageId',$pre.CandidateWebImageId),@('CandidateWebImageId',$pre.CandidateApiImageId),
 @('ForwardSha',('0'*64)),@('RoleSha',('0'*64)),@('ProbeSha',('0'*64)),@('BaselineHistorySha',('0'*64)),@('BaselineCount',50),@('BaselineTableCount',64),
 @('BaselineRowsSha','unknown'),@('CandidateApiImageId',$pre.OriginalApiImageId),@('CandidateWebImageId',$pre.OriginalWebImageId),@('CandidateImagesRehearsed',$false),@('RollbackImagesRetained',$false),@('ServiceSpecificConfigValidated',$false),@('DedicatedRuntimeMapped',$false),@('TlsDpProtectionPreserved',$false),
 @('RealOrdersEnabled',$true),@('RealOrdersEnabled','false'),@('TestnetOrderEnabled',$true),@('PaperRunning',$true),@('PaperRiskLocked',$false),@('WritersInventoried',$false),@('WritersQuiesced',$false),@('OtherWriterSessions',1),
 @('BackupStartedUtc',$now.AddMinutes(-5)),@('BackupCompletedUtc',$now.AddMinutes(1)),@('BackupCompletedUtc',$now.AddMinutes(-31)),@('BackupStartedUtc','2026-12-25T15:37:00Z'),@('BackupDatabaseGuid',('0'*32)),@('BackupHistorySha',('0'*64)),@('BackupRowsSha',('0'*64)),@('BackupSha','missing'),
 @('BackupCopyOnly',$false),@('BackupChecksum',$false),@('BackupVerifyOnly',$false),@('BackupEncrypted',$false),@('BackupRoundTripVerified',$false),@('BackupRestoreProcedureValidated',$false),@('BackupBaselineRestoredAndVerified',$false)
)){
 $r=$pre.Clone();$r[$case[0]]=$case[1]
 Reject {CheckPre $r} "preflight rejects $($case[0])"
}
$r=$pre.Clone();$r.Remove('BackupSha');Reject {CheckPre $r} 'missing receipt field'
$r=$pre.Clone();$r['Extra']='unexpected';Reject {CheckPre $r} 'unexpected receipt field'
$commit=@{RunId=$pre.RunId;DatabaseGuid=$pre.DatabaseGuid;DatabaseId=$pre.DatabaseId;SqlContainerId=$pre.SqlContainerId;SameConnection=$true;ExclusiveAdminLockHeld=$true;TransactionCount=1;TransactionState=1;SameQuiescedWriters=$true;HistoryCount=62;HistorySha='8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0';TableCount=82;ExistingRowsSha=$pre.BaselineRowsSha;MembershipSha=$pre.BaselineMembershipSha;OrderStateSha=$pre.OrderStateSha;NewTablesEmpty=$true;ProfileV2Effective=$true;AppendOnlyMetadataVerified=$true;InertObjectsDenied=$true;NoUnexpectedAclChanges=$true;AllThirteenBatchesVerified=$true;RealOrdersEnabled=$false;TestnetOrderEnabled=$false;PaperRunning=$false;PaperRiskLocked=$true}
function CheckCommit($r){Assert-RacOperationalBeforeCommit -Preflight $pre -Receipt $r -NowUtc $now}
if((CheckCommit $commit) -ne 'TRANSACTION_RECEIPTS_CONSISTENT_NOT_EXECUTION_AUTHORITY'){throw 'Expected inert transaction receipt marker'}
Pass 'consistent transaction fixture'
foreach($case in @(@('RunId',('f'*32)),@('DatabaseGuid',('f'*32)),@('DatabaseId',8),@('SqlContainerId',('f'*64)),@('SameConnection',$false),@('ExclusiveAdminLockHeld',$false),@('TransactionState',-1),@('TransactionCount',0),@('TransactionCount',2),@('SameQuiescedWriters',$false),@('HistoryCount',61),@('HistorySha',('0'*64)),@('TableCount',81),@('ExistingRowsSha',('0'*64)),@('MembershipSha',('0'*64)),@('OrderStateSha',('0'*64)),@('NewTablesEmpty',$false),@('ProfileV2Effective',$false),@('AppendOnlyMetadataVerified',$false),@('InertObjectsDenied',$false),@('NoUnexpectedAclChanges',$false),@('AllThirteenBatchesVerified',$false),@('RealOrdersEnabled',$true),@('TestnetOrderEnabled',$true),@('PaperRunning',$true),@('PaperRiskLocked',$false))){
 $r=$commit.Clone();$r[$case[0]]=$case[1];Reject {CheckCommit $r} "transaction rejects $($case[0])"
}
$rollback=@{RunId=$pre.RunId;DatabaseGuid=$pre.DatabaseGuid;DatabaseId=$pre.DatabaseId;SqlContainerId=$pre.SqlContainerId;TransactionCount=0;HistoryCount=49;HistorySha=$pre.BaselineHistorySha;TableCount=65;RowsSha=$pre.BaselineRowsSha;AclSha=$pre.BaselineAclSha;MembershipSha=$pre.BaselineMembershipSha;SchemaSha=$pre.BaselineSchemaSha;OrderStateSha=$pre.OrderStateSha;DbccPassed=$true;NoNewObjects=$true;WritersStillQuiesced=$true}
function CheckRollback($r){Assert-RacOperationalRollback -Preflight $pre -Receipt $r -NowUtc $now}
if((CheckRollback $rollback) -ne 'ROLLBACK_RECEIPTS_CONSISTENT_NOT_EXECUTION_AUTHORITY'){throw 'Expected inert rollback receipt marker'}
Pass 'consistent rollback fixture'
foreach($case in @(@('TransactionCount',1),@('HistoryCount',62),@('HistorySha',('0'*64)),@('RowsSha',('0'*64)),@('AclSha',('0'*64)),@('MembershipSha',('0'*64)),@('SchemaSha',('0'*64)),@('OrderStateSha',('0'*64)),@('DbccPassed',$false),@('NoNewObjects',$false),@('WritersStillQuiesced',$false))){
 $r=$rollback.Clone();$r[$case[0]]=$case[1];Reject {CheckRollback $r} "rollback rejects $($case[0])"
}
$ready=@{RunId=$pre.RunId;DatabaseGuid=$pre.DatabaseGuid;DatabaseId=$pre.DatabaseId;SqlContainerId=$pre.SqlContainerId;HistoryCount=62;HistorySha=$commit.HistorySha;ApiImageId=$pre.CandidateApiImageId;WebImageId=$pre.CandidateWebImageId;ApiHealthy=$true;WebHealthy=$true;TlsProtectedRuntime=$true;DbccPassed=$true;OwnerAuthenticated=$true;AnonymousDenied=$true;DataProtectionPreserved=$true;MonitoringWorkerProof=$true;MainWorkerProof=$true;OrderStateSha=$pre.OrderStateSha;RealOrdersEnabled=$false;TestnetOrderEnabled=$false;PaperRunning=$false;PaperRiskLocked=$true}
function CheckReady($r){Assert-RacOperationalReadiness -Preflight $pre -Receipt $r -NowUtc $now}
if((CheckReady $ready) -ne 'READINESS_RECEIPTS_CONSISTENT_NOT_HOMOLOGATION'){throw 'Expected inert readiness receipt marker'}
Pass 'consistent readiness fixture'
foreach($case in @(@('ApiImageId',$pre.OriginalApiImageId),@('WebImageId',$pre.OriginalWebImageId),@('ApiHealthy',$false),@('WebHealthy',$false),@('TlsProtectedRuntime',$false),@('DbccPassed',$false),@('OwnerAuthenticated',$false),@('AnonymousDenied',$false),@('DataProtectionPreserved',$false),@('MonitoringWorkerProof',$false),@('MainWorkerProof',$false),@('OrderStateSha',('0'*64)),@('RealOrdersEnabled',$true),@('TestnetOrderEnabled',$true),@('PaperRunning',$true),@('PaperRiskLocked',$false))){
 $r=$ready.Clone();$r[$case[0]]=$case[1];Reject {CheckReady $r} "readiness rejects $($case[0])"
}
Write-Output "PURE_GUARD_PASS=$script:passed"