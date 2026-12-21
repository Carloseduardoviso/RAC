using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ImprovementTransitionEvidenceDeclarations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ImprovementTransitionAttestations",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransitionRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ProposalDigest = table.Column<string>(type: "char(64)", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorRole = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EvidenceReference = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    EvidenceSha256 = table.Column<string>(type: "char(64)", nullable: false),
                    Justification = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    VerificationStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImprovementTransitionAttestations", x => x.Id);
                    table.CheckConstraint("CK_ImprovementTransitionAttestations_Justification", "LEN([Justification]) BETWEEN 20 AND 2000");
                    table.CheckConstraint("CK_ImprovementTransitionAttestations_Kind", "[Kind] IN ('OWNER_EVIDENCE','INDEPENDENT_EVIDENCE')");
                    table.CheckConstraint("CK_ImprovementTransitionAttestations_Role", "[ActorRole] IN ('Administrator','RiskReviewer')");
                    table.CheckConstraint("CK_ImprovementTransitionAttestations_Status", "[VerificationStatus] = 'DECLARED_UNVERIFIED'");
                    table.ForeignKey(
                        name: "FK_ImprovementTransitionAttestations_ImprovementTransitionRequests_TransitionRequestId",
                        column: x => x.TransitionRequestId,
                        principalSchema: "rac",
                        principalTable: "ImprovementTransitionRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementTransitionAttestations_ProposalId_RecordedUtc",
                schema: "rac",
                table: "ImprovementTransitionAttestations",
                columns: new[] { "ProposalId", "RecordedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementTransitionAttestations_TransitionRequestId_Kind_ActorId",
                schema: "rac",
                table: "ImprovementTransitionAttestations",
                columns: new[] { "TransitionRequestId", "Kind", "ActorId" },
                unique: true);

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER rac.TR_ImprovementTransitionAttestations_AppendOnly
                ON rac.ImprovementTransitionAttestations
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51008, ''Improvement transition attestations are append-only.'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS rac.TR_ImprovementTransitionAttestations_AppendOnly;");
            migrationBuilder.DropTable(
                name: "ImprovementTransitionAttestations",
                schema: "rac");
        }
    }
}
