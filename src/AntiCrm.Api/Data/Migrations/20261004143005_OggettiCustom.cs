using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class OggettiCustom : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OggettiCustom",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Codice = table.Column<string>(type: "TEXT", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Plurale = table.Column<string>(type: "TEXT", nullable: false),
                    CampoTitolo = table.Column<string>(type: "TEXT", nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OggettiCustom", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReportSalvati",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                    Condiviso = table.Column<bool>(type: "INTEGER", nullable: false),
                    Definizione = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportSalvati", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CampiOggetto",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OggettoCustomId = table.Column<int>(type: "INTEGER", nullable: false),
                    Chiave = table.Column<string>(type: "TEXT", nullable: false),
                    Etichetta = table.Column<string>(type: "TEXT", nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    Opzioni = table.Column<string>(type: "TEXT", nullable: true),
                    Obbligatorio = table.Column<bool>(type: "INTEGER", nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampiOggetto", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampiOggetto_OggettiCustom_OggettoCustomId",
                        column: x => x.OggettoCustomId,
                        principalTable: "OggettiCustom",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DefinizioniRelazione",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SorgenteTipo = table.Column<string>(type: "TEXT", nullable: false),
                    SorgenteOggettoId = table.Column<int>(type: "INTEGER", nullable: true),
                    DestinazioneTipo = table.Column<string>(type: "TEXT", nullable: false),
                    DestinazioneOggettoId = table.Column<int>(type: "INTEGER", nullable: true),
                    Chiave = table.Column<string>(type: "TEXT", nullable: false),
                    Etichetta = table.Column<string>(type: "TEXT", nullable: false),
                    EtichettaInversa = table.Column<string>(type: "TEXT", nullable: false),
                    Obbligatoria = table.Column<bool>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DefinizioniRelazione", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DefinizioniRelazione_OggettiCustom_DestinazioneOggettoId",
                        column: x => x.DestinazioneOggettoId,
                        principalTable: "OggettiCustom",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DefinizioniRelazione_OggettiCustom_SorgenteOggettoId",
                        column: x => x.SorgenteOggettoId,
                        principalTable: "OggettiCustom",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecordOggetto",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OggettoCustomId = table.Column<int>(type: "INTEGER", nullable: false),
                    Titolo = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFields = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordOggetto", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecordOggetto_OggettiCustom_OggettoCustomId",
                        column: x => x.OggettoCustomId,
                        principalTable: "OggettiCustom",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RelazioniOggetto",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DefinizioneRelazioneId = table.Column<int>(type: "INTEGER", nullable: false),
                    SorgenteAziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    SorgenteContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    SorgenteRecordId = table.Column<int>(type: "INTEGER", nullable: true),
                    DestinazioneAziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    DestinazioneContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    DestinazioneRecordId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RelazioniOggetto", x => x.Id);
                    table.CheckConstraint("CK_Relazioni_Destinazione", "(DestinazioneAziendaId IS NOT NULL) + (DestinazioneContattoId IS NOT NULL) + (DestinazioneRecordId IS NOT NULL) = 1");
                    table.CheckConstraint("CK_Relazioni_Sorgente", "(SorgenteAziendaId IS NOT NULL) + (SorgenteContattoId IS NOT NULL) + (SorgenteRecordId IS NOT NULL) = 1");
                    table.ForeignKey(
                        name: "FK_RelazioniOggetto_Aziende_DestinazioneAziendaId",
                        column: x => x.DestinazioneAziendaId,
                        principalTable: "Aziende",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RelazioniOggetto_Aziende_SorgenteAziendaId",
                        column: x => x.SorgenteAziendaId,
                        principalTable: "Aziende",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RelazioniOggetto_Contatti_DestinazioneContattoId",
                        column: x => x.DestinazioneContattoId,
                        principalTable: "Contatti",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RelazioniOggetto_Contatti_SorgenteContattoId",
                        column: x => x.SorgenteContattoId,
                        principalTable: "Contatti",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RelazioniOggetto_DefinizioniRelazione_DefinizioneRelazioneId",
                        column: x => x.DefinizioneRelazioneId,
                        principalTable: "DefinizioniRelazione",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RelazioniOggetto_RecordOggetto_DestinazioneRecordId",
                        column: x => x.DestinazioneRecordId,
                        principalTable: "RecordOggetto",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RelazioniOggetto_RecordOggetto_SorgenteRecordId",
                        column: x => x.SorgenteRecordId,
                        principalTable: "RecordOggetto",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CampiOggetto_OggettoCustomId_Chiave",
                table: "CampiOggetto",
                columns: new[] { "OggettoCustomId", "Chiave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DefinizioniRelazione_DestinazioneOggettoId",
                table: "DefinizioniRelazione",
                column: "DestinazioneOggettoId");

            migrationBuilder.CreateIndex(
                name: "IX_DefinizioniRelazione_SorgenteOggettoId",
                table: "DefinizioniRelazione",
                column: "SorgenteOggettoId");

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
                name: "IX_OggettiCustom_Codice",
                table: "OggettiCustom",
                column: "Codice",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecordOggetto_OggettoCustomId_Titolo",
                table: "RecordOggetto",
                columns: new[] { "OggettoCustomId", "Titolo" });

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DefinizioneRelazioneId_DestinazioneAziendaId",
                table: "RelazioniOggetto",
                columns: new[] { "DefinizioneRelazioneId", "DestinazioneAziendaId" });

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DefinizioneRelazioneId_DestinazioneContattoId",
                table: "RelazioniOggetto",
                columns: new[] { "DefinizioneRelazioneId", "DestinazioneContattoId" });

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DefinizioneRelazioneId_DestinazioneRecordId",
                table: "RelazioniOggetto",
                columns: new[] { "DefinizioneRelazioneId", "DestinazioneRecordId" });

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DefinizioneRelazioneId_SorgenteAziendaId",
                table: "RelazioniOggetto",
                columns: new[] { "DefinizioneRelazioneId", "SorgenteAziendaId" },
                unique: true,
                filter: "SorgenteAziendaId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DefinizioneRelazioneId_SorgenteContattoId",
                table: "RelazioniOggetto",
                columns: new[] { "DefinizioneRelazioneId", "SorgenteContattoId" },
                unique: true,
                filter: "SorgenteContattoId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DefinizioneRelazioneId_SorgenteRecordId",
                table: "RelazioniOggetto",
                columns: new[] { "DefinizioneRelazioneId", "SorgenteRecordId" },
                unique: true,
                filter: "SorgenteRecordId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DestinazioneAziendaId",
                table: "RelazioniOggetto",
                column: "DestinazioneAziendaId");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DestinazioneContattoId",
                table: "RelazioniOggetto",
                column: "DestinazioneContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_DestinazioneRecordId",
                table: "RelazioniOggetto",
                column: "DestinazioneRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_SorgenteAziendaId",
                table: "RelazioniOggetto",
                column: "SorgenteAziendaId");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_SorgenteContattoId",
                table: "RelazioniOggetto",
                column: "SorgenteContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_RelazioniOggetto_SorgenteRecordId",
                table: "RelazioniOggetto",
                column: "SorgenteRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportSalvati_OwnerId",
                table: "ReportSalvati",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CampiOggetto");

            migrationBuilder.DropTable(
                name: "RelazioniOggetto");

            migrationBuilder.DropTable(
                name: "ReportSalvati");

            migrationBuilder.DropTable(
                name: "DefinizioniRelazione");

            migrationBuilder.DropTable(
                name: "RecordOggetto");

            migrationBuilder.DropTable(
                name: "OggettiCustom");
        }
    }
}
