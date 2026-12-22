using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AssistenteAiConfinato : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ConversazioniAssistente",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UtenteId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Titolo = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AggiornatoIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConversazioniAssistente", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AzioniAssistente",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ConversazioneAssistenteId = table.Column<int>(type: "INTEGER", nullable: false),
                    UtenteId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Tipo = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Payload = table.Column<string>(type: "TEXT", nullable: false),
                    Riepilogo = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Anteprima = table.Column<string>(type: "TEXT", maxLength: 16000, nullable: true),
                    Stato = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ScadeIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EseguitoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Risultato = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AzioniAssistente", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AzioniAssistente_ConversazioniAssistente_ConversazioneAssistenteId",
                        column: x => x.ConversazioneAssistenteId,
                        principalTable: "ConversazioniAssistente",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MessaggiAssistente",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ConversazioneAssistenteId = table.Column<int>(type: "INTEGER", nullable: false),
                    Ruolo = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Contenuto = table.Column<string>(type: "TEXT", maxLength: 16000, nullable: false),
                    Metadati = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessaggiAssistente", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MessaggiAssistente_ConversazioniAssistente_ConversazioneAssistenteId",
                        column: x => x.ConversazioneAssistenteId,
                        principalTable: "ConversazioniAssistente",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AzioniAssistente_ConversazioneAssistenteId",
                table: "AzioniAssistente",
                column: "ConversazioneAssistenteId");

            migrationBuilder.CreateIndex(
                name: "IX_AzioniAssistente_UtenteId_Stato_ScadeIl",
                table: "AzioniAssistente",
                columns: new[] { "UtenteId", "Stato", "ScadeIl" });

            migrationBuilder.CreateIndex(
                name: "IX_ConversazioniAssistente_UtenteId_AggiornatoIl",
                table: "ConversazioniAssistente",
                columns: new[] { "UtenteId", "AggiornatoIl" });

            migrationBuilder.CreateIndex(
                name: "IX_MessaggiAssistente_ConversazioneAssistenteId_CreatoIl",
                table: "MessaggiAssistente",
                columns: new[] { "ConversazioneAssistenteId", "CreatoIl" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AzioniAssistente");

            migrationBuilder.DropTable(
                name: "MessaggiAssistente");

            migrationBuilder.DropTable(
                name: "ConversazioniAssistente");
        }
    }
}
