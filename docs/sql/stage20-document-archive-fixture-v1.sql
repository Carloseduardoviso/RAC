-- Isolated LocalDB fixture only. Never included in operational migrations.
IF LEFT(DB_NAME(), 26) <> N'RAC_DOCUMENT_ARCHIVE_TEST_' OR LEN(DB_NAME()) <> 58
    THROW 50100, 'Fictional archive requires a disposable test database.', 1;

CREATE TABLE dbo.SyntheticDocumentArchive
(
    SnapshotSha256 char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Payload varbinary(max) NOT NULL,
    CONSTRAINT PK_SyntheticDocumentArchive PRIMARY KEY (SnapshotSha256),
    CONSTRAINT CK_SyntheticDocumentArchive_PayloadLength CHECK (DATALENGTH(Payload) BETWEEN 1 AND 1048576)
);
