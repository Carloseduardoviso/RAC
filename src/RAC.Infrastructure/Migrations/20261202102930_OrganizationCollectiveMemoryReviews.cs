using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationCollectiveMemoryReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CollectiveMemoryReviews",
                schema: "rac",
                columns: table => new
                {
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewerId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EvidenceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Approved = table.Column<bool>(type: "bit", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectiveMemoryReviews", x => new { x.MemoryId, x.ReviewerId });
                    table.CheckConstraint("CK_CollectiveMemoryReviews_Reviewer", "[ReviewerId] IN ('ana','rebeca','carlos')");
                    table.ForeignKey(
                        name: "FK_CollectiveMemoryReviews_CollectiveMemory_MemoryId",
                        column: x => x.MemoryId,
                        principalSchema: "rac",
                        principalTable: "CollectiveMemory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CollectiveMemoryReviews_OrganizationMembers_ReviewerId",
                        column: x => x.ReviewerId,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER rac.TR_CollectiveMemoryReviews_AppendOnly ON rac.CollectiveMemoryReviews AFTER UPDATE, DELETE AS BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM deleted) THROW 51002, ''Collective memory reviews are append-only.'', 1; END')");

            migrationBuilder.CreateIndex(
                name: "IX_CollectiveMemoryReviews_ReviewerId",
                schema: "rac",
                table: "CollectiveMemoryReviews",
                column: "ReviewerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollectiveMemoryReviews",
                schema: "rac");
        }
    }
}
