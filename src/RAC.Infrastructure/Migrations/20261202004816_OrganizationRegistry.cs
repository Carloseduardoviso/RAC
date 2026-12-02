using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationRegistry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationMembers",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Role = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    ReportsTo = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Essential = table.Column<bool>(type: "bit", nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationMembers_OrganizationMembers_ReportsTo",
                        column: x => x.ReportsTo,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationLifecycle",
                schema: "rac",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MemberId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RecordedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationLifecycle", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationLifecycle_OrganizationMembers_MemberId",
                        column: x => x.MemberId,
                        principalSchema: "rac",
                        principalTable: "OrganizationMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('ana','Ana','COORDINATION',NULL,'REGISTERED',1,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('rebeca','Rebeca','RESEARCH','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('carlos','Carlos','RISK','ana','REGISTERED',1,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('daniel','Daniel','MARKET_DISCOVERY','rebeca','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('gabriel','Gabriel','QUANTITATIVE_RESEARCH','rebeca','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('rafael','Rafael','CAPITAL_ANALYSIS','carlos','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('samuel','Samuel','LIQUIDITY_COST_ANALYSIS','carlos','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('miguel','Miguel','AUDIT','carlos','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('lucas','Lucas','EXCHANGE_HEALTH','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-btc','BTC','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-eth','ETH','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-sol','SOL','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-bnb','BNB','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-xrp','XRP','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-ada','ADA','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-doge','DOGE','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-avax','AVAX','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-link','LINK','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-dot','DOT','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-trx','TRX','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationMembers (Id,Name,Role,ReportsTo,State,Essential,CreatedUtc) VALUES ('market-ltc','LTC','PAPER_TRADING','ana','REGISTERED',0,SYSUTCDATETIME());
INSERT INTO rac.OrganizationLifecycle (MemberId,State,Reason,RecordedUtc)
SELECT Id,State,'INITIAL_REGISTRY',SYSUTCDATETIME() FROM rac.OrganizationMembers;
""");
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER rac.TR_OrganizationLifecycle_AppendOnly ON rac.OrganizationLifecycle AFTER UPDATE, DELETE AS BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM deleted) THROW 51000, ''Organization history is append-only.'', 1; END');");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationLifecycle_MemberId",
                schema: "rac",
                table: "OrganizationLifecycle",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationMembers_ReportsTo",
                schema: "rac",
                table: "OrganizationMembers",
                column: "ReportsTo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM rac.OrganizationMembers) THROW 51000, 'Organization registry cannot be discarded.', 1;");
            migrationBuilder.DropTable(
                name: "OrganizationLifecycle",
                schema: "rac");

            migrationBuilder.DropTable(
                name: "OrganizationMembers",
                schema: "rac");
        }
    }
}
