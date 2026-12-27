using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    public partial class OrganizationDemandEvaluationEvidence : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationDemandEvaluationEvidence",
                schema: "rac",
                columns: table => new
                {
                    EvaluationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PolicyRecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CapacityPerSpecialist = table.Column<int>(type: "int", nullable: false),
                    GapsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvidenceSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationDemandEvaluationEvidence", x => x.EvaluationId);
                    table.CheckConstraint("CK_OrganizationDemandEvaluationEvidence_Valid",
                        "[EvaluationId] <> '00000000-0000-0000-0000-000000000000' AND [CapacityPerSpecialist] > 0 AND [PolicyRecordedUtc] <= [RecordedUtc] AND DATALENGTH([GapsJson]) BETWEEN 4 AND 131072 AND DATALENGTH([EvidenceSha256]) = 64 AND [EvidenceSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                    table.ForeignKey(
                        name: "FK_OrganizationDemandEvaluationEvidence_OrganizationDemandEvaluations_EvaluationId",
                        column: x => x.EvaluationId,
                        principalSchema: "rac",
                        principalTable: "OrganizationDemandEvaluations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER rac.TR_OrganizationDemandEvaluationEvidence_AppendOnly ON rac.OrganizationDemandEvaluationEvidence AFTER UPDATE, DELETE AS BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM deleted) THROW 51000, ''Demand evaluation evidence is append-only.'', 1; END');");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "OrganizationDemandEvaluationEvidence", schema: "rac");
        }
    }
}