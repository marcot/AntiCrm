using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RimuoveTabellaLead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Lead");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Lead",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    StatoLeadId = table.Column<int>(type: "INTEGER", nullable: false),
                    AnonimizzatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AvvisoBlackList = table.Column<string>(type: "TEXT", nullable: true),
                    AziendaDichiarata = table.Column<string>(type: "TEXT", nullable: true),
                    Cognome = table.Column<string>(type: "TEXT", nullable: true),
                    ConvertitoDa = table.Column<string>(type: "TEXT", nullable: true),
                    ConvertitoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    CrmKey = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    CustomFields = table.Column<string>(type: "TEXT", nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true),
                    Fonte = table.Column<string>(type: "TEXT", nullable: true),
                    ModuloWeb = table.Column<string>(type: "TEXT", nullable: true),
                    MotivazionePunteggio = table.Column<string>(type: "TEXT", nullable: true),
                    Nome = table.Column<string>(type: "TEXT", nullable: true),
                    OpportunitaId = table.Column<int>(type: "INTEGER", nullable: true),
                    PayloadOriginale = table.Column<string>(type: "TEXT", nullable: true),
                    ProprietarioId = table.Column<string>(type: "TEXT", nullable: true),
                    Punteggio = table.Column<int>(type: "INTEGER", nullable: false),
                    SubmissionId = table.Column<string>(type: "TEXT", nullable: true),
                    Telefono = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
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
                        name: "FK_Lead_StatiLead_StatoLeadId",
                        column: x => x.StatoLeadId,
                        principalTable: "StatiLead",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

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
                name: "IX_Lead_StatoLeadId_Punteggio",
                table: "Lead",
                columns: new[] { "StatoLeadId", "Punteggio" });

            migrationBuilder.CreateIndex(
                name: "IX_Lead_SubmissionId",
                table: "Lead",
                column: "SubmissionId",
                unique: true,
                filter: "SubmissionId IS NOT NULL");
        }
    }
}
