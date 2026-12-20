using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationComputeBudget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationComputeBudgets",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    ApprovedUnits = table.Column<long>(type: "bigint", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationComputeBudgets", x => x.Id);
                    table.CheckConstraint("CK_OrganizationComputeBudgets_Id", "[Id] = 1");
                    table.CheckConstraint("CK_OrganizationComputeBudgets_Units", "[ApprovedUnits] >= 0");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrganizationComputeBudgets",
                schema: "rac");
        }
    }
}
