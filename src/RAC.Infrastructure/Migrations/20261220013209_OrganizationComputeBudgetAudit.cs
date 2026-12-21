using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationComputeBudgetAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationComputeBudgetChanges",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousUnits = table.Column<long>(type: "bigint", nullable: true),
                    ApprovedUnits = table.Column<long>(type: "bigint", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationComputeBudgetChanges", x => x.Id);
                    table.CheckConstraint("CK_OrganizationComputeBudgetChanges_Units", "[ApprovedUnits] >= 0 AND ([PreviousUnits] IS NULL OR [PreviousUnits] >= 0)");
                });
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac].[TR_OrganizationComputeBudgetChanges_AppendOnly] ON [rac].[OrganizationComputeBudgetChanges] AFTER UPDATE, DELETE AS THROW 51003, ''Compute budget audit is append-only.'', 1;');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationComputeBudgetChanges]) THROW 51004, 'Compute budget audit must be preserved.', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationComputeBudgetChanges",
                schema: "rac");
        }
    }
}
