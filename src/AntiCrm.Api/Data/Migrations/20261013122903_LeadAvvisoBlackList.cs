using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class LeadAvvisoBlackList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AvvisoBlackList",
                table: "Lead",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AvvisoBlackList",
                table: "Lead");
        }
    }
}
