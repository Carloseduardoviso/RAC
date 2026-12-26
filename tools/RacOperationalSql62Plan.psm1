#Requires -Version 5.1
Set-StrictMode -Version Latest
# Pure generator/collector text only. No invocation, database connection, Docker, secret,
# backup restoration or authorization by receipt is implemented here.
Import-Module (Join-Path $PSScriptRoot 'RacOperationalUpgradeReceiptGuard.psm1') -Force
$script:BaselineHistory='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB'
$script:TargetHistory='8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0'
$script:ForwardSha='87A06EA2D69E8F3BC9DD88814DE84DEA5E7799B40D2080DE31DD733341C14B23'
$script:RoleSha='251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF'
$script:ProbeSha='432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB'
$script:MetadataSha='62A30BBF8F752A338F71D9D338BAD3DA197684A2578F1283AEEC41B55979F089'
$script:Ids=@('20261222132256_RacUserSessions','20261222181839_OrganizationLeadershipDemandEvidence','20261222182415_OrganizationDepartmentRegistry','20261222184309_OrganizationTrainingAssessmentAudit','20261222192054_OrganizationLeadershipProposalEvidence','20261222192847_BrokerAccountMetadata','20261222195000_AgentEventOutboxCheckpoint','20261222200000_InstrumentArchive','20261223030000_BrainDepartmentGraphReceipt','20261223143414_BrainLessonReferenceNomination','20261223150000_LocalChecklistJob','20261223160000_LocalModelDraftRevision','20261223172000_KnowledgeAclReceipts')
$script:Objects=@('rac.UserSessions','rac.OrganizationLeadershipDemandEvidence','rac.OrganizationDepartments','rac.OrganizationDepartmentAssignments','rac.OrganizationDepartmentEvents','rac.OrganizationTrainingAssessments','rac.OrganizationLeadershipProposalEvidence','rac.BrokerAccountMetadata','rac.BrokerAccountMetadataEvents','dbo.RacAgentEventOutboxCheckpoint','rac_catalog.InstrumentRevisions','rac.BrainDepartmentGraphReceipts','rac.BrainLessonReferenceNominations','dbo.RacLocalChecklistJob','rac_ai.LocalModelDraftRevisions','rac_ai.KnowledgeAclDeclarations','rac_ai.KnowledgeAclReceiptEvents')
$script:Finance=@('Orders','Positions','PaperAccounts','PaperFills','PaperPositions','TestnetOrders','TestnetExecutionStates','RiskLocks','ProductionRiskPolicies','ProductionRiskPolicyAudits','SimulationCheckpoints','SpotPortfolioHoldings','SpotPortfolioSnapshots','PaperDecisionAudits','PaperChainDecisions','PaperAgentCursors','PaperMonitorAlerts','PaperMonitorSamples')
function Read-SqlPin([string]$Path,[string]$Hash){
 $f=Get-Item -LiteralPath $Path -ErrorAction Stop
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Regular pinned input required.'}
 $bytes=[IO.File]::ReadAllBytes($f.FullName);$sha=[Security.Cryptography.SHA256]::Create()
 try{$actual=[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','')}finally{$sha.Dispose()}
 if($actual -cne $Hash){throw 'Pinned SQL artifact SHA mismatch.'}
 [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xfeff)
}
function Get-HistoryCheck([int]$Count,[string]$Digest){
 @"
IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)<>$Count OR
 COALESCE(CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT STRING_AGG(CONVERT(varchar(max),MigrationId),CHAR(10))
  WITHIN GROUP(ORDER BY MigrationId) FROM dbo.__EFMigrationsHistory)),2),'')<>'$Digest'
 THROW 52001,'Operational migration history drift',1;
