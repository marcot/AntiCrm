using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class VisualizzazioniRecenti : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VisualizzazioniRecenti",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UtenteId = table.Column<string>(type: "TEXT", nullable: false),
                    Tipo = table.Column<string>(type: "TEXT", nullable: false),
                    OggettoCustomId = table.Column<int>(type: "INTEGER", nullable: false),
                    RecordId = table.Column<int>(type: "INTEGER", nullable: false),
                    VistoIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisualizzazioniRecenti", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VisualizzazioniRecenti_UtenteId_Tipo_OggettoCustomId_RecordId",
                table: "VisualizzazioniRecenti",
                columns: new[] { "UtenteId", "Tipo", "OggettoCustomId", "RecordId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VisualizzazioniRecenti_UtenteId_VistoIl",
                table: "VisualizzazioniRecenti",
                columns: new[] { "UtenteId", "VistoIl" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VisualizzazioniRecenti");
        }
    }
}
