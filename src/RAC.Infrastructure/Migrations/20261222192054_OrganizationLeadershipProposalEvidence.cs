using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationLeadershipProposalEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationLeadershipProposalEvidence",
                schema: "rac",
                columns: table => new
                {
                    ProposalSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    DemandEvidenceSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ProposedMemberId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    State = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationLeadershipProposalEvidence", x => x.ProposalSha256);
                    table.CheckConstraint("CK_OrganizationLeadershipProposalEvidence_Hash", "DATALENGTH([ProposalSha256]) = 64 AND [ProposalSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([DemandEvidenceSha256]) = 64 AND [DemandEvidenceSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                    table.CheckConstraint("CK_OrganizationLeadershipProposalEvidence_Json", "ISJSON([EvidenceJson]) = 1");
                    table.CheckConstraint("CK_OrganizationLeadershipProposalEvidence_State", "[State] COLLATE Latin1_General_100_BIN2 = 'PENDING_HOMOLOGATION' AND DATALENGTH([State]) = 20");
                    table.ForeignKey(
                        name: "FK_OrganizationLeadershipProposalEvidence_OrganizationLeadershipDemandEvidence_DemandEvidenceSha256",
                        column: x => x.DemandEvidenceSha256,
                        principalSchema: "rac",
                        principalTable: "OrganizationLeadershipDemandEvidence",
                        principalColumn: "EvidenceSha256",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac].[TR_OrganizationLeadershipProposalEvidence_AppendOnly] ON [rac].[OrganizationLeadershipProposalEvidence] AFTER UPDATE, DELETE AS BEGIN THROW 51019, ''Leadership proposal evidence is append-only'', 1; END;');");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationLeadershipProposalEvidence_DemandEvidenceSha256",
                schema: "rac",
                table: "OrganizationLeadershipProposalEvidence",
                column: "DemandEvidenceSha256");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationLeadershipProposalEvidence_ProposedMemberId_RecordedUtc",
                schema: "rac",
                table: "OrganizationLeadershipProposalEvidence",
                columns: new[] { "ProposedMemberId", "RecordedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac].[OrganizationLeadershipProposalEvidence]) THROW 51020, 'Leadership proposal evidence cannot be discarded', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationLeadershipProposalEvidence",
                schema: "rac");
        }
    }
}
