using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeparazioneEsclusioniConsensi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_VoceBlackList_Livello_ValoreHash",
                table: "VoceBlackList");

            migrationBuilder.AddColumn<DateTime>(
                name: "ScadeIl",
                table: "VoceBlackList",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TipoLista",
                table: "VoceBlackList",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // Le vecchie righe OptOut restano leggibili per compatibilità, ma da ora hanno una scadenza
            // autonoma e non condividono più il discriminante delle esclusioni business.
            migrationBuilder.Sql("UPDATE VoceBlackList SET TipoLista = 1, ScadeIl = datetime(CreatedAt, '+3 years') WHERE Motivo = 0;");

            migrationBuilder.CreateTable(
                name: "EsclusioniGdpr",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Livello = table.Column<int>(type: "INTEGER", nullable: false),
                    ValoreHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ConsensoId = table.Column<int>(type: "INTEGER", nullable: true),
                    FinalitaTrattamentoId = table.Column<int>(type: "INTEGER", nullable: true),
                    Origine = table.Column<int>(type: "INTEGER", nullable: false),
                    RichiestaInteressatoId = table.Column<int>(type: "INTEGER", nullable: true),
                    GenerataIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ScadeIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RimossaIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RimossaDa = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    MotivoRimozione = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EsclusioniGdpr", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EsclusioniGdpr_Consensi_ConsensoId",
                        column: x => x.ConsensoId,
                        principalTable: "Consensi",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EsclusioniGdpr_FinalitaTrattamento_FinalitaTrattamentoId",
                        column: x => x.FinalitaTrattamentoId,
                        principalTable: "FinalitaTrattamento",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VoceBlackList_Livello_TipoLista_ValoreHash",
                table: "VoceBlackList",
                columns: new[] { "Livello", "TipoLista", "ValoreHash" },
                unique: true,
                filter: "RimossaIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Consensi_EmailNormalizzata_FinalitaTrattamentoId_RegistratoIl",
                table: "Consensi",
                columns: new[] { "EmailNormalizzata", "FinalitaTrattamentoId", "RegistratoIl" });

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_AziendaId",
                table: "EsclusioniGdpr",
                column: "AziendaId");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_ConsensoId",
                table: "EsclusioniGdpr",
                column: "ConsensoId");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_ContattoId",
                table: "EsclusioniGdpr",
                column: "ContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_FinalitaTrattamentoId",
                table: "EsclusioniGdpr",
                column: "FinalitaTrattamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_Livello_ValoreHash_FinalitaTrattamentoId",
                table: "EsclusioniGdpr",
                columns: new[] { "Livello", "ValoreHash", "FinalitaTrattamentoId" },
                unique: true,
                filter: "RimossaIl IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_ScadeIl",
                table: "EsclusioniGdpr",
                column: "ScadeIl");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EsclusioniGdpr");

            migrationBuilder.DropIndex(
                name: "IX_VoceBlackList_Livello_TipoLista_ValoreHash",
                table: "VoceBlackList");

            migrationBuilder.DropIndex(
                name: "IX_Consensi_EmailNormalizzata_FinalitaTrattamentoId_RegistratoIl",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "ScadeIl",
                table: "VoceBlackList");

            migrationBuilder.DropColumn(
                name: "TipoLista",
                table: "VoceBlackList");

            migrationBuilder.CreateIndex(
                name: "IX_VoceBlackList_Livello_ValoreHash",
                table: "VoceBlackList",
                columns: new[] { "Livello", "ValoreHash" },
                unique: true,
                filter: "RimossaIl IS NULL");
        }
    }
}
