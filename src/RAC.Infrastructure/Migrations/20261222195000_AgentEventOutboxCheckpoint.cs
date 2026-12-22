using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    public partial class AgentEventOutboxCheckpoint : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // No grant, producer activation, or transport. This table is not in
            // the runtime role's schema-wide DML scope.
            migrationBuilder.CreateTable(
                name: "RacAgentEventOutboxCheckpoint",
                schema: "dbo",
                columns: table => new
                {
                    StreamSha256 = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    SchemaVersion = table.Column<int>(type: "int", nullable: false),
                    Sender = table.Column<string>(type: "nvarchar(96)", maxLength: 96, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Recipient = table.Column<string>(type: "nvarchar(96)", maxLength: 96, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    SnapshotSha256 = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    SnapshotBytes = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RacAgentEventOutboxCheckpoint", x=>x.StreamSha256);
                    table.CheckConstraint("CK_Outbox_SchemaVersion","[SchemaVersion]=1");
                    table.CheckConstraint("CK_Outbox_Kind","[Kind] BETWEEN 0 AND 2");
                    table.CheckConstraint("CK_Outbox_Revision","[Revision] BETWEEN 1 AND 7000");
                    table.CheckConstraint("CK_Outbox_Bytes","DATALENGTH([SnapshotBytes]) BETWEEN 2 AND 33554432");
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Hold an exclusive table lock through the migration transaction so
            // a concurrent insert cannot occur between the emptiness check and drop.
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [dbo].[RacAgentEventOutboxCheckpoint] WITH (TABLOCKX,HOLDLOCK)) THROW 51041, 'Outbox checkpoint history cannot be discarded', 1;");
            migrationBuilder.DropTable(name:"RacAgentEventOutboxCheckpoint",schema:"dbo");
        }
    }
}
