using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZeroSrv.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class BansAndNetworkAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsLimited",
                table: "AspNetUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Bans",
                columns: table => new
                {
                    NetworkId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    MemberId = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bans", x => new { x.NetworkId, x.MemberId });
                });

            migrationBuilder.CreateTable(
                name: "UserNetworks",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    NetworkId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserNetworks", x => new { x.UserId, x.NetworkId });
                    table.ForeignKey(
                        name: "FK_UserNetworks_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Bans");

            migrationBuilder.DropTable(
                name: "UserNetworks");

            migrationBuilder.DropColumn(
                name: "IsLimited",
                table: "AspNetUsers");
        }
    }
}
