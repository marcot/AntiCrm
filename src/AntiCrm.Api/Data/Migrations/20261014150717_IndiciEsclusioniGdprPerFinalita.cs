using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class IndiciEsclusioniGdprPerFinalita : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // La vecchia chiave unica lasciava passare più NULL in SQLite. Manteniamo
            // la traccia logica e rendiamo inattive le copie prima del nuovo indice.
            migrationBuilder.Sql("UPDATE EsclusioniGdpr SET RimossaIl = datetime('now'), RimossaDa = 'migrazione indici', MotivoRimozione = 'Duplicato di proiezione generale' WHERE RimossaIl IS NULL AND Id NOT IN (SELECT MAX(Id) FROM EsclusioniGdpr WHERE RimossaIl IS NULL GROUP BY Livello, ValoreHash, FinalitaTrattamentoId);");
            migrationBuilder.DropIndex(
                name: "IX_EsclusioniGdpr_Livello_ValoreHash_FinalitaTrattamentoId",
                table: "EsclusioniGdpr");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_Livello_ValoreHash",
                table: "EsclusioniGdpr",
                columns: new[] { "Livello", "ValoreHash" },
                unique: true,
                filter: "RimossaIl IS NULL AND FinalitaTrattamentoId IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_Livello_ValoreHash_FinalitaTrattamentoId",
                table: "EsclusioniGdpr",
                columns: new[] { "Livello", "ValoreHash", "FinalitaTrattamentoId" },
                unique: true,
                filter: "RimossaIl IS NULL AND FinalitaTrattamentoId IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EsclusioniGdpr_Livello_ValoreHash",
                table: "EsclusioniGdpr");

            migrationBuilder.DropIndex(
                name: "IX_EsclusioniGdpr_Livello_ValoreHash_FinalitaTrattamentoId",
                table: "EsclusioniGdpr");

            migrationBuilder.CreateIndex(
                name: "IX_EsclusioniGdpr_Livello_ValoreHash_FinalitaTrattamentoId",
                table: "EsclusioniGdpr",
                columns: new[] { "Livello", "ValoreHash", "FinalitaTrattamentoId" },
                unique: true,
                filter: "RimossaIl IS NULL");
        }
    }
}
