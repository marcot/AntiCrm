using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ContattiCategoriaRuolo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CategoriaRuolo",
                table: "Contatti",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contatti_AziendaId_CategoriaRuolo",
                table: "Contatti",
                columns: new[] { "AziendaId", "CategoriaRuolo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Contatti_AziendaId_CategoriaRuolo",
                table: "Contatti");

            migrationBuilder.DropColumn(
                name: "CategoriaRuolo",
                table: "Contatti");
        }
    }
}
