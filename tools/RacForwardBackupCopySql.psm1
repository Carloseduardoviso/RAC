#Requires -Version 5.1
Set-StrictMode -Version Latest
$script:ForwardSha='A2E54F3E674378F44C22B716EC9A19FA26597B3E7D2446D5064D6F345C0222B9'
$script:RoleSha='251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF'
$script:ProbeSha='432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB'
$script:BaselineSha='500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB'
$script:CompleteSha='43456C89676063332C102469268F8CBBADC371C761E80EAB899A8520BD98D010'
$script:Ids=@('20261222132256_RacUserSessions','20261222181839_OrganizationLeadershipDemandEvidence','20261222182415_OrganizationDepartmentRegistry','20261222184309_OrganizationTrainingAssessmentAudit','20261222192054_OrganizationLeadershipProposalEvidence','20261222192847_BrokerAccountMetadata','20261222195000_AgentEventOutboxCheckpoint','20261222200000_InstrumentArchive','20261223030000_BrainDepartmentGraphReceipt')
$script:Objects=@('rac.UserSessions','rac.OrganizationLeadershipDemandEvidence','rac.OrganizationDepartments','rac.OrganizationDepartmentAssignments','rac.OrganizationDepartmentEvents','rac.OrganizationTrainingAssessments','rac.OrganizationLeadershipProposalEvidence','rac.BrokerAccountMetadata','rac.BrokerAccountMetadataEvents','dbo.RacAgentEventOutboxCheckpoint','rac_catalog.InstrumentRevisions','rac.BrainDepartmentGraphReceipts')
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
 if($forward -match '(?im)^\s*(:|!!)|^[ \t]*GO[ \t]+\S' -or $role -match '(?im)^\s*(:|!!|GO\b)' -or $forward.Contains('20261223143414_BrainLessonReferenceNomination')){throw 'Invalid command or scope.'}
 $batches=@([regex]::Split($forward,'(?im)^[ \t]*GO[ \t]*\r?$'))
 if($batches.Count -ne 10 -or $batches[9].Trim().Length -ne 0){throw 'Expected nine literal GO batches.'}
 for($i=0;$i -lt 9;$i++){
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
 OR OBJECT_ID(N'rac.BrainLessonReferenceNominations','U') IS NOT NULL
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
EXECUTE AS USER=N'rac_api_runtime';
BEGIN TRY
 IF EXISTS(SELECT 1 FROM (VALUES(N'rac_catalog.InstrumentRevisions'),(N'dbo.RacAgentEventOutboxCheckpoint')) x(n)
 CROSS JOIN(VALUES('SELECT'),('INSERT'),('UPDATE'),('DELETE'),('ALTER'),('CONTROL')) p(n)
 WHERE COALESCE(HAS_PERMS_BY_NAME(x.n,'OBJECT',p.n),0)<>0)
 OR EXISTS(SELECT 1 FROM (VALUES('SELECT'),('INSERT'),('UPDATE'),('DELETE')) p(n)
 WHERE COALESCE(HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT',p.n),-1)<>1)
 OR COALESCE(HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT','ALTER'),-1)<>0
 THROW 51094,'Copy extra permission guard',1;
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
  foreach($batch in $batches[0..8]){
   $parts.Add(($batch,'GO',$owned,"IF @@TRANCOUNT<>1 OR XACT_STATE()<>1 THROW 51097,'Copy outer transaction escaped',1;",'GO' -join $nl))
  }
  $parts.Add(($role,'GO',$owned,"IF @@TRANCOUNT<>1 OR XACT_STATE()<>1 THROW 51097,'Copy profile transaction escaped',1;",'GO' -join $nl))
  $parts.Add(((& $historyCheck 58 $script:CompleteSha),(& $objectCheck $true),"IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>77 THROW 51092,'Target table count',1;",'GO' -join $nl))
  $parts.Add(((& $probeCheck 1),$extraAcl,'GO' -join $nl))
  $parts.Add(($countRows,$compareRows,'GO' -join $nl))
  if($Rollback){
   $parts.Add(('ROLLBACK TRANSACTION;','GO',$owned,(& $historyCheck 49 $script:BaselineSha),(& $objectCheck $false),"IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>65 THROW 51092,'Rollback table count',1;",$compareAcl,'GO' -join $nl))
   $parts.Add(($countRows,$compareRows,"IF (SELECT COUNT(*) FROM #CurrentCounts)<>(SELECT COUNT(*) FROM #BaselineCounts) THROW 51095,'Rollback aggregate inventory changed',1;","PRINT 'RAC_COPY_ROLLBACK_49_ACL_COUNTS_OK';",'GO' -join $nl))
  }else{
   $parts.Add(('COMMIT TRANSACTION;','GO',$owned,(& $historyCheck 58 $script:CompleteSha),(& $objectCheck $true),(& $probeCheck 1),$extraAcl,'GO' -join $nl))
   $parts.Add(($countRows,$compareRows,"PRINT 'RAC_COPY_COMMIT_58_PROFILE_COUNTS_OK';",'GO' -join $nl))
  }
  $parts -join $nl
 }
 $initial,(& $makeApply $true),(& $makeApply $false),"IF @@TRANCOUNT<>0 THROW 51097,'Copy transaction not closed',1;","PRINT 'RAC_COPY_UPGRADE_OK';",'GO' -join $nl
}
Export-ModuleMember -Function Assert-RacCopyTarget,New-RacCopyUpgradeSql
