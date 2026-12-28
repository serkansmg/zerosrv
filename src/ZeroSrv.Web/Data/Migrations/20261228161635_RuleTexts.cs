using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZeroSrv.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class RuleTexts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RuleTexts",
                columns: table => new
                {
                    NetworkId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RuleTexts", x => x.NetworkId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RuleTexts");
        }
    }
}
