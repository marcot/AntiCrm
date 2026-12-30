using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ModuloWebVersioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ModuliWeb_Slug",
                table: "ModuliWeb");

            migrationBuilder.RenameColumn(
                name: "Attivo",
                table: "ModuliWeb",
                newName: "Stato");

            migrationBuilder.AddColumn<int>(
                name: "NumeroVersione",
                table: "ModuliWeb",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_ModuliWeb_Slug_NumeroVersione",
                table: "ModuliWeb",
                columns: new[] { "Slug", "NumeroVersione" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ModuliWeb_Slug_NumeroVersione",
                table: "ModuliWeb");

            migrationBuilder.DropColumn(
                name: "NumeroVersione",
                table: "ModuliWeb");

            migrationBuilder.RenameColumn(
                name: "Stato",
                table: "ModuliWeb",
                newName: "Attivo");

            migrationBuilder.CreateIndex(
                name: "IX_ModuliWeb_Slug",
                table: "ModuliWeb",
                column: "Slug",
                unique: true);
        }
    }
}
