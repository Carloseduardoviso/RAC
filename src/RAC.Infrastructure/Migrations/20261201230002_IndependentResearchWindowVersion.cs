using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class IndependentResearchWindowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IndependentResearchFreezes_ConfigurationId",
                schema: "rac",
                table: "IndependentResearchFreezes");

            migrationBuilder.AddColumn<string>(
                name: "WindowVersion",
                schema: "rac",
                table: "IndependentResearchFreezes",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "V1");

            migrationBuilder.CreateIndex(
                name: "IX_IndependentResearchFreezes_ConfigurationId_WindowVersion",
                schema: "rac",
                table: "IndependentResearchFreezes",
                columns: new[] { "ConfigurationId", "WindowVersion" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM rac.IndependentResearchFreezes WHERE WindowVersion <> 'V1') THROW 51000, 'Cannot downgrade while versioned research exists.', 1;");
            migrationBuilder.DropIndex(
                name: "IX_IndependentResearchFreezes_ConfigurationId_WindowVersion",
                schema: "rac",
                table: "IndependentResearchFreezes");

            migrationBuilder.DropColumn(
                name: "WindowVersion",
                schema: "rac",
                table: "IndependentResearchFreezes");

            migrationBuilder.CreateIndex(
                name: "IX_IndependentResearchFreezes_ConfigurationId",
                schema: "rac",
                table: "IndependentResearchFreezes",
                column: "ConfigurationId",
                unique: true);
        }
    }
}