"@
}
function Get-DigestCapture {
 # Deterministic canonical format is local to this collector; never accept hash from
 # another collector. JSON stays in SQL memory; only hex digests/counts leave SQL.
 $finance=($script:Finance|ForEach-Object{"(N'$_')"}) -join ','
 @"
DROP TABLE IF EXISTS #RacOperationalCurrentCounts;
DROP TABLE IF EXISTS #RacOperationalCurrentDigests;
CREATE TABLE #RacOperationalCurrentCounts(SchemaName sysname NOT NULL,TableName sysname NOT NULL,[RowCount] bigint NOT NULL,PRIMARY KEY(SchemaName,TableName));
CREATE TABLE #RacOperationalCurrentDigests(Kind varchar(30) PRIMARY KEY,Digest char(64) NOT NULL);
DECLARE @s sysname,@t sysname,@n bigint,@q nvarchar(max),@j nvarchar(max),@schema nvarchar(max),@pk nvarchar(max);
DECLARE racCounts CURSOR LOCAL FAST_FORWARD FOR SELECT s.name,t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
 WHERE t.is_ms_shipped=0 AND NOT(s.name=N'dbo' AND t.name=N'__EFMigrationsHistory');
OPEN racCounts; FETCH NEXT FROM racCounts INTO @s,@t;
WHILE @@FETCH_STATUS=0 BEGIN
 SET @q=N'SELECT @n=COUNT_BIG(*) FROM '+QUOTENAME(@s)+N'.'+QUOTENAME(@t)+N';';
 EXEC sys.sp_executesql @q,N'@n bigint OUTPUT',@n=@n OUTPUT;
 INSERT #RacOperationalCurrentCounts VALUES(@s,@t,@n);
 FETCH NEXT FROM racCounts INTO @s,@t;
END;
CLOSE racCounts; DEALLOCATE racCounts;
SET @j=(SELECT SchemaName,TableName,[RowCount] FROM #RacOperationalCurrentCounts ORDER BY SchemaName COLLATE Latin1_General_100_BIN2,TableName COLLATE Latin1_General_100_BIN2 FOR JSON PATH,INCLUDE_NULL_VALUES);
INSERT #RacOperationalCurrentDigests VALUES('ROWS_SHA',CONVERT(varchar(64),HASHBYTES('SHA2_256',@j),2));
IF DATABASE_PRINCIPAL_ID('rac_runtime') IS NULL THROW 52002,'Missing runtime role',1;
SET @j=(SELECT p.class,p.major_id,p.minor_id,p.grantee_principal_id,p.grantor_principal_id,p.type,p.state
 FROM sys.database_permissions p ORDER BY p.class,p.major_id,p.minor_id,p.grantee_principal_id,p.grantor_principal_id,p.type,p.state FOR JSON PATH,INCLUDE_NULL_VALUES);
INSERT #RacOperationalCurrentDigests VALUES('ACL_SHA',CONVERT(varchar(64),HASHBYTES('SHA2_256',@j),2));
SET @j=(SELECT p.class,p.major_id,p.minor_id,p.grantee_principal_id,p.grantor_principal_id,p.type,p.state
 FROM sys.database_permissions p WHERE p.grantee_principal_id<>DATABASE_PRINCIPAL_ID('rac_runtime')
 ORDER BY p.class,p.major_id,p.minor_id,p.grantee_principal_id,p.grantor_principal_id,p.type,p.state FOR JSON PATH,INCLUDE_NULL_VALUES);
INSERT #RacOperationalCurrentDigests VALUES('EXTERNAL_ACL_SHA',CONVERT(varchar(64),HASHBYTES('SHA2_256',@j),2));
SET @j=(SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH,INCLUDE_NULL_VALUES);
INSERT #RacOperationalCurrentDigests VALUES('MEMBERSHIP_SHA',CONVERT(varchar(64),HASHBYTES('SHA2_256',@j),2));
-- Canonical schema fragments include column definitions, defaults/computed, indexes,
-- index columns, FK definitions, FK columns, constraints, triggers and procedures/views.
SET @schema=CONCAT(
 (SELECT schema_id,name,principal_id FROM sys.schemas ORDER BY schema_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT object_id,schema_id,name,principal_id,type,parent_object_id FROM sys.objects WHERE is_ms_shipped=0 ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT c.object_id,c.column_id,c.name,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.collation_name,c.is_nullable,c.is_identity,c.is_computed,c.default_object_id,c.rule_object_id
 FROM sys.columns c JOIN sys.objects o ON o.object_id=c.object_id WHERE o.is_ms_shipped=0 ORDER BY c.object_id,c.column_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT object_id,parent_object_id,parent_column_id,definition FROM sys.default_constraints ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT object_id,column_id,definition,is_persisted FROM sys.computed_columns ORDER BY object_id,column_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT i.object_id,i.index_id,i.name,i.type,i.is_unique,i.is_primary_key,i.is_unique_constraint,i.is_disabled,i.has_filter,i.filter_definition
 FROM sys.indexes i JOIN sys.objects o ON o.object_id=i.object_id WHERE o.is_ms_shipped=0 ORDER BY i.object_id,i.index_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT c.object_id,c.index_id,c.index_column_id,c.column_id,c.key_ordinal,c.is_descending_key,c.is_included_column
 FROM sys.index_columns c JOIN sys.objects o ON o.object_id=c.object_id WHERE o.is_ms_shipped=0 ORDER BY c.object_id,c.index_id,c.index_column_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT object_id,parent_object_id,referenced_object_id,key_index_id,is_disabled,is_not_trusted,delete_referential_action,update_referential_action FROM sys.foreign_keys ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT constraint_object_id,constraint_column_id,parent_object_id,parent_column_id,referenced_object_id,referenced_column_id FROM sys.foreign_key_columns ORDER BY constraint_object_id,constraint_column_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT object_id,parent_object_id,parent_column_id,definition,is_disabled,is_not_trusted FROM sys.check_constraints ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT object_id,parent_id,parent_class,name,is_disabled,is_instead_of_trigger FROM sys.triggers WHERE is_ms_shipped=0 ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES),N'|',
 (SELECT m.object_id,m.definition,m.uses_ansi_nulls,m.uses_quoted_identifier,m.execute_as_principal_id FROM sys.sql_modules m JOIN sys.objects o ON o.object_id=m.object_id
 WHERE o.is_ms_shipped=0 ORDER BY m.object_id FOR JSON PATH,INCLUDE_NULL_VALUES));
INSERT #RacOperationalCurrentDigests VALUES('SCHEMA_SHA',CONVERT(varchar(64),HASHBYTES('SHA2_256',@schema),2));
DECLARE @financial TABLE(TableName sysname PRIMARY KEY,Digest char(64) NULL);
INSERT @financial(TableName) VALUES $finance;
DECLARE racFinance CURSOR LOCAL FAST_FORWARD FOR SELECT TableName FROM @financial ORDER BY TableName;
OPEN racFinance; FETCH NEXT FROM racFinance INTO @t;
WHILE @@FETCH_STATUS=0 BEGIN
 IF OBJECT_ID(N'rac.'+QUOTENAME(@t),N'U') IS NULL THROW 52003,'Missing financial table',1;
 SELECT @pk=STRING_AGG(CONVERT(nvarchar(max),QUOTENAME(c.name)),N',') WITHIN GROUP(ORDER BY ic.key_ordinal)
 FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
 JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
 WHERE i.object_id=OBJECT_ID(N'rac.'+QUOTENAME(@t),N'U') AND i.is_primary_key=1 AND ic.key_ordinal>0;
 IF @pk IS NULL THROW 52003,'Financial primary key absent',1;
 -- SQL Server returns NULL for an empty scalar FOR JSON result. Prove
 -- emptiness independently and reject contradictions before canonicalizing.
 SET @q=N'SELECT @n=COUNT_BIG(*) FROM [rac].'+QUOTENAME(@t)+N'; SELECT @j=(SELECT * FROM [rac].'+QUOTENAME(@t)+N' ORDER BY '+@pk+N' FOR JSON PATH,INCLUDE_NULL_VALUES);';
 SET @n=NULL; SET @j=NULL;
 EXEC sys.sp_executesql @q,N'@n bigint OUTPUT,@j nvarchar(max) OUTPUT',@n=@n OUTPUT,@j=@j OUTPUT;
 IF @n IS NULL OR @n<0 OR NOT EXISTS(SELECT 1 FROM #RacOperationalCurrentCounts WHERE SchemaName=N'rac' AND TableName=@t AND [RowCount]=@n) THROW 52003,'Financial count not proved',1;
 IF @n=0 BEGIN
  IF @j IS NOT NULL AND @j<>N'[]' THROW 52003,'Financial empty JSON contradiction',1;
  SET @j=N'[]';
 END ELSE BEGIN
  IF @j IS NULL OR ISJSON(@j,ARRAY)<>1 THROW 52003,'Financial nonempty JSON missing',1;
  IF (SELECT COUNT_BIG(*) FROM OPENJSON(@j))<>@n THROW 52003,'Financial nonempty JSON count mismatch',1;
 END;
 UPDATE @financial SET Digest=CONVERT(varchar(64),HASHBYTES('SHA2_256',@j),2) WHERE TableName=@t;
 FETCH NEXT FROM racFinance INTO @t;
END;
CLOSE racFinance; DEALLOCATE racFinance;
IF EXISTS(SELECT 1 FROM @financial WHERE Digest IS NULL) THROW 52003,'Financial digest incomplete',1;
SET @j=(SELECT TableName,Digest FROM @financial ORDER BY TableName COLLATE Latin1_General_100_BIN2 FOR JSON PATH,INCLUDE_NULL_VALUES);
INSERT #RacOperationalCurrentDigests VALUES('ORDER_STATE_SHA',CONVERT(varchar(64),HASHBYTES('SHA2_256',@j),2));
"@
}
function Get-RacOperationalBaselineDigestSql62 {
 [CmdletBinding()]
 param([Parameter(Mandatory)][string]$Database)
 if($Database -cne 'RAC_Isolated' -and $Database -cnotmatch '\ARAC_UpgradeCopy_[a-f0-9]{32}\z'){throw 'Exact operational or GUID backup target required.'}
 @"
SET NOCOUNT ON; SET XACT_ABORT ON;
IF DB_NAME() COLLATE Latin1_General_100_BIN2<>N'$Database' OR DB_ID()<=4 THROW 52000,'Digest target mismatch',1;
$(Get-HistoryCheck 49 $script:BaselineHistory)
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 THROW 52001,'Baseline table inventory',1;
$(Get-DigestCapture)
SELECT Kind,Digest FROM #RacOperationalCurrentDigests ORDER BY Kind;
"@
}
function New-RacOperationalSql62Plan {
 [CmdletBinding()]
 param([Parameter(Mandatory)][hashtable]$Preflight,[Parameter(Mandatory)][DateTimeOffset]$NowUtc,
       [Parameter(Mandatory)][string]$ForwardPath,[Parameter(Mandatory)][string]$RolePath,
       [Parameter(Mandatory)][string]$ProbePath,[Parameter(Mandatory)][string]$MetadataModulePath)
 $r=$Preflight
 Assert-RacOperationalPreflight -Receipt $r -NowUtc $NowUtc|Out-Null
 $forward=Read-SqlPin $ForwardPath $script:ForwardSha
 $role=Read-SqlPin $RolePath $script:RoleSha
 $probe=Read-SqlPin $ProbePath $script:ProbeSha
 $metaSource=Read-SqlPin $MetadataModulePath $script:MetadataSha
 $blocks=[regex]::Matches($metaSource,'(?ms)^ \$extraAcl=@"\r?\n(?<sql>.*?)\r?\n"@\r?$')
 if($blocks.Count -ne 1){throw 'Metadata anchor drift.'}
 $metadata=$blocks[0].Groups['sql'].Value
 if($metadata.Contains('$') -or $metadata -match '(?im)^\s*(GO\b|:|!!)' -or !$metadata.Contains('THROW 51124') -or !$metadata.Contains('THROW 51121')){throw 'Pinned metadata shape mismatch.'}
 $blocks=[regex]::Matches($probe,'(?s)command\.CommandText = """\s*(?<sql>.*?)\s*""";')
 if($blocks.Count -ne 1){throw 'Runtime probe anchor drift.'}
 $probe=$blocks[0].Groups['sql'].Value
 $anchor="SELECT CASE WHEN IS_ROLEMEMBER('rac_runtime') = 1"
 if([regex]::Matches($probe,[regex]::Escape($anchor)).Count -ne 1){throw 'Runtime probe output drift.'}
 $probe=$probe.Replace($anchor,"SELECT @probeOutcome=CASE WHEN IS_ROLEMEMBER('rac_runtime') = 1").Replace("'","''")
 if($forward -match '(?im)^\s*(:|!!)|^[ \t]*GO[ \t]+\S' -or $role -match '(?im)^\s*(:|!!|GO\b)'){throw 'Unexpected artifact batch command.'}
 $batches=@([regex]::Split($forward,'(?im)^[ \t]*GO[ \t]*\r?$'))
 if($batches.Count -ne 14 -or $batches[13].Trim().Length -ne 0){throw 'Expected 13 literal GO batches.'}
 for($i=0;$i -lt 13;$i++){
  $m=[regex]::Matches($batches[$i],"(?is)INSERT\s+INTO\s+\[__EFMigrationsHistory\]\s*\(\[MigrationId\],\s*\[ProductVersion\]\)\s*VALUES\s*\(N'(\d{14}_[A-Za-z0-9_]+)',\s*N'10\.0\.5'\)")
  if($m.Count -ne 1 -or $m[0].Groups[1].Value -cne $script:Ids[$i]){throw 'Migration ID drift.'}
 }
 $id=$r.DatabaseId;$guid=$r.DatabaseGuid;$run=$r.RunId
 $qUtc=$r.QuiescedUtc.ToString('o',[Globalization.CultureInfo]::InvariantCulture)
 $bUtc=$r.BackupCompletedUtc.ToString('o',[Globalization.CultureInfo]::InvariantCulture)
 $identity=@"
IF DB_NAME() COLLATE Latin1_General_100_BIN2<>N'RAC_Isolated' OR DB_ID()<>$id
 OR NOT EXISTS(SELECT 1 FROM sys.database_recovery_status WHERE database_id=DB_ID() AND LOWER(REPLACE(CONVERT(varchar(36),database_guid),'-',''))='$guid')
 THROW 52000,'Operational target identity mismatch',1;
IF NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND state_desc='ONLINE'
 AND is_trustworthy_on=0 AND is_db_chaining_on=0 AND is_auto_update_stats_async_on=0 AND is_broker_enabled=1)
 OR EXISTS(SELECT 1 FROM sys.service_queues WHERE is_ms_shipped=0)
 OR EXISTS(SELECT 1 FROM sys.conversation_endpoints) OR EXISTS(SELECT 1 FROM sys.transmission_queue)
 THROW 52004,'Operational broker/security state drift',1;
IF NOT EXISTS(SELECT 1 FROM sys.database_principals u JOIN sys.server_principals l ON l.sid=u.sid
 JOIN sys.database_role_members m ON m.member_principal_id=u.principal_id
 JOIN sys.database_principals rp ON rp.principal_id=m.role_principal_id
 WHERE u.name=N'rac_api_runtime' AND l.name=N'rac_api_runtime' AND l.is_disabled=0 AND l.type='S' AND u.type='S' AND u.authentication_type_desc='INSTANCE' AND rp.name=N'rac_runtime' AND NOT EXISTS(SELECT 1 FROM sys.server_role_members rm WHERE rm.member_principal_id=l.principal_id) AND NOT EXISTS(SELECT 1 FROM sys.server_permissions p WHERE p.grantee_principal_id=l.principal_id AND NOT(p.class=100 AND p.major_id=0 AND p.permission_name='CONNECT SQL' AND p.state='G')))
 THROW 52004,'Runtime login mapping drift',1;
"@
 $noCompetition=@"
IF EXISTS(SELECT 1 FROM sys.dm_exec_sessions s WHERE s.is_user_process=1 AND s.session_id<>@@SPID AND s.database_id=DB_ID())
 OR EXISTS(SELECT 1 FROM sys.dm_exec_requests WHERE session_id<>@@SPID AND database_id=DB_ID())
 OR EXISTS(SELECT 1 FROM sys.dm_tran_locks WHERE resource_database_id=DB_ID() AND request_session_id<>@@SPID)
 OR EXISTS(SELECT 1 FROM sys.dm_tran_database_transactions d JOIN sys.dm_tran_session_transactions s ON s.transaction_id=d.transaction_id
 WHERE d.database_id=DB_ID() AND s.session_id<>@@SPID)
 THROW 52005,'Competing database activity',1;
"@
 $idleGuard="IF @@TRANCOUNT<>0 OR XACT_STATE()<>0 THROW 52006,'Expected idle owner',1;"
 $owner=@"
$identity
IF OBJECT_ID('tempdb..#RacOperationalOwner') IS NULL THROW 52007,'Operational owner absent',1;
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE DatabaseId=DB_ID() AND SessionId=@@SPID AND RunId='$run' AND DatabaseGuid='$guid')
 OR COALESCE(APPLOCK_MODE('public',N'RAC_OPERATIONAL_UPGRADE_62','Session'),'')<>'Exclusive'
 OR NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND user_access_desc='SINGLE_USER')
 THROW 52007,'Operational owner/lock/access drift',1;
