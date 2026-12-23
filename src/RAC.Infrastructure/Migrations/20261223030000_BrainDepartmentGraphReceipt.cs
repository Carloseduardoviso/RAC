using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    public partial class BrainDepartmentGraphReceipt : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BrainDepartmentGraphReceipts",
                schema: "rac",
                columns: table => new
                {
                    DepartmentId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    OriginSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    MemberCount = table.Column<int>(type: "int", nullable: false),
                    ObservedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrainDepartmentGraphReceipts", x => x.DepartmentId);
                    table.CheckConstraint("CK_BrainDepartmentGraphReceipts_Digest", "DATALENGTH([OriginSha256]) = 64 AND [OriginSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                    table.CheckConstraint("CK_BrainDepartmentGraphReceipts_Count", "[MemberCount] BETWEEN 0 AND 500");
                    table.CheckConstraint("CK_BrainDepartmentGraphReceipts_UTC", "DATEPART(TZOFFSET, [ObservedUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_BrainDepartmentGraphReceipts_OrganizationDepartments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "rac",
                        principalTable: "OrganizationDepartments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No destructive downgrade over retained evidence. The migration
            // transaction holds the exclusive lock through the subsequent DROP.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [rac].[BrainDepartmentGraphReceipts] WITH (TABLOCKX,HOLDLOCK))
                    THROW 51042, 'Brain graph receipts cannot be discarded.', 1;
                """);
            migrationBuilder.DropTable(name: "BrainDepartmentGraphReceipts", schema: "rac");
        }
    }
}
