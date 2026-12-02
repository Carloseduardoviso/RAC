using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationCollectiveMemory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CollectiveMemory",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegisteredBy = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    KnowledgeId = table.Column<long>(type: "bigint", nullable: true),
                    ExecutionId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectiveMemory", x => x.Id);
                    table.CheckConstraint("CK_CollectiveMemory_Source", "([KnowledgeId] IS NOT NULL AND [ExecutionId] IS NULL) OR ([KnowledgeId] IS NULL AND [ExecutionId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_CollectiveMemory_OrganizationMembers_RegisteredBy",
                        column: x => x.RegisteredBy,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CollectiveMemory_ResearchKnowledge_KnowledgeId",
                        column: x => x.KnowledgeId,
                        principalSchema: "rac",
                        principalTable: "ResearchKnowledge",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CollectiveMemory_ResearchQuantitativeExecutions_ExecutionId",
                        column: x => x.ExecutionId,
                        principalSchema: "rac",
                        principalTable: "ResearchQuantitativeExecutions",
                        principalColumn: "ExecutionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CollectiveMemory_ExecutionId",
                schema: "rac",
                table: "CollectiveMemory",
                column: "ExecutionId",
                unique: true,
                filter: "[ExecutionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CollectiveMemory_KnowledgeId",
                schema: "rac",
                table: "CollectiveMemory",
                column: "KnowledgeId",
                unique: true,
                filter: "[KnowledgeId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CollectiveMemory_RegisteredBy",
                schema: "rac",
                table: "CollectiveMemory",
                column: "RegisteredBy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CollectiveMemory",
                schema: "rac");
        }
    }
}
