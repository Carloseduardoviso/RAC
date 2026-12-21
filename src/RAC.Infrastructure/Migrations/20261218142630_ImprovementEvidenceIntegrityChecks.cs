using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ImprovementEvidenceIntegrityChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ImprovementEvidenceIntegrity",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttestationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransitionRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ProposalDigest = table.Column<string>(type: "char(64)", nullable: false),
                    CheckerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CheckerRole = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    DeclaredSha256 = table.Column<string>(type: "char(64)", nullable: false),
                    CalculatedSha256 = table.Column<string>(type: "char(64)", nullable: false),
                    ByteCount = table.Column<int>(type: "int", nullable: false),
                    Result = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    CheckedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImprovementEvidenceIntegrity", x => x.Id);
                    table.CheckConstraint("CK_ImprovementEvidenceIntegrity_Result", "[Result] = 'HASH_MATCH_ONLY'");
                    table.CheckConstraint("CK_ImprovementEvidenceIntegrity_Role", "[CheckerRole] IN ('Administrator','RiskReviewer')");
                    table.CheckConstraint("CK_ImprovementEvidenceIntegrity_Size", "[ByteCount] BETWEEN 1 AND 1048576");
                    table.ForeignKey(
                        name: "FK_ImprovementEvidenceIntegrity_ImprovementTransitionAttestations_AttestationId",
                        column: x => x.AttestationId,
                        principalSchema: "rac",
                        principalTable: "ImprovementTransitionAttestations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementEvidenceIntegrity_AttestationId",
                schema: "rac",
                table: "ImprovementEvidenceIntegrity",
                column: "AttestationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementEvidenceIntegrity_ProposalId_CheckedUtc",
                schema: "rac",
                table: "ImprovementEvidenceIntegrity",
                columns: new[] { "ProposalId", "CheckedUtc" });

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER rac.TR_ImprovementEvidenceIntegrity_AppendOnly
                ON rac.ImprovementEvidenceIntegrity
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51009, ''Improvement file integrity receipts are append-only.'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS rac.TR_ImprovementEvidenceIntegrity_AppendOnly;");
            migrationBuilder.DropTable(
                name: "ImprovementEvidenceIntegrity",
                schema: "rac");
        }
    }
}
