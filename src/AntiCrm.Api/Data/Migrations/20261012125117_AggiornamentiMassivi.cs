using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiornamentiMassivi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AggiornamentiMassivi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<string>(type: "TEXT", nullable: false),
                    Selezione = table.Column<string>(type: "TEXT", nullable: false),
                    Assegnazioni = table.Column<string>(type: "TEXT", nullable: false),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    Trovate = table.Column<int>(type: "INTEGER", nullable: false),
                    Modificate = table.Column<int>(type: "INTEGER", nullable: false),
                    Invariate = table.Column<int>(type: "INTEGER", nullable: false),
                    Saltate = table.Column<int>(type: "INTEGER", nullable: false),
                    Conflitti = table.Column<int>(type: "INTEGER", nullable: false),
                    Errori = table.Column<int>(type: "INTEGER", nullable: false),
                    UtenteId = table.Column<string>(type: "TEXT", nullable: false),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ApplicatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RipristinatoIl = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AggiornamentiMassivi", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RigheAggiornamento",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AggiornamentoMassivoId = table.Column<int>(type: "INTEGER", nullable: false),
                    EntitaId = table.Column<int>(type: "INTEGER", nullable: false),
                    VersionePrecedente = table.Column<int>(type: "INTEGER", nullable: false),
                    Esito = table.Column<int>(type: "INTEGER", nullable: false),
                    Messaggio = table.Column<string>(type: "TEXT", nullable: true),
                    Differenze = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RigheAggiornamento", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RigheAggiornamento_AggiornamentiMassivi_AggiornamentoMassivoId",
                        column: x => x.AggiornamentoMassivoId,
                        principalTable: "AggiornamentiMassivi",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RigheAggiornamento_AggiornamentoMassivoId",
                table: "RigheAggiornamento",
                column: "AggiornamentoMassivoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RigheAggiornamento");

            migrationBuilder.DropTable(
                name: "AggiornamentiMassivi");
        }
    }
}
