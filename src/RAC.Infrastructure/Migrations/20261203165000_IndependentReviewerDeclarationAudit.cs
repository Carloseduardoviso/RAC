using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class IndependentReviewerDeclarationAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IndependentReviewerDeclarations",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubmittedBy = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EvidenceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SourceSha256 = table.Column<string>(type: "char(64)", nullable: false),
                    DeclarationJson = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    ScreeningStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ReasonsJson = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndependentReviewerDeclarations", x => x.Id);
                    table.CheckConstraint("CK_IndependentReviewerDeclarations_Status", "[ScreeningStatus] IN ('DECLARED_UNVERIFIED','SCREENING_BLOCKED')");
                    table.ForeignKey(
                        name: "FK_IndependentReviewerDeclarations_CollectiveMemory_MemoryId",
                        column: x => x.MemoryId,
                        principalSchema: "rac",
                        principalTable: "CollectiveMemory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IndependentReviewerDeclarations_OrganizationMembers_SubmittedBy",
                        column: x => x.SubmittedBy,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IndependentReviewerDeclarations_MemoryId_RecordedUtc",
                schema: "rac",
                table: "IndependentReviewerDeclarations",
                columns: new[] { "MemoryId", "RecordedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_IndependentReviewerDeclarations_SubmittedBy",
                schema: "rac",
                table: "IndependentReviewerDeclarations",
                column: "SubmittedBy");
            migrationBuilder.Sql("""
                CREATE TRIGGER rac.TR_IndependentReviewerDeclarations_AppendOnly
                ON rac.IndependentReviewerDeclarations
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51004, 'Independent reviewer declarations are append-only.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS rac.TR_IndependentReviewerDeclarations_AppendOnly;");
            migrationBuilder.DropTable(
                name: "IndependentReviewerDeclarations",
                schema: "rac");
        }
    }
}
