-- Profile v2: run only in the explicitly selected RAC database, by the migration administrator.
-- Database role only: no login creation, password, or operational user assignment.
-- The complete required schema must be migrated separately. Never downgrade to a partial profile.
IF DB_NAME() NOT LIKE 'RAC[_]%' THROW 51000, 'Expected isolated RAC database', 1;
IF SCHEMA_ID('rac') IS NULL THROW 51000, 'RAC schema missing', 1;

DECLARE @profileOwnTransaction bit = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
IF @profileOwnTransaction = 1 BEGIN TRANSACTION;
ELSE SAVE TRANSACTION RacRuntimeProfileV2;

BEGIN TRY
    DECLARE @protected TABLE (table_name sysname PRIMARY KEY, requires_trigger bit NOT NULL);
    INSERT @protected VALUES
        (N'BrokerAccountMetadataEvents',1), (N'CollectiveMemoryReviews',1), (N'HumanScientificDecisions',1),
        (N'ImprovementDecisions',1), (N'ImprovementEvidenceIntegrity',1),
        (N'ImprovementTransitionAttestations',1), (N'ImprovementTransitionRequests',1),
        (N'IndependentResearchEvidence',1), (N'IndependentResearchFreezes',1),
        (N'IndependentReviewerDeclarations',1), (N'OrganizationComputeBudgetChanges',1),
        (N'OrganizationDepartmentEvents',1), (N'OrganizationEvaluationPolicyChanges',1),
        (N'OrganizationHumanApprovals',1), (N'OrganizationLeadershipDemandEvidence',1),
        (N'OrganizationLeadershipProposalEvidence',1), (N'OrganizationLifecycle',1),
        (N'OrganizationTrainingAssessments',1), (N'ScientificAssessments',1),
        -- AgentMessages contains typed custody decisions/receipts and is insert-only in runtime code.
        -- Legacy table has no append-only trigger; deny mutations explicitly nonetheless.
        (N'AgentMessages',0);

    -- Catch additional conventional append-only tables introduced by migrated extensions.
    -- Unknown naming, disabled or incomplete triggers fail closed, rather than quietly skipping a table.
    INSERT @protected (table_name,requires_trigger)
    SELECT DISTINCT t.name,1
    FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
        JOIN sys.triggers tr ON tr.parent_id=t.object_id
    WHERE s.name=N'rac' AND tr.name LIKE N'%[_]AppendOnly'
      AND NOT EXISTS (SELECT 1 FROM @protected p WHERE p.table_name=t.name);
    UPDATE p SET requires_trigger=1
    FROM @protected p
    WHERE EXISTS (SELECT 1 FROM sys.triggers tr WHERE tr.parent_id=OBJECT_ID(N'rac.'+QUOTENAME(p.table_name),N'U')
        AND tr.name LIKE N'%[_]AppendOnly');

    -- Check the entire schema and immutable DML trigger coverage before any ACL change.
    IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        THROW 51000, 'EF migration history missing', 1;
    DECLARE @missing nvarchar(2048);
    SELECT @missing=STRING_AGG(CONVERT(nvarchar(max),p.table_name),N', ')
        FROM @protected p
        WHERE OBJECT_ID(N'rac.'+QUOTENAME(p.table_name),N'U') IS NULL
          OR (p.requires_trigger=1 AND NOT EXISTS (
              SELECT 1 FROM sys.triggers tr
              WHERE tr.parent_id=OBJECT_ID(N'rac.'+QUOTENAME(p.table_name),N'U')
                AND tr.name=N'TR_'+p.table_name+N'_AppendOnly'
                AND tr.is_disabled=0
                AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'UPDATE')
                AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'DELETE')
          ))
    ;
    IF @missing IS NOT NULL
    BEGIN
        DECLARE @schemaError nvarchar(2048)=N'Expected migrated append-only audit tables or enabled triggers missing: '+@missing;
        THROW 51000, @schemaError, 1;
    END;

    -- Broker events are generated only by the trusted identity/audit trigger on the parent.
    IF NOT EXISTS (
        SELECT 1 FROM sys.triggers tr
        WHERE tr.parent_id=OBJECT_ID(N'rac.BrokerAccountMetadata',N'U')
          AND tr.name=N'TR_BrokerAccountMetadata_IdentityAudit' AND tr.is_disabled=0
          AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'INSERT')
          AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'UPDATE')
          AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'DELETE')
    ) THROW 51000, 'Broker metadata identity/audit trigger missing or disabled', 1;

    IF DATABASE_PRINCIPAL_ID('rac_runtime') IS NULL CREATE ROLE rac_runtime AUTHORIZATION dbo;
    GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::rac TO rac_runtime;
    GRANT SELECT ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
    DENY INSERT, UPDATE, DELETE ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
    -- Ownership chaining permits the parent trigger to append events; runtime cannot forge them.
    DENY INSERT ON OBJECT::rac.BrokerAccountMetadataEvents TO rac_runtime;

    DECLARE @acl nvarchar(max);
    SELECT @acl=STRING_AGG(CONVERT(nvarchar(max),
        N'DENY UPDATE, DELETE ON OBJECT::[rac].'+QUOTENAME(p.table_name)+N' TO [rac_runtime];'),CHAR(10))
    FROM @protected p;
    EXEC sys.sp_executesql @acl;

    -- SQL Server column UPDATE grants can override an object-level DENY.
    -- Enforce the same denial at column scope to preserve immutability under grant drift.
    SELECT @acl=STRING_AGG(CONVERT(nvarchar(max),
        N'DENY UPDATE ON OBJECT::[rac].'+QUOTENAME(p.table_name)+N' ('+QUOTENAME(c.name)+N') TO [rac_runtime];'),CHAR(10))
    FROM @protected p JOIN sys.columns c ON c.object_id=OBJECT_ID(N'rac.'+QUOTENAME(p.table_name),N'U');
    EXEC sys.sp_executesql @acl;

    -- EF migration history is read-only as before, including the column-level exception.
    SELECT @acl=STRING_AGG(CONVERT(nvarchar(max),
        N'DENY UPDATE ON OBJECT::[dbo].[__EFMigrationsHistory] ('+QUOTENAME(c.name)+N') TO [rac_runtime];'),CHAR(10))
    FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.__EFMigrationsHistory',N'U');
    EXEC sys.sp_executesql @acl;

    IF @profileOwnTransaction=1 COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @profileOwnTransaction=1 AND XACT_STATE()<>0 ROLLBACK TRANSACTION;
    ELSE IF @profileOwnTransaction=0 AND XACT_STATE()=1 ROLLBACK TRANSACTION RacRuntimeProfileV2;
    -- A doomed caller-owned transaction cannot commit; the caller must roll it back.
    THROW;
END CATCH;
