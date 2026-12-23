SET NOCOUNT ON;
IF DB_NAME()<>N'master' OR EXISTS(SELECT 1 FROM sys.databases WHERE database_id>4)
 THROW 51080,'Fresh synthetic instance guard',1;
CREATE LOGIN [Owner___GUID__] WITH PASSWORD='__OWNER_PASSWORD__',CHECK_POLICY=ON;
CREATE LOGIN [Runtime___GUID__] WITH PASSWORD='__RUNTIME_PASSWORD__',CHECK_POLICY=ON;
CREATE TABLE #SyntheticSid(Sid varbinary(85) NOT NULL);
INSERT #SyntheticSid SELECT SUSER_SID(N'Runtime___GUID__');
CREATE DATABASE [Fixture___GUID__];
GO
ALTER AUTHORIZATION ON DATABASE::[Fixture___GUID__] TO [Owner___GUID__];
USE [Fixture___GUID__];
GO
IF DB_NAME()<>N'Fixture___GUID__' OR DB_ID()<=4 THROW 51080,'Synthetic database guard',1;
CREATE TABLE dbo.Sample(Id int PRIMARY KEY);
INSERT dbo.Sample VALUES(1);
CREATE ROLE [FixtureRole];
CREATE USER [FixtureRuntime] FOR LOGIN [Runtime___GUID__];
ALTER ROLE [FixtureRole] ADD MEMBER [FixtureRuntime];
GRANT SELECT ON OBJECT::dbo.Sample TO [FixtureRole];
DENY UPDATE,DELETE ON OBJECT::dbo.Sample TO [FixtureRole];
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state INTO #SyntheticAcl FROM sys.database_permissions;
SELECT role_principal_id,member_principal_id INTO #SyntheticMembership FROM sys.database_role_members;
EXECUTE AS USER=N'FixtureRuntime';
IF USER_NAME()<>N'FixtureRuntime' OR IS_ROLEMEMBER(N'FixtureRole')<>1 OR HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','SELECT')<>1
 OR COALESCE(HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','UPDATE'),-1)<>0 OR COALESCE(HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','DELETE'),-1)<>0
 THROW 51081,'Synthetic runtime permission guard',1;
REVERT;
PRINT 'RAC_15517_RUNTIME_VALID';
GO
USE master;
DROP LOGIN [Runtime___GUID__];
USE [Fixture___GUID__];
IF NOT EXISTS(SELECT 1 FROM sys.database_principals dp LEFT JOIN sys.server_principals sp ON dp.sid=sp.sid WHERE dp.name=N'FixtureRuntime' AND dp.authentication_type_desc='INSTANCE' AND sp.sid IS NULL)
 OR SUSER_SNAME((SELECT sid FROM sys.database_principals WHERE name=N'dbo')) IS NULL THROW 51082,'Synthetic orphan classification guard',1;
DECLARE @error int=0;
BEGIN TRY
 EXECUTE AS USER=N'FixtureRuntime';
 REVERT;
END TRY
BEGIN CATCH
 SET @error=ERROR_NUMBER();
