using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BrokerAccountMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BrokerAccountMetadata",
                schema: "rac",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Environment = table.Column<int>(type: "int", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    ReferenceCurrency = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    State = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrokerAccountMetadata", x => x.AccountId);
                    table.UniqueConstraint("AK_BrokerAccountMetadata_AccountId_OwnerId_Provider_Environment", x => new { x.AccountId, x.OwnerId, x.Provider, x.Environment });
                    table.CheckConstraint("CK_BrokerAccountMetadata_Currency", "DATALENGTH([ReferenceCurrency]) BETWEEN 3 AND 8 AND [ReferenceCurrency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%' AND DATALENGTH([ReferenceCurrency])=LEN([ReferenceCurrency])");
                    table.CheckConstraint("CK_BrokerAccountMetadata_Name", "LEN([DisplayName]) BETWEEN 1 AND 80 AND DATALENGTH([DisplayName])=DATALENGTH(LTRIM(RTRIM([DisplayName])))");
                    table.CheckConstraint("CK_BrokerAccountMetadata_Scope", "[AccountId] <> '00000000-0000-0000-0000-000000000000' AND [OwnerId] <> '00000000-0000-0000-0000-000000000000' AND DATALENGTH([Provider]) BETWEEN 2 AND 32 AND [Provider] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z]%' AND [Provider] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z0-9_]%' AND DATALENGTH([Provider])=LEN([Provider])");
                    table.CheckConstraint("CK_BrokerAccountMetadata_State", "[Environment] IN (1,2,3) AND [State] IN (1,2) AND ([State]=1 OR [Environment]=1)");
                    table.CheckConstraint("CK_BrokerAccountMetadata_Timestamps", "[UpdatedUtc] >= [CreatedUtc]");
                });

            migrationBuilder.CreateTable(
                name: "BrokerAccountMetadataEvents",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Environment = table.Column<int>(type: "int", nullable: false),
                    Operation = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PreviousDisplayName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    PreviousReferenceCurrency = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true, collation: "Latin1_General_100_BIN2"),
                    PreviousState = table.Column<int>(type: "int", nullable: true),
                    DisplayName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    ReferenceCurrency = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    State = table.Column<int>(type: "int", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrokerAccountMetadataEvents", x => x.Id);
                    table.CheckConstraint("CK_BrokerAccountMetadataEvents_Currency", "DATALENGTH([ReferenceCurrency]) BETWEEN 3 AND 8 AND [ReferenceCurrency] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%' AND DATALENGTH([ReferenceCurrency])=LEN([ReferenceCurrency])");
                    table.CheckConstraint("CK_BrokerAccountMetadataEvents_Name", "LEN([DisplayName]) BETWEEN 1 AND 80 AND DATALENGTH([DisplayName])=DATALENGTH(LTRIM(RTRIM([DisplayName])))");
                    table.CheckConstraint("CK_BrokerAccountMetadataEvents_Operation", "([Operation]='CREATED' AND [PreviousDisplayName] IS NULL AND [PreviousReferenceCurrency] IS NULL AND [PreviousState] IS NULL AND [State]=1) OR ([Operation]='UPDATED' AND [PreviousDisplayName] IS NOT NULL AND [PreviousReferenceCurrency] IS NOT NULL AND [PreviousState] IS NOT NULL AND [PreviousState] IN (1,2) AND ([PreviousState]=1 OR [Environment]=1))");
                    table.CheckConstraint("CK_BrokerAccountMetadataEvents_Scope", "[AccountId] <> '00000000-0000-0000-0000-000000000000' AND [OwnerId] <> '00000000-0000-0000-0000-000000000000' AND DATALENGTH([Provider]) BETWEEN 2 AND 32 AND [Provider] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z]%' AND [Provider] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z0-9_]%' AND DATALENGTH([Provider])=LEN([Provider])");
                    table.CheckConstraint("CK_BrokerAccountMetadataEvents_State", "[Environment] IN (1,2,3) AND [State] IN (1,2) AND ([State]=1 OR [Environment]=1)");
                    table.ForeignKey(
                        name: "FK_BrokerAccountMetadataEvents_BrokerAccountMetadata_AccountId_OwnerId_Provider_Environment",
                        columns: x => new { x.AccountId, x.OwnerId, x.Provider, x.Environment },
                        principalSchema: "rac",
                        principalTable: "BrokerAccountMetadata",
                        principalColumns: new[] { "AccountId", "OwnerId", "Provider", "Environment" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerAccountMetadata_OwnerId_Provider_Environment_DisplayName",
                schema: "rac",
                table: "BrokerAccountMetadata",
                columns: new[] { "OwnerId", "Provider", "Environment", "DisplayName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BrokerAccountMetadataEvents_AccountId_OwnerId_Provider_Environment",
                schema: "rac",
                table: "BrokerAccountMetadataEvents",
                columns: new[] { "AccountId", "OwnerId", "Provider", "Environment" });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerAccountMetadataEvents_OwnerId_AccountId_Id",
                schema: "rac",
                table: "BrokerAccountMetadataEvents",
                columns: new[] { "OwnerId", "AccountId", "Id" });

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [rac].[TR_BrokerAccountMetadata_IdentityAudit]
                ON [rac].[BrokerAccountMetadata] AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (
                        SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.AccountId=d.AccountId
                        WHERE i.AccountId IS NULL OR i.OwnerId<>d.OwnerId OR i.Provider<>d.Provider
                            OR i.Environment<>d.Environment OR i.CreatedUtc<>d.CreatedUtc
                            OR i.UpdatedUtc<d.UpdatedUtc
                    ) THROW 51031, ''Broker account identity/history cannot be modified or deleted'', 1;
                    IF EXISTS (
                        SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.AccountId=i.AccountId
                        WHERE d.AccountId IS NULL AND i.State<>1
                    ) THROW 51032, ''Broker account must be created disabled'', 1;
                    INSERT INTO [rac].[BrokerAccountMetadataEvents]
                        (AccountId,OwnerId,Provider,Environment,Operation,PreviousDisplayName,
                        PreviousReferenceCurrency,PreviousState,DisplayName,ReferenceCurrency,State,RecordedUtc)
                    SELECT i.AccountId,i.OwnerId,i.Provider,i.Environment,
                        CASE WHEN d.AccountId IS NULL THEN ''CREATED'' ELSE ''UPDATED'' END,
                        d.DisplayName,d.ReferenceCurrency,d.State,i.DisplayName,i.ReferenceCurrency,i.State,
                        TODATETIMEOFFSET(SYSUTCDATETIME(), ''+00:00'')
                    FROM inserted i LEFT JOIN deleted d ON d.AccountId=i.AccountId;
                END;');
                """);

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [rac].[TR_BrokerAccountMetadataEvents_AppendOnly]
                ON [rac].[BrokerAccountMetadataEvents] AFTER UPDATE, DELETE AS
                BEGIN
                    THROW 51033, ''Broker metadata audit is append-only'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[BrokerAccountMetadataEvents]) OR EXISTS (SELECT 1 FROM [rac].[BrokerAccountMetadata]) THROW 51034, 'Broker metadata history cannot be discarded', 1;");
            migrationBuilder.DropTable(
                name: "BrokerAccountMetadataEvents",
                schema: "rac");

            migrationBuilder.DropTable(
                name: "BrokerAccountMetadata",
                schema: "rac");
        }
    }
}
