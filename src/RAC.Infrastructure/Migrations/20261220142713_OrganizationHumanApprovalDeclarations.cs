using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationHumanApprovalDeclarations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationHumanApprovals",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    ProposalSha256 = table.Column<string>(type: "char(64)", nullable: false),
                    SubmittedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeclaredRole = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    EvidenceReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DeclaredApproved = table.Column<bool>(type: "bit", nullable: false),
                    VerificationStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationHumanApprovals", x => x.Id);
                    table.CheckConstraint("CK_OrganizationHumanApprovals_Evidence", "LEN(LTRIM(RTRIM([EvidenceReference]))) > 0");
                    table.CheckConstraint("CK_OrganizationHumanApprovals_Proposal", "[ProposalId] LIKE 'virtual-%'");
                    table.CheckConstraint("CK_OrganizationHumanApprovals_Role", "[DeclaredRole] IN ('OWNER','RESEARCH','RISK')");
                    table.CheckConstraint("CK_OrganizationHumanApprovals_Status", "[VerificationStatus] = 'DECLARED_UNVERIFIED'");
                    table.ForeignKey(
                        name: "FK_OrganizationHumanApprovals_Users_SubmittedById",
                        column: x => x.SubmittedById,
                        principalSchema: "rac",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac].[TR_OrganizationHumanApprovals_AppendOnly] ON [rac].[OrganizationHumanApprovals] AFTER UPDATE, DELETE AS BEGIN THROW 51011, ''Organization human approval declarations are append-only'', 1; END;');");
            migrationBuilder.CreateIndex(
                name: "IX_OrganizationHumanApprovals_ProposalId_DeclaredRole_SubmittedById",
                schema: "rac",
                table: "OrganizationHumanApprovals",
                columns: new[] { "ProposalId", "DeclaredRole", "SubmittedById" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationHumanApprovals_ProposalId_RecordedUtc",
                schema: "rac",
                table: "OrganizationHumanApprovals",
                columns: new[] { "ProposalId", "RecordedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationHumanApprovals_SubmittedById",
                schema: "rac",
                table: "OrganizationHumanApprovals",
                column: "SubmittedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationHumanApprovals]) THROW 51012, 'Organization approval audit cannot be discarded', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationHumanApprovals",
                schema: "rac");
        }
    }
}
