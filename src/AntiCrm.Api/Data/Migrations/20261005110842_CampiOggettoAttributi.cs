using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class CampiOggettoAttributi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Default",
                table: "CampiOggetto",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Unico",
                table: "CampiOggetto",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "VisibileInLista",
                table: "CampiOggetto",
                type: "INTEGER",
                nullable: false,
                defaultValue: true); // i campi esistenti restano visibili come prima
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Default",
                table: "CampiOggetto");

            migrationBuilder.DropColumn(
                name: "Unico",
                table: "CampiOggetto");

            migrationBuilder.DropColumn(
                name: "VisibileInLista",
                table: "CampiOggetto");
        }
    }
}
