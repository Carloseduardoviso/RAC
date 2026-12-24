#Requires -Version 5.1
Set-StrictMode -Version Latest
$script:ForwardSha='4E3CCCD488972161A9DEC70D209AB13A7DA6D7F78B5BBE8FA6C95628BA4B33DC'
$script:RoleSha='251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF'
$script:ProbeSha='432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB'
$script:BaselineSha='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB'
$script:CompleteSha='7819F2B1FCD4137D0783571149386D9238BEE7D0DA056DB325BE4C2E0C931028'
$script:Ids=@('20261222132256_RacUserSessions','20261222181839_OrganizationLeadershipDemandEvidence','20261222182415_OrganizationDepartmentRegistry','20261222184309_OrganizationTrainingAssessmentAudit','20261222192054_OrganizationLeadershipProposalEvidence','20261222192847_BrokerAccountMetadata','20261222195000_AgentEventOutboxCheckpoint','20261222200000_InstrumentArchive','20261223030000_BrainDepartmentGraphReceipt','20261223143414_BrainLessonReferenceNomination')
$script:Objects=@('rac.UserSessions','rac.OrganizationLeadershipDemandEvidence','rac.OrganizationDepartments','rac.OrganizationDepartmentAssignments','rac.OrganizationDepartmentEvents','rac.OrganizationTrainingAssessments','rac.OrganizationLeadershipProposalEvidence','rac.BrokerAccountMetadata','rac.BrokerAccountMetadataEvents','dbo.RacAgentEventOutboxCheckpoint','rac_catalog.InstrumentRevisions','rac.BrainDepartmentGraphReceipts','rac.BrainLessonReferenceNominations')
function Get-PinnedText([string]$Path,[string]$Hash) {
 $f=Get-Item -LiteralPath $Path -ErrorAction Stop
 if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($f.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Pinned artifact identity rejected.'}
 $bytes=[IO.File]::ReadAllBytes($f.FullName)
 $sha=[Security.Cryptography.SHA256]::Create()
 try{$actual=[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','')}finally{$sha.Dispose()}
 if($actual -ne $Hash){throw 'Pinned artifact SHA mismatch.'}
 [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xfeff)
}
function Assert-RacCopyTarget([string]$Run,[string]$Database) {
 if($Run -cnotmatch '\A[0-9a-f]{32}\z' -or $Database -cne "RAC_UpgradeCopy_$Run"){throw 'Expected exact GUID copy target.'}
}
function New-RacCopyPrincipalMappingSql {
 [CmdletBinding()]
 param([Parameter(Mandatory=$true)][string]$Run,[Parameter(Mandatory=$true)][string]$Database)
 Assert-RacCopyTarget $Run $Database
 $login="RacCopyLogin_$Run"
 @"
SET NOCOUNT ON; SET XACT_ABORT ON;
IF DB_NAME()<>N'master' OR DB_ID(N'$Database')<=4 OR DB_ID(N'RAC_Isolated') IS NOT NULL
 OR (SELECT COUNT(*) FROM sys.databases WHERE database_id>4)<>1
 OR NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID(N'$Database') AND name COLLATE Latin1_General_100_BIN2=N'$Database'
 AND state_desc=N'ONLINE' AND is_trustworthy_on=0 AND is_db_chaining_on=0 AND is_broker_enabled=0)
 THROW 51100,'Private mapping target guard',1;
DECLARE @sid varbinary(85),@pid int,@ownerSid varbinary(85),@dboSid varbinary(85),@loginPid int;
SELECT @ownerSid=owner_sid FROM sys.databases WHERE database_id=DB_ID(N'$Database');
SELECT @dboSid=sid FROM [$Database].sys.database_principals WHERE principal_id=1 AND name=N'dbo';
IF (SELECT COUNT(*) FROM [$Database].sys.database_principals WHERE name=N'rac_api_runtime')<>1
 THROW 51101,'Private runtime identity count guard',1;
SELECT @sid=sid,@pid=principal_id FROM [$Database].sys.database_principals
 WHERE name COLLATE Latin1_General_100_BIN2=N'rac_api_runtime' AND type='S' AND authentication_type_desc='INSTANCE';
IF @sid IS NULL OR @pid IS NULL OR @pid<=4 OR DATALENGTH(@sid)<>16 OR @ownerSid IS NULL OR @dboSid IS NULL OR @sid=@ownerSid OR @sid=@dboSid
 OR (SELECT COUNT(*) FROM [$Database].sys.database_principals WHERE sid=@sid)<>1
 OR NOT EXISTS(SELECT 1 FROM [$Database].sys.database_role_members m JOIN [$Database].sys.database_principals r ON r.principal_id=m.role_principal_id
 WHERE m.member_principal_id=@pid AND r.name COLLATE Latin1_General_100_BIN2=N'rac_runtime' AND r.type='R')
 THROW 51101,'Private SQL INSTANCE runtime identity guard',1;
IF EXISTS(SELECT 1 FROM sys.server_principals WHERE sid=@sid OR name IN(N'rac_api_runtime',N'$login')) OR SUSER_SNAME(@sid) IS NOT NULL
 THROW 51102,'Private runtime must be orphaned without collision',1;
SELECT principal_id,name,type,authentication_type,sid,owning_principal_id,default_schema_name INTO #MappingPrincipals FROM [$Database].sys.database_principals;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state INTO #MappingAcl FROM [$Database].sys.database_permissions;
SELECT role_principal_id,member_principal_id INTO #MappingMembership FROM [$Database].sys.database_role_members;
DECLARE @password nvarchar(80)=N'Rac!'+CONVERT(varchar(64),CRYPT_GEN_RANDOM(32),2)+N'a9';
IF LEN(@password)<>70 THROW 51103,'Private login random generator guard',1;
DECLARE @create nvarchar(max)=N'CREATE LOGIN [$login] WITH PASSWORD='+QUOTENAME(@password,'''')+N', CHECK_POLICY=ON, SID='+CONVERT(varchar(170),@sid,1);
EXEC sys.sp_executesql @create;
ALTER LOGIN [$login] DISABLE;
SET @password=NULL; SET @create=NULL;
SELECT @loginPid=principal_id FROM sys.server_principals WHERE name COLLATE Latin1_General_100_BIN2=N'$login' AND type='S' AND sid=@sid AND is_disabled=1;
IF @loginPid IS NULL OR (SELECT COUNT(*) FROM sys.server_principals WHERE sid=@sid)<>1
 OR EXISTS(SELECT 1 FROM sys.server_role_members WHERE member_principal_id=@loginPid)
 OR EXISTS(SELECT 1 FROM sys.server_permissions WHERE grantee_principal_id=@loginPid AND NOT(class=100 AND major_id=0 AND permission_name='CONNECT SQL' AND state='G'))
 THROW 51103,'Private disabled login permission guard',1;
IF EXISTS(SELECT * FROM #MappingPrincipals EXCEPT SELECT principal_id,name,type,authentication_type,sid,owning_principal_id,default_schema_name FROM [$Database].sys.database_principals)
 OR EXISTS(SELECT principal_id,name,type,authentication_type,sid,owning_principal_id,default_schema_name FROM [$Database].sys.database_principals EXCEPT SELECT * FROM #MappingPrincipals)
 OR EXISTS(SELECT * FROM #MappingAcl EXCEPT SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM [$Database].sys.database_permissions)
 OR EXISTS(SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM [$Database].sys.database_permissions EXCEPT SELECT * FROM #MappingAcl)
 OR EXISTS(SELECT * FROM #MappingMembership EXCEPT SELECT role_principal_id,member_principal_id FROM [$Database].sys.database_role_members)
 OR EXISTS(SELECT role_principal_id,member_principal_id FROM [$Database].sys.database_role_members EXCEPT SELECT * FROM #MappingMembership)
 OR NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID(N'$Database') AND owner_sid=@ownerSid
 AND state_desc=N'ONLINE' AND is_trustworthy_on=0 AND is_db_chaining_on=0 AND is_broker_enabled=0)
 THROW 51104,'Private database principal or ACL drift',1;
PRINT 'RAC_COPY_RUNTIME_ORPHAN_MAPPED_OK';
"@
}
function New-RacCopyUpgradeSql {
 [CmdletBinding()]
 param([Parameter(Mandatory=$true)][string]$Run,[Parameter(Mandatory=$true)][string]$Database,[Parameter(Mandatory=$true)][string]$ForwardPath,[Parameter(Mandatory=$true)][string]$RolePath,[Parameter(Mandatory=$true)][string]$ProbePath)
 Assert-RacCopyTarget $Run $Database
 $forward=Get-PinnedText $ForwardPath $script:ForwardSha
 $role=Get-PinnedText $RolePath $script:RoleSha
 $probeSource=Get-PinnedText $ProbePath $script:ProbeSha
 $found=[regex]::Matches($probeSource,'(?s)command\.CommandText = """\s*(?<sql>.*?)\s*""";')
 if($found.Count -ne 1){throw 'Probe source marker mismatch.'}
 $probe=$found[0].Groups['sql'].Value
 $anchor="SELECT CASE WHEN IS_ROLEMEMBER('rac_runtime') = 1"
 if(([regex]::Matches($probe,[regex]::Escape($anchor))).Count -ne 1){throw 'Probe output anchor mismatch.'}
 # Only replace the final scalar output sink, not substantive probe SQL.
 $probe=$probe.Replace($anchor,"SELECT @probeOutcome=CASE WHEN IS_ROLEMEMBER('rac_runtime') = 1").Replace("'","''")
 if($forward -match '(?im)^\s*(:|!!)|^[ \t]*GO[ \t]+\S' -or $role -match '(?im)^\s*(:|!!|GO\b)' -or $forward.Contains('20261223150000_LocalChecklistJob') -or $forward.Contains('20261223160000_LocalModelDraftRevision') -or $forward.Contains('20261223172000_KnowledgeAclReceipts')){throw 'Invalid command or scope.'}
 $batches=@([regex]::Split($forward,'(?im)^[ \t]*GO[ \t]*\r?$'))
 if($batches.Count -ne 11 -or $batches[10].Trim().Length -ne 0){throw 'Expected ten literal GO batches.'}
 for($i=0;$i -lt 10;$i++){
  $m=[regex]::Matches($batches[$i],"(?is)INSERT\s+INTO\s+\[__EFMigrationsHistory\]\s*\(\[MigrationId\],\s*\[ProductVersion\]\)\s*VALUES\s*\(N'(\d{14}_[A-Za-z0-9_]+)',\s*N'10\.0\.5'\)")
  if($m.Count -ne 1 -or $m[0].Groups[1].Value -cne $script:Ids[$i]){throw 'Forward history marker mismatch.'}
 }
 $objects=($script:Objects|ForEach-Object{"(N'$_')"}) -join ','
 $owned=@"
IF DB_NAME()<>N'$Database' OR DB_ID()<=4 OR NOT EXISTS(SELECT 1 FROM #Owned WHERE DatabaseId=DB_ID())
 OR NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=0 AND name=N'RacForwardCopyOwner' AND CONVERT(nvarchar(32),value)=N'$Run')
 THROW 51090,'Copy ownership guard',1;
"@
 $historyCheck={
  param([int]$Count,[string]$Digest)
  @"
IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)<>$Count OR
 CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT STRING_AGG(CONVERT(varchar(max),MigrationId),CHAR(10))
 WITHIN GROUP(ORDER BY MigrationId) FROM dbo.__EFMigrationsHistory)),2)<>'$Digest'
 THROW 51091,'Copy history guard',1;
"@
 }
 $objectCheck={
  param([bool]$Present)
  $compare=if($Present){'IS NULL'}else{'IS NOT NULL'}
  @"
IF EXISTS(SELECT 1 FROM #NewObjects WHERE OBJECT_ID(ObjectName,'U') $compare)

 THROW 51092,'Copy object inventory guard',1;
"@
 }
 $probeCheck={
  param([int]$Expected)
  @"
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
IF COALESCE(@p,-1)<>$Expected THROW 51093,'Copy runtime probe guard',1;
"@
 }
 $extraAcl=@"
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>78 OR EXISTS(SELECT 1 FROM rac.BrainLessonReferenceNominations)
 THROW 51110,'Brain nomination table count guard',1;
DECLARE @nominationId int=OBJECT_ID(N'rac.BrainLessonReferenceNominations',N'U');
IF @nominationId IS NULL OR NOT EXISTS(
 SELECT 1 FROM sys.triggers tr WHERE tr.parent_id=@nominationId AND tr.name COLLATE Latin1_General_100_BIN2=N'TR_BrainLessonReferenceNominations_AppendOnly'
 AND tr.is_disabled=0 AND tr.is_instead_of_trigger=1
 AND (SELECT COUNT(*) FROM sys.trigger_events ev WHERE ev.object_id=tr.object_id)=2
 AND EXISTS(SELECT 1 FROM sys.trigger_events ev WHERE ev.object_id=tr.object_id AND ev.type_desc=N'UPDATE')
 AND EXISTS(SELECT 1 FROM sys.trigger_events ev WHERE ev.object_id=tr.object_id AND ev.type_desc=N'DELETE'))
 OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=@nominationId)<>2
 OR NOT EXISTS(SELECT 1 FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=fk.object_id
 WHERE fk.parent_object_id=@nominationId AND fk.name COLLATE Latin1_General_100_BIN2=N'FK_BrainLessonReferenceNominations_CollectiveMemory_MemoryId'
 AND fk.referenced_object_id=OBJECT_ID(N'rac.CollectiveMemory',N'U') AND fk.is_disabled=0 AND fk.is_not_trusted=0 AND fk.delete_referential_action=0 AND fk.update_referential_action=0
 AND COL_NAME(fc.parent_object_id,fc.parent_column_id)=N'MemoryId' AND COL_NAME(fc.referenced_object_id,fc.referenced_column_id)=N'Id'
 AND (SELECT COUNT(*) FROM sys.foreign_key_columns c WHERE c.constraint_object_id=fk.object_id)=1)
 OR NOT EXISTS(SELECT 1 FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=fk.object_id
 WHERE fk.parent_object_id=@nominationId AND fk.name COLLATE Latin1_General_100_BIN2=N'FK_BrainLessonReferenceNominations_HumanScientificDecisions_DecisionId'
 AND fk.referenced_object_id=OBJECT_ID(N'rac.HumanScientificDecisions',N'U') AND fk.is_disabled=0 AND fk.is_not_trusted=0 AND fk.delete_referential_action=0 AND fk.update_referential_action=0
 AND COL_NAME(fc.parent_object_id,fc.parent_column_id)=N'DecisionId' AND COL_NAME(fc.referenced_object_id,fc.referenced_column_id)=N'Id'
 AND (SELECT COUNT(*) FROM sys.foreign_key_columns c WHERE c.constraint_object_id=fk.object_id)=1)
 OR NOT EXISTS(SELECT 1 FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
 WHERE i.object_id=@nominationId AND i.name COLLATE Latin1_General_100_BIN2=N'IX_BrainLessonReferenceNominations_MemoryId'
 AND i.is_unique=1 AND i.is_disabled=0 AND i.has_filter=0 AND ic.key_ordinal=1 AND COL_NAME(ic.object_id,ic.column_id)=N'MemoryId'
 AND (SELECT COUNT(*) FROM sys.index_columns k WHERE k.object_id=i.object_id AND k.index_id=i.index_id AND k.key_ordinal>0)=1)
 THROW 51111,'Brain nomination immutable metadata guard',1;
EXECUTE AS USER=N'rac_api_runtime';
BEGIN TRY
 IF EXISTS(SELECT 1 FROM (VALUES(N'rac_catalog.InstrumentRevisions'),(N'dbo.RacAgentEventOutboxCheckpoint')) x(n)
 CROSS JOIN(VALUES('SELECT'),('INSERT'),('UPDATE'),('DELETE'),('ALTER'),('CONTROL')) p(n)
 WHERE COALESCE(HAS_PERMS_BY_NAME(x.n,'OBJECT',p.n),0)<>0)
 OR EXISTS(SELECT 1 FROM (VALUES('SELECT'),('INSERT'),('UPDATE'),('DELETE')) p(n)
 WHERE COALESCE(HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT',p.n),-1)<>1)
 OR COALESCE(HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT','ALTER'),-1)<>0
 THROW 51094,'Copy extra permission guard',1;
 IF EXISTS(SELECT 1 FROM (VALUES('SELECT'),('INSERT')) p(n) WHERE COALESCE(HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT',p.n),-1)<>1)
 OR EXISTS(SELECT 1 FROM (VALUES('UPDATE'),('DELETE'),('ALTER'),('CONTROL')) p(n) WHERE COALESCE(HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT',p.n),-1)<>0)
 THROW 51112,'Brain nomination runtime ACL guard',1;
 IF (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'rac.BrainLessonReferenceNominations',N'U'))<>6
 OR EXISTS(SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'rac.BrainLessonReferenceNominations',N'U')
 AND COALESCE(HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT','UPDATE',c.name,'COLUMN'),-1)<>0)
 THROW 51113,'Brain nomination column UPDATE guard',1;
 REVERT;
END TRY
BEGIN CATCH
 REVERT;
 THROW;
END CATCH;
"@
 # Exact aggregate row counts; no user row values leave the database.
 $countRows=@"
TRUNCATE TABLE #CurrentCounts;
DECLARE @s sysname,@t sysname,@n bigint,@q nvarchar(max);
DECLARE c CURSOR LOCAL FAST_FORWARD FOR
 SELECT s.name,t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
 WHERE t.is_ms_shipped=0 AND NOT(s.name=N'dbo' AND t.name=N'__EFMigrationsHistory');
OPEN c; FETCH NEXT FROM c INTO @s,@t;
WHILE @@FETCH_STATUS=0
BEGIN
 SET @q=N'SELECT @n=COUNT_BIG(*) FROM '+QUOTENAME(@s)+N'.'+QUOTENAME(@t)+N';';
 EXEC sys.sp_executesql @q,N'@n bigint OUTPUT',@n=@n OUTPUT;
 INSERT #CurrentCounts VALUES(@s,@t,@n);
 FETCH NEXT FROM c INTO @s,@t;
END;
CLOSE c; DEALLOCATE c;
"@
 $compareRows=@"
IF EXISTS(SELECT * FROM #BaselineCounts EXCEPT SELECT * FROM #CurrentCounts)
 THROW 51095,'Copy preexisting aggregates changed',1;
IF EXISTS(SELECT 1 FROM #CurrentCounts c WHERE NOT EXISTS(
 SELECT 1 FROM #BaselineCounts b WHERE b.SchemaName=c.SchemaName AND b.TableName=c.TableName) AND c.[RowCount]<>0)
 THROW 51095,'Copy new table not empty',1;
"@
 $compareAcl=@"
IF EXISTS(SELECT * FROM #BaselineAcl EXCEPT SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions)
 OR EXISTS(SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions EXCEPT SELECT * FROM #BaselineAcl)
 OR EXISTS(SELECT * FROM #BaselineMembership EXCEPT SELECT role_principal_id,member_principal_id FROM sys.database_role_members)
 OR EXISTS(SELECT role_principal_id,member_principal_id FROM sys.database_role_members EXCEPT SELECT * FROM #BaselineMembership)
 THROW 51096,'Copy rollback ACL changed',1;
"@
 $initial=@"
SET NOCOUNT ON; SET XACT_ABORT ON;
IF DB_NAME()<>N'$Database' OR DB_ID()<=4 OR EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=0 AND name=N'RacForwardCopyOwner')
 THROW 51090,'Copy initial identity guard',1;
IF NOT EXISTS(SELECT 1 FROM sys.database_principals WHERE name=N'rac_api_runtime' AND type IN ('S','U'))
 OR COALESCE(IS_ROLEMEMBER('rac_runtime','rac_api_runtime'),0)<>1
 THROW 51093,'Copied user or role missing',1;
CREATE TABLE #Owned(DatabaseId int PRIMARY KEY);
INSERT #Owned VALUES(DB_ID());
EXEC sys.sp_addextendedproperty @name=N'RacForwardCopyOwner',@value=N'$Run';
CREATE TABLE #NewObjects(ObjectName nvarchar(256) PRIMARY KEY);
INSERT #NewObjects VALUES $objects;
$owned
$(& $historyCheck 49 $script:BaselineSha)
$(& $objectCheck $false)
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 THROW 51092,'Baseline table count',1;
CREATE TABLE #CurrentCounts(SchemaName sysname,TableName sysname,[RowCount] bigint,PRIMARY KEY(SchemaName,TableName));
$countRows
SELECT * INTO #BaselineCounts FROM #CurrentCounts;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state INTO #BaselineAcl FROM sys.database_permissions;
SELECT role_principal_id,member_principal_id INTO #BaselineMembership FROM sys.database_role_members;
$(& $probeCheck 0)
PRINT 'RAC_COPY_BASELINE_49_OK';
GO
"@
 $nl=[Environment]::NewLine
 $makeApply={
  param([bool]$Rollback)
  $parts=[System.Collections.Generic.List[string]]::new()
  $parts.Add(($owned,'BEGIN TRANSACTION;','GO' -join $nl))
  foreach($batch in $batches[0..9]){
   $parts.Add(($batch,'GO',$owned,"IF @@TRANCOUNT<>1 OR XACT_STATE()<>1 THROW 51097,'Copy outer transaction escaped',1;",'GO' -join $nl))
  }
  $parts.Add(($role,'GO',$owned,"IF @@TRANCOUNT<>1 OR XACT_STATE()<>1 THROW 51097,'Copy profile transaction escaped',1;",'GO' -join $nl))
  $parts.Add(((& $historyCheck 59 $script:CompleteSha),(& $objectCheck $true),"IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>78 THROW 51092,'Target table count',1;",'GO' -join $nl))
  $parts.Add(((& $probeCheck 1),$extraAcl,'GO' -join $nl))
  $parts.Add(($countRows,$compareRows,'GO' -join $nl))
  if($Rollback){
   $parts.Add(('ROLLBACK TRANSACTION;','GO',$owned,(& $historyCheck 49 $script:BaselineSha),(& $objectCheck $false),"IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 THROW 51092,'Rollback table count',1;",$compareAcl,'GO' -join $nl))
   $parts.Add(($countRows,$compareRows,"IF (SELECT COUNT(*) FROM #CurrentCounts)<>(SELECT COUNT(*) FROM #BaselineCounts) THROW 51095,'Rollback aggregate inventory changed',1;","PRINT 'RAC_COPY_ROLLBACK_49_ACL_COUNTS_OK';",'GO' -join $nl))
  }else{
   $parts.Add(('COMMIT TRANSACTION;','GO',$owned,(& $historyCheck 59 $script:CompleteSha),(& $objectCheck $true),(& $probeCheck 1),$extraAcl,'GO' -join $nl))
   $parts.Add(($countRows,$compareRows,"PRINT 'RAC_COPY_COMMIT_59_PROFILE_COUNTS_OK';",'GO' -join $nl))
  }
  $parts -join $nl
 }
 $initial,(& $makeApply $true),(& $makeApply $false),"IF @@TRANCOUNT<>0 THROW 51097,'Copy transaction not closed',1;","PRINT 'RAC_COPY_UPGRADE_OK';",'GO' -join $nl
}
Export-ModuleMember -Function Assert-RacCopyTarget,New-RacCopyUpgradeSql,New-RacCopyPrincipalMappingSql
