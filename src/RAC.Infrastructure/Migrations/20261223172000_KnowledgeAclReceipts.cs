using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class KnowledgeAclReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KnowledgeAclDeclarations",
                schema: "rac_ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceMetadataSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RightsEvidenceSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CustodyEvidenceSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IssuedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnowledgeAclDeclarations", x => x.Id);
                    table.CheckConstraint("CK_KnowledgeAclDeclarations_Digests", "DATALENGTH([SourceMetadataSha256])=64 AND [SourceMetadataSha256] NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([RightsEvidenceSha256])=64 AND [RightsEvidenceSha256] NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([CustodyEvidenceSha256])=64 AND [CustodyEvidenceSha256] NOT LIKE '%[^0-9A-F]%'");
                    table.CheckConstraint("CK_KnowledgeAclDeclarations_State", "[Id]<>'00000000-0000-0000-0000-000000000000' AND [OwnerId]<>'00000000-0000-0000-0000-000000000000' AND [OwnerSessionId]<>'00000000-0000-0000-0000-000000000000' AND [MemoryId]<>'00000000-0000-0000-0000-000000000000' AND [ReviewerId]<>'00000000-0000-0000-0000-000000000000' AND [OwnerId]<>[ReviewerId] AND DATEPART(TZOFFSET,[IssuedUtc])=0 AND DATEPART(TZOFFSET,[ExpiresUtc])=0 AND [ExpiresUtc]>[IssuedUtc] AND [ExpiresUtc]<=DATEADD(minute,15,[IssuedUtc])");
                });

            migrationBuilder.CreateTable(
                name: "KnowledgeAclReceiptEvents",
                schema: "rac_ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeclarationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Operation = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Approved = table.Column<bool>(type: "bit", nullable: true),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnowledgeAclReceiptEvents", x => x.Id);
                    table.CheckConstraint("CK_KnowledgeAclReceiptEvents_State", "[Id]<>'00000000-0000-0000-0000-000000000000' AND [DeclarationId]<>'00000000-0000-0000-0000-000000000000' AND [ActorId]<>'00000000-0000-0000-0000-000000000000' AND [ActorSessionId]<>'00000000-0000-0000-0000-000000000000' AND DATEPART(TZOFFSET,[RecordedUtc])=0 AND (([Operation]='REVIEW' AND DATALENGTH([Operation])=6 AND [Approved] IS NOT NULL) OR ([Operation]='REVOKE' AND DATALENGTH([Operation])=6 AND [Approved] IS NULL))");
                    table.ForeignKey(
                        name: "FK_KnowledgeAclReceiptEvents_KnowledgeAclDeclarations_DeclarationId",
                        column: x => x.DeclarationId,
                        principalSchema: "rac_ai",
                        principalTable: "KnowledgeAclDeclarations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeAclDeclarations_OwnerId_MemoryId",
                schema: "rac_ai",
                table: "KnowledgeAclDeclarations",
                columns: new[] { "OwnerId", "MemoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeAclReceiptEvents_DeclarationId_Operation",
                schema: "rac_ai",
                table: "KnowledgeAclReceiptEvents",
                columns: new[] { "DeclarationId", "Operation" },
                unique: true);
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac_ai].[TR_KnowledgeAclDeclarations_AppendOnly] ON [rac_ai].[KnowledgeAclDeclarations] INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; THROW 51058, ''Knowledge ACL declaration history is append-only'', 1; END;');");
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac_ai].[TR_KnowledgeAclReceiptEvents_AppendOnly] ON [rac_ai].[KnowledgeAclReceiptEvents] INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; THROW 51059, ''Knowledge ACL receipt history is append-only'', 1; END;');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac_ai].[KnowledgeAclDeclarations] WITH (TABLOCKX,HOLDLOCK)) OR EXISTS (SELECT 1 FROM [rac_ai].[KnowledgeAclReceiptEvents] WITH (TABLOCKX,HOLDLOCK)) THROW 51060, 'Knowledge ACL evidence cannot be discarded', 1;");
            migrationBuilder.DropTable(
                name: "KnowledgeAclReceiptEvents",
                schema: "rac_ai");

            migrationBuilder.DropTable(
                name: "KnowledgeAclDeclarations",
                schema: "rac_ai");
        }
    }
}
