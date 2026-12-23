using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BrainLessonReferenceNomination : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BrainLessonReferenceNominations",
                schema: "rac",
                columns: table => new
                {
                    DecisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PacketDigest = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    SourceMetadataSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    NominatedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrainLessonReferenceNominations", x => x.DecisionId);
                    table.CheckConstraint("CK_BrainLessonReferenceNominations_Metadata", "DATALENGTH([SourceMetadataSha256]) = 64 AND [SourceMetadataSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                    table.CheckConstraint("CK_BrainLessonReferenceNominations_Packet", "DATALENGTH([PacketDigest]) = 64 AND [PacketDigest] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                    table.CheckConstraint("CK_BrainLessonReferenceNominations_UTC", "DATEPART(TZOFFSET, [NominatedUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_BrainLessonReferenceNominations_CollectiveMemory_MemoryId",
                        column: x => x.MemoryId,
                        principalSchema: "rac",
                        principalTable: "CollectiveMemory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BrainLessonReferenceNominations_HumanScientificDecisions_DecisionId",
                        column: x => x.DecisionId,
                        principalSchema: "rac",
                        principalTable: "HumanScientificDecisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BrainLessonReferenceNominations_MemoryId",
                schema: "rac",
                table: "BrainLessonReferenceNominations",
                column: "MemoryId",
                unique: true);
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER rac.TR_BrainLessonReferenceNominations_AppendOnly
                ON rac.BrainLessonReferenceNominations
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51043, ''Brain lesson reference nominations are append-only.'', 1;
                END;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Never discard retained nomination evidence during downgrade.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM rac.BrainLessonReferenceNominations WITH (TABLOCKX,HOLDLOCK))
                    THROW 51044, 'Brain lesson reference nominations cannot be discarded.', 1;
                """);
            migrationBuilder.DropTable(
                name: "BrainLessonReferenceNominations",
                schema: "rac");
        }
    }
}
