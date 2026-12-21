using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ImprovementDecisionAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ImprovementDecisions",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ProposalDigest = table.Column<string>(type: "char(64)", nullable: false),
                    ReviewerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewerRole = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Decision = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Justification = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImprovementDecisions", x => x.Id);
                    table.CheckConstraint("CK_ImprovementDecisions_Decision", "[Decision] IN ('APROVAR','REJEITAR')");
                    table.CheckConstraint("CK_ImprovementDecisions_Justification", "LEN([Justification]) BETWEEN 20 AND 2000");
                    table.CheckConstraint("CK_ImprovementDecisions_Role", "[ReviewerRole] IN ('Administrator','RiskReviewer')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementDecisions_ProposalId_ProposalDigest_ReviewerId",
                schema: "rac",
                table: "ImprovementDecisions",
                columns: new[] { "ProposalId", "ProposalDigest", "ReviewerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementDecisions_ProposalId_RecordedUtc",
                schema: "rac",
                table: "ImprovementDecisions",
                columns: new[] { "ProposalId", "RecordedUtc" });

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER rac.TR_ImprovementDecisions_AppendOnly
                ON rac.ImprovementDecisions
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51006, ''Improvement decisions are append-only.'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS rac.TR_ImprovementDecisions_AppendOnly;");
            migrationBuilder.DropTable(
                name: "ImprovementDecisions",
                schema: "rac");
        }
    }
}
