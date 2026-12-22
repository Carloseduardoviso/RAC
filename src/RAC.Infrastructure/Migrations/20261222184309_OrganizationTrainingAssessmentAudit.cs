using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationTrainingAssessmentAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationTrainingAssessments",
                schema: "rac",
                columns: table => new
                {
                    AssessmentSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    MemberId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    PlanId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    SubmittedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssessmentStatus = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    VerificationStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationTrainingAssessments", x => x.AssessmentSha256);
                    table.CheckConstraint("CK_OrganizationTrainingAssessments_Verification", "[VerificationStatus] = 'DECLARED_UNVERIFIED'");
                    table.ForeignKey(
                        name: "FK_OrganizationTrainingAssessments_OrganizationMembers_MemberId",
                        column: x => x.MemberId,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrganizationTrainingAssessments_Users_SubmittedById",
                        column: x => x.SubmittedById,
                        principalSchema: "rac",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac].[TR_OrganizationTrainingAssessments_AppendOnly] ON [rac].[OrganizationTrainingAssessments] AFTER UPDATE, DELETE AS BEGIN THROW 51017, ''Training assessment declarations are append-only'', 1; END;');");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationTrainingAssessments_MemberId_RecordedUtc",
                schema: "rac",
                table: "OrganizationTrainingAssessments",
                columns: new[] { "MemberId", "RecordedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationTrainingAssessments_SubmittedById",
                schema: "rac",
                table: "OrganizationTrainingAssessments",
                column: "SubmittedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationTrainingAssessments]) THROW 51018, 'Training assessment history cannot be discarded', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationTrainingAssessments",
                schema: "rac");
        }
    }
}
