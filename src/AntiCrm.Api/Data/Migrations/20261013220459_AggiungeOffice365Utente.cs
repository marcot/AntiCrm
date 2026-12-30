using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiungeOffice365Utente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Office365AccountEmail",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Office365AccountNome",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Office365Firma",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Office365Login",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Office365TokenProtetto",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Office365AccountEmail",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Office365AccountNome",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Office365Firma",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Office365Login",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Office365TokenProtetto",
                table: "AspNetUsers");
        }
    }
}
