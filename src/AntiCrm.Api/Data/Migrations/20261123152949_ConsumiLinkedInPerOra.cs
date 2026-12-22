using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConsumiLinkedInPerOra : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_ConsumiLinkedIn",
                table: "ConsumiLinkedIn");

            migrationBuilder.AddColumn<int>(
                name: "Ora",
                table: "ConsumiLinkedIn",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddPrimaryKey(
                name: "PK_ConsumiLinkedIn",
                table: "ConsumiLinkedIn",
                columns: new[] { "UtenteId", "Giorno", "Ora" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Senza l'ora la chiave è (utente, giorno): le ore dello stesso giorno si sommano nella prima, le altre si tolgono.
            migrationBuilder.Sql("""
                UPDATE ConsumiLinkedIn SET
                    Ricerche = (SELECT SUM(c.Ricerche) FROM ConsumiLinkedIn c WHERE c.UtenteId = ConsumiLinkedIn.UtenteId AND c.Giorno = ConsumiLinkedIn.Giorno),
                    Profili = (SELECT SUM(c.Profili) FROM ConsumiLinkedIn c WHERE c.UtenteId = ConsumiLinkedIn.UtenteId AND c.Giorno = ConsumiLinkedIn.Giorno),
                    Altre = (SELECT SUM(c.Altre) FROM ConsumiLinkedIn c WHERE c.UtenteId = ConsumiLinkedIn.UtenteId AND c.Giorno = ConsumiLinkedIn.Giorno)
                WHERE Ora = (SELECT MIN(c.Ora) FROM ConsumiLinkedIn c WHERE c.UtenteId = ConsumiLinkedIn.UtenteId AND c.Giorno = ConsumiLinkedIn.Giorno);
                DELETE FROM ConsumiLinkedIn
                WHERE Ora <> (SELECT MIN(c.Ora) FROM ConsumiLinkedIn c WHERE c.UtenteId = ConsumiLinkedIn.UtenteId AND c.Giorno = ConsumiLinkedIn.Giorno);
                """);

            migrationBuilder.DropPrimaryKey(
                name: "PK_ConsumiLinkedIn",
                table: "ConsumiLinkedIn");

            migrationBuilder.DropColumn(
                name: "Ora",
                table: "ConsumiLinkedIn");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ConsumiLinkedIn",
                table: "ConsumiLinkedIn",
                columns: new[] { "UtenteId", "Giorno" });
        }
    }
}
