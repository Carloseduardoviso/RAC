using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationMemberAsset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Asset",
                schema: "rac",
                table: "OrganizationMembers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
            migrationBuilder.Sql("""
EXEC(N'UPDATE rac.OrganizationMembers SET Asset = UPPER(SUBSTRING(Id,8,20))
WHERE Role = ''PAPER_TRADING'' AND Id IN (''market-btc'',''market-eth'',''market-sol'',''market-bnb'',''market-xrp'',''market-ada'',''market-doge'',''market-avax'',''market-link'',''market-dot'',''market-trx'',''market-ltc'');');
""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Asset",
                schema: "rac",
                table: "OrganizationMembers");
        }
    }
}
