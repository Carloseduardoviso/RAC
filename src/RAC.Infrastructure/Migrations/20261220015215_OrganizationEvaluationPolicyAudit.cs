using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationEvaluationPolicyAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationEvaluationPolicyChanges",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousSeconds = table.Column<int>(type: "int", nullable: true),
                    PreviousGaps = table.Column<int>(type: "int", nullable: true),
                    IntervalSeconds = table.Column<int>(type: "int", nullable: false),
                    RequiredGaps = table.Column<int>(type: "int", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationEvaluationPolicyChanges", x => x.Id);
                    table.CheckConstraint("CK_OrganizationEvaluationPolicyChanges_Valid", "[IntervalSeconds] BETWEEN 60 AND 2592000 AND [RequiredGaps] BETWEEN 2 AND 1000");
                });
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac].[TR_OrganizationEvaluationPolicyChanges_AppendOnly] ON [rac].[OrganizationEvaluationPolicyChanges] AFTER UPDATE, DELETE AS BEGIN THROW 51004, ''Evaluation policy audit is append-only'', 1; END;');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationEvaluationPolicyChanges]) THROW 51005, 'Evaluation policy audit cannot be discarded', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationEvaluationPolicyChanges",
                schema: "rac");
        }
    }
}
