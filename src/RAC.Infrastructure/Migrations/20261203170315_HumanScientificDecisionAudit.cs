using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class HumanScientificDecisionAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HumanScientificDecisions",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvidenceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PacketDigest = table.Column<string>(type: "char(64)", nullable: false),
                    HumanReviewerId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Decision = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Justification = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HumanScientificDecisions", x => x.Id);
                    table.CheckConstraint("CK_HumanScientificDecisions_Decision", "[Decision] IN ('ACCEPT_FOR_FURTHER_REVIEW','REJECT')");
                    table.ForeignKey(
                        name: "FK_HumanScientificDecisions_CollectiveMemory_MemoryId",
                        column: x => x.MemoryId,
                        principalSchema: "rac",
                        principalTable: "CollectiveMemory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HumanScientificDecisions_MemoryId_PacketDigest_HumanReviewerId",
                schema: "rac",
                table: "HumanScientificDecisions",
                columns: new[] { "MemoryId", "PacketDigest", "HumanReviewerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HumanScientificDecisions_MemoryId_RecordedUtc",
                schema: "rac",
                table: "HumanScientificDecisions",
                columns: new[] { "MemoryId", "RecordedUtc" });
            migrationBuilder.Sql("""
                CREATE TRIGGER rac.TR_HumanScientificDecisions_AppendOnly
                ON rac.HumanScientificDecisions
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51005, 'Human scientific decisions are append-only.', 1;
                END;
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS rac.TR_HumanScientificDecisions_AppendOnly;");
            migrationBuilder.DropTable(
                name: "HumanScientificDecisions",
                schema: "rac");
        }
    }
}