$noCompetition
"@
 $financeState=@"
IF NOT EXISTS(SELECT 1 FROM rac.PaperAccounts) OR EXISTS(SELECT 1 FROM rac.PaperAccounts WHERE Running<>0 OR RiskLocked<>1)
 OR EXISTS(SELECT 1 FROM rac.TestnetExecutionStates WHERE Enabled<>0)
 THROW 52008,'PAPER/Testnet state drift',1;
"@
 $acquire=@"
SET NOCOUNT ON; SET XACT_ABORT ON;
$identity
$idleGuard
IF OBJECT_ID('tempdb..#RacOperationalOwner') IS NOT NULL THROW 52007,'Session already used',1;
IF NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND user_access_desc='MULTI_USER') THROW 52007,'Expected MULTI_USER baseline',1;
IF TODATETIMEOFFSET(SYSUTCDATETIME(),'+00:00') NOT BETWEEN CONVERT(datetimeoffset,'$bUtc') AND DATEADD(minute,30,CONVERT(datetimeoffset,'$qUtc'))
 THROW 52009,'Backup/quiescence window expired or clock drift',1;
$(Get-HistoryCheck 49 $script:BaselineHistory)
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 THROW 52001,'Baseline table inventory',1;
$financeState
$noCompetition
DECLARE @lockRc int;
EXEC @lockRc=sys.sp_getapplock @Resource=N'RAC_OPERATIONAL_UPGRADE_62',@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=0;
IF @lockRc<0 THROW 52007,'Operational administrative lock unavailable',1;
$noCompetition
ALTER DATABASE [RAC_Isolated] SET SINGLE_USER WITH NO_WAIT;
CREATE TABLE #RacOperationalOwner(DatabaseId int,DatabaseGuid char(32),SessionId int,RunId char(32),Outcome varchar(20) NOT NULL);
INSERT #RacOperationalOwner VALUES(DB_ID(),'$guid',@@SPID,'$run','ACQUIRED');
$owner
SELECT 'RAC_OPERATIONAL_EXCLUSIVE_OWNER_OK' AS Marker;
"@
 $expected=($script:Objects|ForEach-Object{"(N'$_')"}) -join ','
 $digestChecks=@"
