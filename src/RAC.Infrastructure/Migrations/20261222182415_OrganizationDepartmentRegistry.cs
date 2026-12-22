using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationDepartmentRegistry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationDepartments",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RolesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    Essential = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationDepartments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationDepartmentAssignments",
                schema: "rac",
                columns: table => new
                {
                    MemberId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    DepartmentId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationDepartmentAssignments", x => x.MemberId);
                    table.ForeignKey(
                        name: "FK_OrganizationDepartmentAssignments_OrganizationDepartments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "rac",
                        principalTable: "OrganizationDepartments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrganizationDepartmentAssignments_OrganizationMembers_MemberId",
                        column: x => x.MemberId,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationDepartmentEvents",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationDepartmentEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationDepartmentEvents_OrganizationDepartments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "rac",
                        principalTable: "OrganizationDepartments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac].[TR_OrganizationDepartmentEvents_AppendOnly] ON [rac].[OrganizationDepartmentEvents] AFTER UPDATE, DELETE AS BEGIN THROW 51015, ''Department history is append-only'', 1; END;');");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationDepartmentAssignments_DepartmentId",
                schema: "rac",
                table: "OrganizationDepartmentAssignments",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationDepartmentEvents_DepartmentId_RecordedUtc",
                schema: "rac",
                table: "OrganizationDepartmentEvents",
                columns: new[] { "DepartmentId", "RecordedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationDepartmentEvents]) OR EXISTS (SELECT 1 FROM [rac].[OrganizationDepartments]) OR EXISTS (SELECT 1 FROM [rac].[OrganizationDepartmentAssignments]) THROW 51016, 'Department registry history cannot be discarded', 1;");

            migrationBuilder.DropTable(
                name: "OrganizationDepartmentAssignments",
                schema: "rac");

            migrationBuilder.DropTable(
                name: "OrganizationDepartmentEvents",
                schema: "rac");

            migrationBuilder.DropTable(
                name: "OrganizationDepartments",
                schema: "rac");
        }
    }
}
