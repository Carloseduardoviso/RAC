-- Run only in the explicitly selected RAC database, by the migration administrator.
-- Database role only: no login creation, password, or operational user assignment.
IF DB_NAME() NOT LIKE 'RAC[_]%' THROW 51000, 'Expected isolated RAC database', 1;
IF SCHEMA_ID('rac') IS NULL THROW 51000, 'RAC schema missing', 1;
IF DATABASE_PRINCIPAL_ID('rac_runtime') IS NULL CREATE ROLE rac_runtime AUTHORIZATION dbo;
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::rac TO rac_runtime;
-- Migrations and administrative DDL remain outside the runtime role.