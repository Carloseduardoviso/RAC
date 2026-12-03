-- Run only in the explicitly selected RAC database, by the migration administrator.
-- Database role only: no login creation, password, or operational user assignment.
IF DB_NAME() NOT LIKE 'RAC[_]%' THROW 51000, 'Expected isolated RAC database', 1;
IF SCHEMA_ID('rac') IS NULL THROW 51000, 'RAC schema missing', 1;
IF DATABASE_PRINCIPAL_ID('rac_runtime') IS NULL CREATE ROLE rac_runtime AUTHORIZATION dbo;
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::rac TO rac_runtime;
-- Migrations and administrative DDL remain outside the runtime role.
-- Preserve append-only history even when application code is compromised.
DENY UPDATE, DELETE ON OBJECT::rac.IndependentResearchFreezes TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.IndependentResearchEvidence TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.OrganizationLifecycle TO rac_runtime;
DENY UPDATE, DELETE ON OBJECT::rac.CollectiveMemoryReviews TO rac_runtime;
