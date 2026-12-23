using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    public partial class LocalChecklistJob : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RacLocalChecklistJob",
                schema: "dbo",
                columns: table => new
                {
                    KeySha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseUntilUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompletionLeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReceiptSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RacLocalChecklistJob", x => x.KeySha256);
                    table.CheckConstraint("CK_LocalChecklistJob_Digests", "DATALENGTH([KeySha256])=64 AND [KeySha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([RequestSha256])=64 AND [RequestSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%' AND ([ReceiptSha256] IS NULL OR (DATALENGTH([ReceiptSha256])=64 AND [ReceiptSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'))");
                    table.CheckConstraint("CK_LocalChecklistJob_State", "[Attempts] BETWEEN 0 AND 3 AND [UpdatedUtc]>=[CreatedUtc] AND DATEPART(TZOFFSET,[CreatedUtc])=0 AND DATEPART(TZOFFSET,[UpdatedUtc])=0 AND (([Status]=0 AND [Attempts]<3 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL AND [CompletionLeaseId] IS NULL AND [ReceiptSha256] IS NULL) OR ([Status]=1 AND [Attempts]>0 AND [LeaseId] IS NOT NULL AND [LeaseId]<>'00000000-0000-0000-0000-000000000000' AND [LeaseUntilUtc] IS NOT NULL AND DATEPART(TZOFFSET,[LeaseUntilUtc])=0 AND [LeaseUntilUtc]>[UpdatedUtc] AND [CompletionLeaseId] IS NULL AND [ReceiptSha256] IS NULL) OR ([Status]=2 AND [Attempts]>0 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL AND [CompletionLeaseId] IS NOT NULL AND [CompletionLeaseId]<>'00000000-0000-0000-0000-000000000000' AND [ReceiptSha256] IS NOT NULL) OR ([Status]=3 AND [Attempts]=3 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL AND [CompletionLeaseId] IS NULL AND [ReceiptSha256] IS NULL))");
                });
            migrationBuilder.CreateIndex(name: "IX_RacLocalChecklistJob_Status_LeaseUntilUtc",
                schema: "dbo", table: "RacLocalChecklistJob", columns: new[] { "Status", "LeaseUntilUtc" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [dbo].[RacLocalChecklistJob] WITH (TABLOCKX,HOLDLOCK)) THROW 51053, 'Checklist job history cannot be discarded', 1;");
            migrationBuilder.DropTable(name: "RacLocalChecklistJob", schema: "dbo");
        }
    }
}
