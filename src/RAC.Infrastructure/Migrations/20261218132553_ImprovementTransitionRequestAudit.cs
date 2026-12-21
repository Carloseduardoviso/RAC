using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ImprovementTransitionRequestAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ImprovementTransitionRequests",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ProposalDigest = table.Column<string>(type: "char(64)", nullable: false),
                    FromStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ToStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RequesterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequesterRole = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Justification = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    RequestedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImprovementTransitionRequests", x => x.Id);
                    table.CheckConstraint("CK_ImprovementTransitionRequests_Justification", "LEN([Justification]) BETWEEN 20 AND 2000");
                    table.CheckConstraint("CK_ImprovementTransitionRequests_Role", "[RequesterRole] IN ('Administrator','RiskReviewer')");
                    table.CheckConstraint("CK_ImprovementTransitionRequests_Status", "[FromStatus] IN ('PROPOSTA','TRIAGEM','APROVADA','PLANEJADA','EM_EXECUCAO','HOMOLOGADA','REJEITADA','ADIADA','APOSENTADA') AND [ToStatus] IN ('PROPOSTA','TRIAGEM','APROVADA','PLANEJADA','EM_EXECUCAO','HOMOLOGADA','REJEITADA','ADIADA','APOSENTADA') AND [FromStatus] <> [ToStatus]");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementTransitionRequests_ProposalId_ProposalDigest_ToStatus_RequesterId",
                schema: "rac",
                table: "ImprovementTransitionRequests",
                columns: new[] { "ProposalId", "ProposalDigest", "ToStatus", "RequesterId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementTransitionRequests_ProposalId_RequestedUtc",
                schema: "rac",
                table: "ImprovementTransitionRequests",
                columns: new[] { "ProposalId", "RequestedUtc" });

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER rac.TR_ImprovementTransitionRequests_AppendOnly
                ON rac.ImprovementTransitionRequests
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51007, ''Improvement transition requests are append-only.'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS rac.TR_ImprovementTransitionRequests_AppendOnly;");
            migrationBuilder.DropTable(
                name: "ImprovementTransitionRequests",
                schema: "rac");
        }
    }
}
