using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ScientificAssessmentAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScientificAssessments",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewerId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EvidenceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SourceSha256 = table.Column<string>(type: "char(64)", nullable: false),
                    AssessmentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AssessmentStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScientificAssessments", x => x.Id);
                    table.CheckConstraint("CK_ScientificAssessments_Status", "[AssessmentStatus] IN ('INCOMPLETE','DOCUMENTED_UNVERIFIED')");
                    table.ForeignKey(
                        name: "FK_ScientificAssessments_CollectiveMemory_MemoryId",
                        column: x => x.MemoryId,
                        principalSchema: "rac",
                        principalTable: "CollectiveMemory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ScientificAssessments_OrganizationMembers_ReviewerId",
                        column: x => x.ReviewerId,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScientificAssessments_MemoryId_RecordedUtc",
                schema: "rac",
                table: "ScientificAssessments",
                columns: new[] { "MemoryId", "RecordedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ScientificAssessments_ReviewerId_RecordedUtc",
                schema: "rac",
                table: "ScientificAssessments",
                columns: new[] { "ReviewerId", "RecordedUtc" });

            migrationBuilder.Sql("""
                CREATE TRIGGER rac.TR_ScientificAssessments_AppendOnly
                ON rac.ScientificAssessments
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51003, 'Scientific assessment audit is append-only.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS rac.TR_ScientificAssessments_AppendOnly;");
            migrationBuilder.DropTable(
                name: "ScientificAssessments",
                schema: "rac");
        }
    }
}
