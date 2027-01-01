-- Isolated LocalDB fixture only. Never included in operational migrations.
IF LEFT(DB_NAME(), 28) <> N'RAC_PORTFOLIO_COMBINED_TEST_' OR LEN(DB_NAME()) <> 60
    THROW 50100, 'Fictional combined snapshot requires a disposable test database.', 1;

CREATE TABLE dbo.SyntheticPortfolioCombined
(
    SnapshotSha256 char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Payload varbinary(max) NOT NULL,
    CONSTRAINT PK_SyntheticPortfolioCombined PRIMARY KEY (SnapshotSha256),
    CONSTRAINT CK_SyntheticPortfolioCombined_PayloadLength CHECK (DATALENGTH(Payload) BETWEEN 1 AND 16777216)
);