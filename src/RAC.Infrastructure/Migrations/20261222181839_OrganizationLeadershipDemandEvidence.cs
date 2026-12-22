using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationLeadershipDemandEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationLeadershipDemandEvidence",
                schema: "rac",
                columns: table => new
                {
                    EvidenceSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationLeadershipDemandEvidence", x => x.EvidenceSha256);
                });

            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac].[TR_OrganizationLeadershipDemandEvidence_AppendOnly] ON [rac].[OrganizationLeadershipDemandEvidence] AFTER UPDATE, DELETE AS BEGIN THROW 51013, ''Leadership demand evidence is append-only'', 1; END;');");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationLeadershipDemandEvidence_RecordedUtc",
                schema: "rac",
                table: "OrganizationLeadershipDemandEvidence",
                column: "RecordedUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationLeadershipDemandEvidence]) THROW 51014, 'Leadership demand evidence cannot be discarded', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationLeadershipDemandEvidence",
                schema: "rac");
        }
    }
}
