-- Isolated LocalDB fixture only. Never included in operational migrations.
IF LEFT(DB_NAME(), 24) <> N'RAC_PORTFOLIO_CASH_TEST_' OR LEN(DB_NAME()) <> 56
    THROW 50100, 'Fictional cash snapshot requires a disposable test database.', 1;

CREATE TABLE dbo.SyntheticPortfolioCash
(
    SnapshotSha256 char(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Payload varbinary(max) NOT NULL,
    CONSTRAINT PK_SyntheticPortfolioCash PRIMARY KEY (SnapshotSha256),
    CONSTRAINT CK_SyntheticPortfolioCash_PayloadLength CHECK (DATALENGTH(Payload) BETWEEN 1 AND 8388608)
);