IF EXISTS(SELECT 1 FROM (VALUES ('ROWS_SHA','$($r.BaselineRowsSha)'),('ACL_SHA','$($r.BaselineAclSha)'),
 ('MEMBERSHIP_SHA','$($r.BaselineMembershipSha)'),('SCHEMA_SHA','$($r.BaselineSchemaSha)'),('ORDER_STATE_SHA','$($r.OrderStateSha)')) e(k,h)
 WHERE NOT EXISTS(SELECT 1 FROM #RacOperationalCurrentDigests d WHERE d.Kind=e.k AND d.Digest=e.h))
 THROW 52010,'Operational baseline digest differs from fresh verified backup receipts',1;
"@
 $baseline=@"
$owner
$idleGuard
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome='ACQUIRED') THROW 52007,'Baseline phase mismatch',1;
$(Get-HistoryCheck 49 $script:BaselineHistory)
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 THROW 52001,'Baseline table inventory',1;
CREATE TABLE #RacOperationalNewObjects(ObjectName nvarchar(256) PRIMARY KEY);
INSERT #RacOperationalNewObjects VALUES $expected;
IF EXISTS(SELECT 1 FROM #RacOperationalNewObjects WHERE OBJECT_ID(ObjectName,'U') IS NOT NULL) THROW 52001,'Expected new objects already exist',1;
$(Get-DigestCapture)
$digestChecks
SELECT * INTO #RacOperationalBaselineCounts FROM #RacOperationalCurrentCounts;
SELECT * INTO #RacOperationalBaselineDigests FROM #RacOperationalCurrentDigests;
SELECT Digest INTO #RacOperationalFinancial FROM #RacOperationalCurrentDigests WHERE Kind='ORDER_STATE_SHA';
SELECT MigrationId,ProductVersion INTO #RacOperationalExpectedHistory FROM dbo.__EFMigrationsHistory;
UPDATE #RacOperationalOwner SET Outcome='BASELINE';
SELECT 'RAC_OPERATIONAL_BASELINE_49_OK' AS Marker;
"@
 $txGuard=@"
$owner
IF @@TRANCOUNT<>1 OR XACT_STATE()<>1 OR COALESCE(APPLOCK_MODE('public',N'RAC_OPERATIONAL_62_TRANSACTION','Transaction'),'')<>'Exclusive'
 OR NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome='TRANSACTION') THROW 52006,'Operational transaction/lock drift',1;
"@
 $begin=@"
$owner
$idleGuard
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome='BASELINE') THROW 52007,'Missing baseline proof',1;
IF TODATETIMEOFFSET(SYSUTCDATETIME(),'+00:00') NOT BETWEEN CONVERT(datetimeoffset,'$bUtc') AND DATEADD(minute,30,CONVERT(datetimeoffset,'$qUtc')) THROW 52009,'Backup window expired before DDL',1;
SET XACT_ABORT ON; BEGIN TRANSACTION;
DECLARE @lockTx int;
EXEC @lockTx=sys.sp_getapplock @Resource=N'RAC_OPERATIONAL_62_TRANSACTION',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=0;
IF @lockTx<0 THROW 52007,'Transaction lock unavailable',1;
UPDATE #RacOperationalOwner SET Outcome='TRANSACTION';
$txGuard
"@
 $apply=@(for($i=0;$i -lt 13;$i++){
  $migration=$script:Ids[$i];$count=50+$i
  @"
$txGuard
$($batches[$i])
$txGuard
INSERT #RacOperationalExpectedHistory VALUES(N'$migration',N'10.0.5');
IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)<>$count
 OR EXISTS(SELECT MigrationId,ProductVersion FROM dbo.__EFMigrationsHistory EXCEPT SELECT MigrationId,ProductVersion FROM #RacOperationalExpectedHistory)
 OR EXISTS(SELECT MigrationId,ProductVersion FROM #RacOperationalExpectedHistory EXCEPT SELECT MigrationId,ProductVersion FROM dbo.__EFMigrationsHistory)
 THROW 52011,'Expected migration prefix',1;
SELECT 'RAC_OPERATIONAL_BATCH_$($i+1)_OK' AS Marker;
"@
 })
 $roleStep="$txGuard"+[Environment]::NewLine+$role+[Environment]::NewLine+$txGuard
 $profile=@"
DECLARE @p int=NULL;
EXECUTE AS USER=N'rac_api_runtime';
BEGIN TRY
 EXEC sys.sp_executesql N'$probe',N'@probeOutcome int OUTPUT',@probeOutcome=@p OUTPUT;
 REVERT;
END TRY
BEGIN CATCH
 REVERT;
 THROW;
END CATCH;
IF COALESCE(@p,-1)<>1 THROW 52012,'Runtime v2 probe failed',1;
$metadata
"@
 $verifyForward=@"
$(Get-HistoryCheck 62 $script:TargetHistory)
IF EXISTS(SELECT MigrationId,ProductVersion FROM dbo.__EFMigrationsHistory EXCEPT SELECT MigrationId,ProductVersion FROM #RacOperationalExpectedHistory)
 OR EXISTS(SELECT MigrationId,ProductVersion FROM #RacOperationalExpectedHistory EXCEPT SELECT MigrationId,ProductVersion FROM dbo.__EFMigrationsHistory)
 THROW 52011,'History prefix final drift',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>82 OR EXISTS(SELECT 1 FROM #RacOperationalNewObjects WHERE OBJECT_ID(ObjectName,'U') IS NULL)
 THROW 52013,'Expected new objects absent',1;
$financeState
$(Get-DigestCapture)
IF EXISTS(SELECT * FROM #RacOperationalBaselineCounts EXCEPT SELECT * FROM #RacOperationalCurrentCounts)
 OR EXISTS(SELECT 1 FROM #RacOperationalCurrentCounts c WHERE NOT EXISTS(SELECT 1 FROM #RacOperationalBaselineCounts b WHERE b.SchemaName=c.SchemaName AND b.TableName=c.TableName)
 AND (c.[RowCount]<>0 OR NOT EXISTS(SELECT 1 FROM #RacOperationalNewObjects n WHERE n.ObjectName=c.SchemaName+N'.'+c.TableName)))
 THROW 52013,'Expected new objects empty and original counts unchanged',1;
IF EXISTS(SELECT Kind,Digest FROM #RacOperationalBaselineDigests WHERE Kind IN('EXTERNAL_ACL_SHA','MEMBERSHIP_SHA','ORDER_STATE_SHA') EXCEPT SELECT Kind,Digest FROM #RacOperationalCurrentDigests)
 OR EXISTS(SELECT Digest FROM #RacOperationalFinancial EXCEPT SELECT Digest FROM #RacOperationalCurrentDigests WHERE Kind='ORDER_STATE_SHA')
 THROW 52014,'External ACL/membership/financial digest drift',1;
$profile
"@
 $beforeCommit=@"
$txGuard
$verifyForward
$txGuard
IF TODATETIMEOFFSET(SYSUTCDATETIME(),'+00:00') NOT BETWEEN CONVERT(datetimeoffset,'$bUtc') AND DATEADD(minute,30,CONVERT(datetimeoffset,'$qUtc')) THROW 52009,'Backup window expired before commit',1;
DROP TABLE IF EXISTS #RacOperationalPrecommitDigests;
SELECT * INTO #RacOperationalPrecommitDigests FROM #RacOperationalCurrentDigests;
SELECT 'RAC_OPERATIONAL_PRECOMMIT_62_OK' AS Marker;
"@
 $commit=@"
$beforeCommit
COMMIT TRANSACTION;
$owner
$idleGuard
UPDATE #RacOperationalOwner SET Outcome='COMMITTED';
SELECT 'RAC_OPERATIONAL_COMMIT_62_OK' AS Marker;
"@
 $rollback=@"
$owner
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome IN('BASELINE','TRANSACTION')) THROW 52006,'Rollback phase refused',1;
IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
$owner
$idleGuard
-- Transaction rollback also rolls back the phase update and expected-history temp rows.
UPDATE #RacOperationalOwner SET Outcome='ROLLBACK_PENDING';
"@
 $verifyUntouched=@"
$owner
$idleGuard
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome IN('ACQUIRED','BASELINE')) THROW 52007,'Pre-DDL recovery phase refused',1;
$(Get-HistoryCheck 49 $script:BaselineHistory)
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 THROW 52013,'Pre-DDL table inventory drift',1;
$(Get-DigestCapture)
$digestChecks
$financeState
DBCC CHECKDB WITH NO_INFOMSGS, ALL_ERRORMSGS;
$owner
UPDATE #RacOperationalOwner SET Outcome='ROLLED_BACK';
SELECT 'RAC_OPERATIONAL_UNTOUCHED_49_OK' AS Marker;
"@
 $verifyRollback=@"
$owner
$idleGuard
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome IN('ROLLBACK_PENDING','BASELINE','ROLLED_BACK')) THROW 52007,'Rollback outcome unknown',1;
$(Get-HistoryCheck 49 $script:BaselineHistory)
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 OR EXISTS(SELECT 1 FROM #RacOperationalNewObjects WHERE OBJECT_ID(ObjectName,'U') IS NOT NULL)
 THROW 52013,'Rollback schema inventory drift',1;
$(Get-DigestCapture)
$digestChecks
IF EXISTS(SELECT * FROM #RacOperationalBaselineCounts EXCEPT SELECT * FROM #RacOperationalCurrentCounts)
 OR EXISTS(SELECT * FROM #RacOperationalCurrentCounts EXCEPT SELECT * FROM #RacOperationalBaselineCounts)
 THROW 52010,'Rollback aggregate inventory drift',1;
$financeState
DBCC CHECKDB WITH NO_INFOMSGS, ALL_ERRORMSGS;
$owner
UPDATE #RacOperationalOwner SET Outcome='ROLLED_BACK';
SELECT 'RAC_OPERATIONAL_ROLLBACK_49_OK' AS Marker;
"@
 $verifyCommit=@"
$owner
$idleGuard
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome IN('COMMITTED','VERIFIED_62')) THROW 52007,'Commit outcome unknown',1;
$verifyForward
IF OBJECT_ID('tempdb..#RacOperationalPrecommitDigests') IS NULL THROW 52014,'Precommit digest proof missing',1;
IF EXISTS(SELECT * FROM #RacOperationalPrecommitDigests EXCEPT SELECT * FROM #RacOperationalCurrentDigests)
 OR EXISTS(SELECT * FROM #RacOperationalCurrentDigests EXCEPT SELECT * FROM #RacOperationalPrecommitDigests)
 THROW 52014,'Postcommit digest differs from precommit',1;
DBCC CHECKDB WITH NO_INFOMSGS, ALL_ERRORMSGS;
$owner
UPDATE #RacOperationalOwner SET Outcome='VERIFIED_62';
SELECT 'RAC_OPERATIONAL_POSTCOMMIT_62_OK' AS Marker;
"@
 $release={
  param([string]$Outcome,[string]$Proof)
  @"
$owner
$idleGuard
IF NOT EXISTS(SELECT 1 FROM #RacOperationalOwner WHERE Outcome='$Outcome') THROW 52007,'Release requires verified database outcome',1;
SELECT '$Proof' AS Marker;
ALTER DATABASE [RAC_Isolated] SET MULTI_USER WITH NO_WAIT;
$identity
IF NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND user_access_desc='MULTI_USER') THROW 52007,'Release access state unknown',1;
EXEC sys.sp_releaseapplock @Resource=N'RAC_OPERATIONAL_UPGRADE_62',@LockOwner=N'Session';
SELECT 'RAC_OPERATIONAL_MULTI_USER_OK' AS Marker;
"@
 }
 [pscustomobject]@{Target='RAC_Isolated';RunId=$run;ContainerId=$r.SqlContainerId;Acquire=$acquire;Baseline=$baseline;Begin=$begin;
  ForwardBatches=$apply;Role=$roleStep;BeforeCommit=$beforeCommit;Commit=$commit;Rollback=$rollback;VerifyRollback=$verifyRollback;
  VerifyCommit=$verifyCommit;VerifyUntouched=$verifyUntouched;Release49=(& $release 'ROLLED_BACK' 'RAC_OPERATIONAL_ROLLBACK_49_OK');Release62=(& $release 'VERIFIED_62' 'RAC_OPERATIONAL_POSTCOMMIT_62_OK')}
}
Export-ModuleMember -Function Get-RacOperationalBaselineDigestSql62,New-RacOperationalSql62Plan
