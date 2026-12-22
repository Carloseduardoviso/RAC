-- RAC Stage 11 instrument catalogue archive, v1, DEVELOPMENT ARTIFACT.
-- This script is deliberately restricted to disposable fixture databases.
-- No operational migration, permissions, principals or grants are defined.
SET XACT_ABORT ON;
IF LEFT(DB_NAME(), LEN(N'RAC_INSTRUMENT_ARCHIVE_TEST_')) COLLATE Latin1_General_100_BIN2
       <> N'RAC_INSTRUMENT_ARCHIVE_TEST_'
   OR LEN(DB_NAME()) <> LEN(N'RAC_INSTRUMENT_ARCHIVE_TEST_') + 32
   OR RIGHT(DB_NAME(), 32) COLLATE Latin1_General_100_BIN2 LIKE '%[^0-9a-f]%'
    THROW 51001, 'Instrument archive fixture database required.', 1;

BEGIN TRANSACTION;
EXEC(N'CREATE SCHEMA rac_catalog AUTHORIZATION dbo;');

CREATE TABLE rac_catalog.InstrumentRevisions
(
    ReceiptId bigint IDENTITY(1,1) NOT NULL,
    RevisionSha256 char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Market varchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Symbol varchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Version bigint NOT NULL,
    AvailableUtc datetimeoffset(7) NOT NULL,
    RecordedUtc datetimeoffset(7) NOT NULL
        CONSTRAINT DF_InstrumentRevisions_RecordedUtc DEFAULT (TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')),
    RevisionJson nvarchar(4000) NOT NULL,
    CONSTRAINT PK_InstrumentRevisions PRIMARY KEY CLUSTERED (ReceiptId),
    CONSTRAINT UQ_InstrumentRevisions_Digest UNIQUE (RevisionSha256),
    CONSTRAINT CK_InstrumentRevisions_Digest CHECK (RevisionSha256 NOT LIKE '%[^0-9A-F]%'),
    CONSTRAINT CK_InstrumentRevisions_MarketSymbol CHECK (LEN(Market) > 0 AND LEN(Symbol) > 0),
    CONSTRAINT CK_InstrumentRevisions_Version CHECK (Version > 0),
    CONSTRAINT CK_InstrumentRevisions_UTC CHECK
        (DATEPART(TZOFFSET, AvailableUtc) = 0 AND DATEPART(TZOFFSET, RecordedUtc) = 0 AND RecordedUtc >= AvailableUtc),
    CONSTRAINT CK_InstrumentRevisions_Json CHECK (ISJSON(RevisionJson) = 1)
);
CREATE INDEX IX_InstrumentRevisions_AvailableReceipt
    ON rac_catalog.InstrumentRevisions (AvailableUtc, ReceiptId);

-- Protect straightforward mutations; privileges to ALTER, TRUNCATE, disable
-- triggers or insert direct SQL outside the store must be addressed separately.
EXEC(N'CREATE TRIGGER rac_catalog.TR_InstrumentRevisions_AppendOnly
    ON rac_catalog.InstrumentRevisions
    INSTEAD OF UPDATE, DELETE
    AS
    BEGIN
        SET NOCOUNT ON;
        THROW 51002, ''Instrument archive is append-only.'', 1;
    END;');
COMMIT TRANSACTION;