END CATCH;
IF @error<>15517 THROW 51083,'Unexpected orphan runtime outcome',1;
PRINT 'RAC_15517_RUNTIME_ORPHAN_RED';
GO
USE master;
DECLARE @sid varchar(170)=(SELECT CONVERT(varchar(170),Sid,1) FROM #SyntheticSid);
DECLARE @create nvarchar(max)=N'CREATE LOGIN [Runtime___GUID__] WITH PASSWORD=''__RUNTIME_PASSWORD__'', CHECK_POLICY=ON, SID='+@sid;
EXEC sys.sp_executesql @create;
ALTER LOGIN [Runtime___GUID__] DISABLE;
IF NOT EXISTS(SELECT 1 FROM sys.server_principals WHERE name=N'Runtime___GUID__' AND sid=(SELECT Sid FROM #SyntheticSid) AND is_disabled=1)
 OR EXISTS(SELECT 1 FROM sys.server_role_members WHERE member_principal_id=SUSER_ID(N'Runtime___GUID__'))
 THROW 51084,'Synthetic login mapping guard',1;
USE [Fixture___GUID__];
EXECUTE AS USER=N'FixtureRuntime';
IF USER_NAME()<>N'FixtureRuntime' OR IS_ROLEMEMBER(N'FixtureRole')<>1 OR HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','SELECT')<>1
 OR COALESCE(HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','UPDATE'),-1)<>0 OR COALESCE(HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','DELETE'),-1)<>0
 THROW 51081,'Synthetic runtime permission guard',1;
REVERT;
IF EXISTS(SELECT * FROM #SyntheticAcl EXCEPT SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions)
 OR EXISTS(SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions EXCEPT SELECT * FROM #SyntheticAcl)
 OR EXISTS(SELECT * FROM #SyntheticMembership EXCEPT SELECT role_principal_id,member_principal_id FROM sys.database_role_members)
 OR EXISTS(SELECT role_principal_id,member_principal_id FROM sys.database_role_members EXCEPT SELECT * FROM #SyntheticMembership)
 THROW 51085,'Synthetic ACL drift',1;
PRINT 'RAC_15517_RUNTIME_DISABLED_GREEN';
GO
CREATE PROCEDURE dbo.ProbeOwner @ok bit OUTPUT WITH EXECUTE AS OWNER AS SET @ok=1;
GO
DECLARE @ok bit=0; EXEC dbo.ProbeOwner @ok OUTPUT;
IF @ok<>1 THROW 51086,'Owner baseline guard',1;
USE master;
BACKUP DATABASE [Fixture___GUID__] TO DISK=N'/var/opt/mssql/data/Fixture___GUID__.bak' WITH COPY_ONLY,CHECKSUM,INIT;
DROP DATABASE [Fixture___GUID__];
DROP LOGIN [Owner___GUID__];
RESTORE DATABASE [Fixture___GUID__] FROM DISK=N'/var/opt/mssql/data/Fixture___GUID__.bak' WITH CHECKSUM;
IF NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID(N'Fixture___GUID__') AND name COLLATE Latin1_General_100_BIN2=N'Fixture___GUID__'
 AND state_desc=N'ONLINE' AND is_trustworthy_on=0 AND is_db_chaining_on=0 AND is_broker_enabled=0)
 THROW 51080,'Restored synthetic target safety guard',1;
USE [Fixture___GUID__];
IF SUSER_SNAME((SELECT sid FROM sys.database_principals WHERE name=N'dbo')) IS NOT NULL
 OR NOT EXISTS(SELECT 1 FROM sys.database_principals dp JOIN sys.server_principals sp ON dp.sid=sp.sid WHERE dp.name=N'FixtureRuntime' AND sp.is_disabled=1)
 THROW 51082,'Owner orphan runtime mapped classification guard',1;
PRINT 'RAC_15517_OWNER_ORPHAN_METADATA';
DECLARE @ownerError int=0,@ownerOk bit=0;
BEGIN TRY
 EXEC dbo.ProbeOwner @ownerOk OUTPUT;
END TRY
BEGIN CATCH
 SET @ownerError=ERROR_NUMBER();
END CATCH;
IF @ownerError<>15517 THROW 51083,'Unexpected orphan owner outcome',1;
PRINT 'RAC_15517_OWNER_ORPHAN_RED';
EXECUTE AS USER=N'FixtureRuntime';
IF USER_NAME()<>N'FixtureRuntime' OR IS_ROLEMEMBER(N'FixtureRole')<>1 OR HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','SELECT')<>1
 OR COALESCE(HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','UPDATE'),-1)<>0 OR COALESCE(HAS_PERMS_BY_NAME(N'dbo.Sample','OBJECT','DELETE'),-1)<>0
 THROW 51081,'Runtime permission with orphan owner guard',1;
REVERT;
PRINT 'RAC_15517_RUNTIME_WITH_ORPHAN_OWNER';
GO
USE master;
ALTER AUTHORIZATION ON DATABASE::[Fixture___GUID__] TO [sa];
USE [Fixture___GUID__];
DECLARE @ok bit=0; EXEC dbo.ProbeOwner @ok OUTPUT;
IF @ok<>1 OR SUSER_SNAME((SELECT sid FROM sys.database_principals WHERE name=N'dbo')) IS NULL
 THROW 51086,'Owner repair fixture guard',1;
PRINT 'RAC_15517_OWNER_GREEN';
GO