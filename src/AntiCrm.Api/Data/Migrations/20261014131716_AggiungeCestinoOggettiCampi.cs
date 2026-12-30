using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiungeCestinoOggettiCampi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RegoleValidazione_Entita_OggettoCustomId_Nome",
                table: "RegoleValidazione");

            migrationBuilder.DropIndex(
                name: "IX_OggettiCustom_Codice",
                table: "OggettiCustom");

            migrationBuilder.DropIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_Chiave",
                table: "DefinizioniRelazione");

            migrationBuilder.DropIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_SorgenteOggettoId_Chiave",
                table: "DefinizioniRelazione");

            migrationBuilder.DropIndex(
                name: "IX_CampiOggetto_OggettoCustomId_Chiave",
                table: "CampiOggetto");

            migrationBuilder.DropIndex(
                name: "IX_CampiCustom_Entita_Chiave",
                table: "CampiCustom");

            migrationBuilder.DropIndex(
                name: "IX_CampiCalcolati_Entita_Chiave",
                table: "CampiCalcolati");

            migrationBuilder.DropIndex(
                name: "IX_CampiCalcolati_OggettoCustomId_Chiave",
                table: "CampiCalcolati");

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "VisteOggetto",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "VisteOggetto",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "RegoleValidazione",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "RegoleValidazione",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "OggettiCustom",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "OggettiCustom",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "DefinizioniRelazione",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "DefinizioniRelazione",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "CampiOggetto",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "CampiOggetto",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "CampiCustom",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "CampiCustom",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "CampiCalcolati",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "CampiCalcolati",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EliminatoDa",
                table: "Azioni",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EliminatoIl",
                table: "Azioni",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RegoleValidazione_Entita_OggettoCustomId_Nome",
                table: "RegoleValidazione",
                columns: new[] { "Entita", "OggettoCustomId", "Nome" },
                unique: true,
                filter: "EliminatoIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OggettiCustom_Codice",
                table: "OggettiCustom",
                column: "Codice",
                unique: true,
                filter: "EliminatoIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_Chiave",
                table: "DefinizioniRelazione",
                columns: new[] { "SorgenteTipo", "Chiave" },
                unique: true,
                filter: "SorgenteOggettoId IS NULL AND EliminatoIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_SorgenteOggettoId_Chiave",
                table: "DefinizioniRelazione",
                columns: new[] { "SorgenteTipo", "SorgenteOggettoId", "Chiave" },
                unique: true,
                filter: "SorgenteOggettoId IS NOT NULL AND EliminatoIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CampiOggetto_OggettoCustomId_Chiave",
                table: "CampiOggetto",
                columns: new[] { "OggettoCustomId", "Chiave" },
                unique: true,
                filter: "EliminatoIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CampiCustom_Entita_Chiave",
                table: "CampiCustom",
                columns: new[] { "Entita", "Chiave" },
                unique: true,
                filter: "EliminatoIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CampiCalcolati_Entita_Chiave",
                table: "CampiCalcolati",
                columns: new[] { "Entita", "Chiave" },
                unique: true,
                filter: "OggettoCustomId IS NULL AND EliminatoIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CampiCalcolati_OggettoCustomId_Chiave",
                table: "CampiCalcolati",
                columns: new[] { "OggettoCustomId", "Chiave" },
                unique: true,
                filter: "OggettoCustomId IS NOT NULL AND EliminatoIl IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RegoleValidazione_Entita_OggettoCustomId_Nome",
                table: "RegoleValidazione");

            migrationBuilder.DropIndex(
                name: "IX_OggettiCustom_Codice",
                table: "OggettiCustom");

            migrationBuilder.DropIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_Chiave",
                table: "DefinizioniRelazione");

            migrationBuilder.DropIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_SorgenteOggettoId_Chiave",
                table: "DefinizioniRelazione");

            migrationBuilder.DropIndex(
                name: "IX_CampiOggetto_OggettoCustomId_Chiave",
                table: "CampiOggetto");

            migrationBuilder.DropIndex(
                name: "IX_CampiCustom_Entita_Chiave",
                table: "CampiCustom");

            migrationBuilder.DropIndex(
                name: "IX_CampiCalcolati_Entita_Chiave",
                table: "CampiCalcolati");

            migrationBuilder.DropIndex(
                name: "IX_CampiCalcolati_OggettoCustomId_Chiave",
                table: "CampiCalcolati");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "VisteOggetto");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "VisteOggetto");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "RegoleValidazione");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "RegoleValidazione");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "OggettiCustom");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "OggettiCustom");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "DefinizioniRelazione");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "DefinizioniRelazione");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "CampiOggetto");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "CampiOggetto");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "CampiCustom");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "CampiCustom");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "CampiCalcolati");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "CampiCalcolati");

            migrationBuilder.DropColumn(
                name: "EliminatoDa",
                table: "Azioni");

            migrationBuilder.DropColumn(
                name: "EliminatoIl",
                table: "Azioni");

            migrationBuilder.CreateIndex(
                name: "IX_RegoleValidazione_Entita_OggettoCustomId_Nome",
                table: "RegoleValidazione",
                columns: new[] { "Entita", "OggettoCustomId", "Nome" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OggettiCustom_Codice",
                table: "OggettiCustom",
                column: "Codice",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_Chiave",
                table: "DefinizioniRelazione",
                columns: new[] { "SorgenteTipo", "Chiave" },
                unique: true,
                filter: "SorgenteOggettoId IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DefinizioniRelazione_SorgenteTipo_SorgenteOggettoId_Chiave",
                table: "DefinizioniRelazione",
                columns: new[] { "SorgenteTipo", "SorgenteOggettoId", "Chiave" },
                unique: true,
                filter: "SorgenteOggettoId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CampiOggetto_OggettoCustomId_Chiave",
                table: "CampiOggetto",
                columns: new[] { "OggettoCustomId", "Chiave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CampiCustom_Entita_Chiave",
                table: "CampiCustom",
                columns: new[] { "Entita", "Chiave" },
                unique: true);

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
        }
    }
}
