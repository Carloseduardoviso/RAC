using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    public partial class InstrumentArchive : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Additive schema adoption only. No runtime permission or data backfill.
            // The versioned fixture DDL remains restricted to disposable test databases.
            migrationBuilder.EnsureSchema(name: "rac_catalog");
            migrationBuilder.Sql("""
                CREATE TABLE [rac_catalog].[InstrumentRevisions]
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
                EXEC(N'CREATE TRIGGER rac_catalog.TR_InstrumentRevisions_AppendOnly
                    ON rac_catalog.InstrumentRevisions
                    INSTEAD OF UPDATE, DELETE
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        THROW 51002, ''Instrument archive is append-only.'', 1;
                    END;');
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Exclusive lock held by the EF migration transaction until DROP:
            // no concurrent receipt may appear between the emptiness check and drop.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [rac_catalog].[InstrumentRevisions] WITH (TABLOCKX,HOLDLOCK))
                    THROW 51042, 'Instrument archive receipts cannot be discarded.', 1;
                """);
            migrationBuilder.DropTable(name: "InstrumentRevisions", schema: "rac_catalog");
            // Do not remove the schema. It may contain other managed objects.
        }
    }
}
