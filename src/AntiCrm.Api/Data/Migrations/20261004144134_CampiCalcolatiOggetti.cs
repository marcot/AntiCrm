using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class CampiCalcolatiOggetti : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CampiCalcolati_Entita_Chiave",
                table: "CampiCalcolati");

            migrationBuilder.AddColumn<int>(
                name: "OggettoCustomId",
                table: "CampiCalcolati",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CampiCalcolati_Entita_Chiave",
                table: "CampiCalcolati",
                columns: new[] { "Entita", "Chiave" },
                unique: true,
                filter: "OggettoCustomId IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CampiCalcolati_OggettoCustomId_Chiave",
                table: "CampiCalcolati",
                columns: new[] { "OggettoCustomId", "Chiave" },
                unique: true,
                filter: "OggettoCustomId IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_CampiCalcolati_OggettiCustom_OggettoCustomId",
                table: "CampiCalcolati",
                column: "OggettoCustomId",
                principalTable: "OggettiCustom",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CampiCalcolati_OggettiCustom_OggettoCustomId",
                table: "CampiCalcolati");

            migrationBuilder.DropIndex(
                name: "IX_CampiCalcolati_Entita_Chiave",
                table: "CampiCalcolati");

            migrationBuilder.DropIndex(
                name: "IX_CampiCalcolati_OggettoCustomId_Chiave",
                table: "CampiCalcolati");

            migrationBuilder.DropColumn(
                name: "OggettoCustomId",
                table: "CampiCalcolati");

            migrationBuilder.CreateIndex(
                name: "IX_CampiCalcolati_Entita_Chiave",
                table: "CampiCalcolati",
                columns: new[] { "Entita", "Chiave" },
                unique: true);
        }
    }
}
