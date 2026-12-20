using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationComputeReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationComputeReservations",
                schema: "rac",
                columns: table => new
                {
                    MemberId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Units = table.Column<long>(type: "bigint", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationComputeReservations", x => x.MemberId);
                    table.CheckConstraint("CK_OrganizationComputeReservations_Units", "[Units] > 0");
                    table.ForeignKey(
                        name: "FK_OrganizationComputeReservations_OrganizationMembers_MemberId",
                        column: x => x.MemberId,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationComputeReservations]) THROW 51002, 'Compute reservations must be preserved.', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationComputeReservations",
                schema: "rac");
        }
    }
}
