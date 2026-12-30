using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class LeadAndConsensi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FasiOpportunita",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Codice = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    Probabilita = table.Column<int>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    Chiusa = table.Column<bool>(type: "INTEGER", nullable: false),
                    Vinta = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FasiOpportunita", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FinalitaTrattamento",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Codice = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Descrizione = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    BaseGiuridica = table.Column<int>(type: "INTEGER", nullable: false),
                    Obbligatoria = table.Column<bool>(type: "INTEGER", nullable: false),
                    ConservazioneGiorni = table.Column<int>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinalitaTrattamento", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RichiesteInteressati",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    Soggetto = table.Column<string>(type: "TEXT", maxLength: 320, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true),
                    Descrizione = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    Esito = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    Scadenza = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EvasaIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EvasaDa = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RichiesteInteressati", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StatiLead",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Codice = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    Chiuso = table.Column<bool>(type: "INTEGER", nullable: false),
                    Convertito = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StatiLead", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VersioniInformativa",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Codice = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Lingua = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Numero = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Testo = table.Column<string>(type: "TEXT", maxLength: 100000, nullable: false),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    PubblicataIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VersioniInformativa", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Opportunita",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CrmKey = table.Column<string>(type: "TEXT", nullable: false),
                    ProprietarioId = table.Column<string>(type: "TEXT", nullable: true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: false),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    FaseOpportunitaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Valore = table.Column<double>(type: "REAL", nullable: true),
                    Valuta = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false),
                    Probabilita = table.Column<int>(type: "INTEGER", nullable: false),
                    ChiusuraPrevista = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Note = table.Column<string>(type: "TEXT", nullable: true),
                    CustomFields = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Opportunita", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Opportunita_Aziende_AziendaId",
                        column: x => x.AziendaId,
                        principalTable: "Aziende",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Opportunita_Contatti_ContattoId",
                        column: x => x.ContattoId,
                        principalTable: "Contatti",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Opportunita_FasiOpportunita_FaseOpportunitaId",
                        column: x => x.FaseOpportunitaId,
                        principalTable: "FasiOpportunita",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Consensi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Soggetto = table.Column<string>(type: "TEXT", maxLength: 320, nullable: false),
                    EmailNormalizzata = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true),
                    FinalitaTrattamentoId = table.Column<int>(type: "INTEGER", nullable: false),
                    VersioneInformativaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Concesso = table.Column<bool>(type: "INTEGER", nullable: false),
                    RegistratoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RevocatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Fonte = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Modulo = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    SubmissionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    IndirizzoIp = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    UserAgent = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    Prova = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Consensi", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Consensi_FinalitaTrattamento_FinalitaTrattamentoId",
                        column: x => x.FinalitaTrattamentoId,
                        principalTable: "FinalitaTrattamento",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Consensi_VersioniInformativa_VersioneInformativaId",
                        column: x => x.VersioneInformativaId,
                        principalTable: "VersioniInformativa",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Lead",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CrmKey = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ProprietarioId = table.Column<string>(type: "TEXT", nullable: true),
                    StatoLeadId = table.Column<int>(type: "INTEGER", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", nullable: true),
                    Cognome = table.Column<string>(type: "TEXT", nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true),
                    Telefono = table.Column<string>(type: "TEXT", nullable: true),
                    AziendaDichiarata = table.Column<string>(type: "TEXT", nullable: true),
                    Fonte = table.Column<string>(type: "TEXT", nullable: true),
                    ModuloWeb = table.Column<string>(type: "TEXT", nullable: true),
                    SubmissionId = table.Column<string>(type: "TEXT", nullable: true),
                    PayloadOriginale = table.Column<string>(type: "TEXT", nullable: true),
                    Punteggio = table.Column<int>(type: "INTEGER", nullable: false),
                    MotivazionePunteggio = table.Column<string>(type: "TEXT", nullable: true),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    OpportunitaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ConvertitoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ConvertitoDa = table.Column<string>(type: "TEXT", nullable: true),
                    CustomFields = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lead", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Lead_Aziende_AziendaId",
                        column: x => x.AziendaId,
                        principalTable: "Aziende",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Lead_Contatti_ContattoId",
                        column: x => x.ContattoId,
                        principalTable: "Contatti",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Lead_Opportunita_OpportunitaId",
                        column: x => x.OpportunitaId,
                        principalTable: "Opportunita",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Lead_StatiLead_StatoLeadId",
                        column: x => x.StatoLeadId,
                        principalTable: "StatiLead",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Consensi_EmailNormalizzata",
                table: "Consensi",
                column: "EmailNormalizzata");

            migrationBuilder.CreateIndex(
                name: "IX_Consensi_FinalitaTrattamentoId",
                table: "Consensi",
                column: "FinalitaTrattamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Consensi_Soggetto_FinalitaTrattamentoId_RegistratoIl",
                table: "Consensi",
                columns: new[] { "Soggetto", "FinalitaTrattamentoId", "RegistratoIl" });

            migrationBuilder.CreateIndex(
                name: "IX_Consensi_VersioneInformativaId",
                table: "Consensi",
                column: "VersioneInformativaId");

            migrationBuilder.CreateIndex(
                name: "IX_FasiOpportunita_Codice",
                table: "FasiOpportunita",
                column: "Codice",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinalitaTrattamento_Codice",
                table: "FinalitaTrattamento",
                column: "Codice",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Lead_AziendaId",
                table: "Lead",
                column: "AziendaId");

            migrationBuilder.CreateIndex(
                name: "IX_Lead_ContattoId",
                table: "Lead",
                column: "ContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_Lead_CrmKey",
                table: "Lead",
                column: "CrmKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Lead_Email",
                table: "Lead",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_Lead_OpportunitaId",
                table: "Lead",
                column: "OpportunitaId");

            migrationBuilder.CreateIndex(
                name: "IX_Lead_StatoLeadId_Punteggio",
                table: "Lead",
                columns: new[] { "StatoLeadId", "Punteggio" });

            migrationBuilder.CreateIndex(
                name: "IX_Lead_SubmissionId",
                table: "Lead",
                column: "SubmissionId",
                unique: true,
                filter: "SubmissionId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_AziendaId_FaseOpportunitaId",
                table: "Opportunita",
                columns: new[] { "AziendaId", "FaseOpportunitaId" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_ContattoId",
                table: "Opportunita",
                column: "ContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_CrmKey",
                table: "Opportunita",
                column: "CrmKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_FaseOpportunitaId",
                table: "Opportunita",
                column: "FaseOpportunitaId");

            migrationBuilder.CreateIndex(
                name: "IX_RichiesteInteressati_Soggetto",
                table: "RichiesteInteressati",
                column: "Soggetto");

            migrationBuilder.CreateIndex(
                name: "IX_RichiesteInteressati_Stato_CreatedAt",
                table: "RichiesteInteressati",
                columns: new[] { "Stato", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_StatiLead_Codice",
                table: "StatiLead",
                column: "Codice",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VersioniInformativa_Codice_Numero",
                table: "VersioniInformativa",
                columns: new[] { "Codice", "Numero" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Consensi");

            migrationBuilder.DropTable(
                name: "Lead");

            migrationBuilder.DropTable(
                name: "RichiesteInteressati");

            migrationBuilder.DropTable(
                name: "FinalitaTrattamento");

            migrationBuilder.DropTable(
                name: "VersioniInformativa");

            migrationBuilder.DropTable(
                name: "Opportunita");

            migrationBuilder.DropTable(
                name: "StatiLead");

            migrationBuilder.DropTable(
                name: "FasiOpportunita");
        }
    }
}
