-- Exclusive fixture DDL; never apply to an operational database.
DECLARE @fixture sysname=DB_NAME();
IF ISNULL(CONVERT(int,SERVERPROPERTY('IsLocalDB')),0)<>1
   OR LEN(@fixture)<>48
   OR LEFT(@fixture,16) COLLATE Latin1_General_100_BIN2<>N'RAC_OUTBOX_TEST_'
   OR SUBSTRING(@fixture,17,32) COLLATE Latin1_General_100_BIN2 LIKE N'%[^0-9a-f]%'
    THROW 51000, 'Outbox schema is restricted to an owned disposable LocalDB fixture.', 1;

CREATE TABLE dbo.RacAgentEventOutboxCheckpoint
(
    StreamSha256 binary(32) NOT NULL CONSTRAINT PK_RacAgentEventOutboxCheckpoint PRIMARY KEY,
    SchemaVersion int NOT NULL CONSTRAINT CK_Outbox_SchemaVersion CHECK(SchemaVersion=1),
    Sender nvarchar(96) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Recipient nvarchar(96) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Kind int NOT NULL CONSTRAINT CK_Outbox_Kind CHECK(Kind BETWEEN 0 AND 2),
    CorrelationId uniqueidentifier NOT NULL,
    Revision bigint NOT NULL CONSTRAINT CK_Outbox_Revision CHECK(Revision BETWEEN 1 AND 7000),
    SnapshotSha256 binary(32) NOT NULL,
    SnapshotBytes varbinary(max) NOT NULL,
    CONSTRAINT CK_Outbox_Bytes CHECK(DATALENGTH(SnapshotBytes) BETWEEN 2 AND 33554432)
);