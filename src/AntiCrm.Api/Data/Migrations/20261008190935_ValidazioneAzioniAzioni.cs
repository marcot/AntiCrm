using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ValidazioneAzioniAzioni : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Name è il campo di sistema degli oggetti custom. La migrazione conserva i dati creati con il precedente
            // campo titolo «nome» prima di rinominare la definizione.
            migrationBuilder.Sql("UPDATE RecordOggetto SET CustomFields = json_set(json_remove(CustomFields, '$.nome'), '$.name', json_extract(CustomFields, '$.nome')), Titolo = json_extract(CustomFields, '$.nome') WHERE json_type(CustomFields, '$.nome') IS NOT NULL AND EXISTS (SELECT 1 FROM CampiOggetto c WHERE c.OggettoCustomId = RecordOggetto.OggettoCustomId AND c.Chiave IN ('nome', 'titolo'));");
            migrationBuilder.Sql("UPDATE RecordOggetto SET CustomFields = json_set(coalesce(CustomFields, '{}'), '$.name', Titolo) WHERE json_type(CustomFields, '$.name') IS NULL;");
            migrationBuilder.Sql("UPDATE OggettiCustom SET CampoTitolo = 'name' WHERE CampoTitolo IN ('nome', 'titolo');");
            migrationBuilder.AddColumn<bool>(
                name: "Sistema",
                table: "CampiOggetto",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE CampiOggetto SET Chiave = 'name', Etichetta = 'Name', Sistema = 1, Obbligatorio = 1, Ordine = -100 WHERE Chiave IN ('nome', 'titolo');");

            migrationBuilder.AddColumn<string>(
                name: "Default",
                table: "CampiCustom",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Azioni",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Etichetta = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    SorgenteTipo = table.Column<string>(type: "TEXT", nullable: false),
                    SorgenteOggettoId = table.Column<int>(type: "INTEGER", nullable: true),
                    DestinazioneTipo = table.Column<string>(type: "TEXT", nullable: false),
                    DestinazioneOggettoId = table.Column<int>(type: "INTEGER", nullable: true),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    Configurazione = table.Column<string>(type: "TEXT", maxLength: 32000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Azioni", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Azioni_OggettiCustom_DestinazioneOggettoId",
                        column: x => x.DestinazioneOggettoId,
                        principalTable: "OggettiCustom",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Azioni_OggettiCustom_SorgenteOggettoId",
                        column: x => x.SorgenteOggettoId,
                        principalTable: "OggettiCustom",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DefaultCampi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    Chiave = table.Column<string>(type: "TEXT", nullable: false),
                    Valore = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DefaultCampi", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RegoleValidazione",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    OggettoCustomId = table.Column<int>(type: "INTEGER", nullable: true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Messaggio = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Espressione = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    PosizioneMessaggio = table.Column<int>(type: "INTEGER", nullable: false),
                    CampoMessaggio = table.Column<string>(type: "TEXT", maxLength: 160, nullable: true),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegoleValidazione", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegoleValidazione_OggettiCustom_OggettoCustomId",
                        column: x => x.OggettoCustomId,
                        principalTable: "OggettiCustom",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Azioni_DestinazioneOggettoId",
                table: "Azioni",
                column: "DestinazioneOggettoId");

            migrationBuilder.CreateIndex(
                name: "IX_Azioni_SorgenteOggettoId",
                table: "Azioni",
                column: "SorgenteOggettoId");

            migrationBuilder.CreateIndex(
                name: "IX_Azioni_SorgenteTipo_SorgenteOggettoId_Ordine",
                table: "Azioni",
                columns: new[] { "SorgenteTipo", "SorgenteOggettoId", "Ordine" });

            migrationBuilder.CreateIndex(
                name: "IX_DefaultCampi_Entita_Chiave",
                table: "DefaultCampi",
                columns: new[] { "Entita", "Chiave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RegoleValidazione_Entita_OggettoCustomId_Nome",
                table: "RegoleValidazione",
                columns: new[] { "Entita", "OggettoCustomId", "Nome" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RegoleValidazione_OggettoCustomId",
                table: "RegoleValidazione",
                column: "OggettoCustomId");

            var seedDate = new DateTime(2026, 10, 8, 0, 0, 0, DateTimeKind.Utc);
            migrationBuilder.InsertData(
                table: "DefaultCampi",
                columns: new[] { "Entita", "Chiave", "Valore", "CreatedAt", "UpdatedAt" },
                values: new object[,]
                {
                    { 0, "qualifica", "Da valutare", seedDate, seedDate },
                    { 1, "attivo", "true", seedDate, seedDate },
                    { 1, "statoImpiego", "Non verificato", seedDate, seedDate },
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE RecordOggetto SET CustomFields = json_set(json_remove(CustomFields, '$.name'), '$.nome', json_extract(CustomFields, '$.name')) WHERE json_type(CustomFields, '$.name') IS NOT NULL;");
            migrationBuilder.Sql("UPDATE OggettiCustom SET CampoTitolo = 'nome' WHERE CampoTitolo = 'name';");
            migrationBuilder.Sql("UPDATE CampiOggetto SET Chiave = 'nome', Etichetta = 'Nome' WHERE Chiave = 'name' AND Sistema = 1;");
            migrationBuilder.DropTable(
                name: "Azioni");

            migrationBuilder.DropTable(
                name: "DefaultCampi");

            migrationBuilder.DropTable(
                name: "RegoleValidazione");

            migrationBuilder.DropColumn(
                name: "Sistema",
                table: "CampiOggetto");

            migrationBuilder.DropColumn(
                name: "Default",
                table: "CampiCustom");
        }
    }
}
