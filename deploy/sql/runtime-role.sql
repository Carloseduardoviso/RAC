-- Run only in the explicitly selected RAC database, by the migration administrator.
-- Database role only: no login creation, password, or operational user assignment.
IF DB_NAME() NOT LIKE 'RAC[_]%' THROW 51000, 'Expected isolated RAC database', 1;
IF SCHEMA_ID('rac') IS NULL THROW 51000, 'RAC schema missing', 1;
-- All audit tables must exist before changing any grants. Apply migrations separately.
IF OBJECT_ID('rac.ImprovementDecisions', 'U') IS NULL
    OR OBJECT_ID('rac.ImprovementTransitionRequests', 'U') IS NULL
    OR OBJECT_ID('rac.ImprovementTransitionAttestations', 'U') IS NULL
    OR OBJECT_ID('rac.ImprovementEvidenceIntegrity', 'U') IS NULL
    OR OBJECT_ID('rac.IndependentResearchFreezes', 'U') IS NULL
    OR OBJECT_ID('rac.IndependentResearchEvidence', 'U') IS NULL
    OR OBJECT_ID('rac.OrganizationLifecycle', 'U') IS NULL
    OR OBJECT_ID('rac.CollectiveMemoryReviews', 'U') IS NULL
    THROW 51000, 'Expected migrated audit tables missing', 1;
-- The API reads migration history at startup but cannot apply or alter migrations.
IF OBJECT_ID('dbo.__EFMigrationsHistory', 'U') IS NULL
    THROW 51000, 'EF migration history missing', 1;
IF DATABASE_PRINCIPAL_ID('rac_runtime') IS NULL CREATE ROLE rac_runtime AUTHORIZATION dbo;
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::rac TO rac_runtime;
GRANT SELECT ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
DENY INSERT, UPDATE, DELETE ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
-- Migrations and administrative DDL remain outside the runtime role.
-- Preserve append-only history even when application code is compromised.
DENY UPDATE, DELETE ON OBJECT::rac.IndependentResearchFreezes TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.IndependentResearchEvidence TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.OrganizationLifecycle TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.CollectiveMemoryReviews TO rac_runtime;

-- Improvement history is append-only; runtime can read/insert but never mutate it.
DENY UPDATE, DELETE ON OBJECT::rac.ImprovementDecisions TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.ImprovementTransitionRequests TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.ImprovementTransitionAttestations TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.ImprovementEvidenceIntegrity TO rac_runtime;
