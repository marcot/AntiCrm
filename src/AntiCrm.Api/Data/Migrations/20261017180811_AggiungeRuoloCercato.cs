using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiungeRuoloCercato : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RuoloCercato",
                table: "Contatti",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contatti_AziendaId_RuoloCercato",
                table: "Contatti",
                columns: new[] { "AziendaId", "RuoloCercato" });

            // Fino a ora CategoriaRuolo conteneva la categoria dei Ruoli cercati: la si conserva lì, così priorità
            // e «Trova referenti» non cambiano. CategoriaRuolo passa poi alla tassonomia generale all'avvio.
            migrationBuilder.Sql("UPDATE Contatti SET RuoloCercato = CategoriaRuolo;");

            // I permessi di campo su «categoriaRuolo» limitavano i Ruoli cercati: quella regola passa a «ruoloCercato»,
            // così chi non li vedeva continua a non vederli. Il valore generale resta sotto la stessa chiave.
            migrationBuilder.Sql("INSERT OR IGNORE INTO PermessiCampo (Oggetto, Chiave, Ruolo, Livello) " +
                "SELECT Oggetto, 'ruoloCercato', Ruolo, Livello FROM PermessiCampo WHERE Oggetto = 'contatto' AND Chiave = 'categoriaRuolo';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Contatti_AziendaId_RuoloCercato",
                table: "Contatti");

            migrationBuilder.DropColumn(
                name: "RuoloCercato",
                table: "Contatti");
        }
    }
}
