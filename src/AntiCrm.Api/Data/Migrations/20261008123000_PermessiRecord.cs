using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PermessiRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProprietarioId",
                table: "RecordOggetto",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProprietarioId",
                table: "Aziende",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateTable(
                name: "CondivisioneRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    RecordId = table.Column<int>(type: "INTEGER", nullable: false),
                    UtenteId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Diritto = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CondivisioneRecord", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CondivisioneRecord_Entita_RecordId_UtenteId",
                table: "CondivisioneRecord",
                columns: new[] { "Entita", "RecordId", "UtenteId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CondivisioneRecord_UtenteId",
                table: "CondivisioneRecord",
                column: "UtenteId");

            // Record già esistenti. Il proprietario è chi li ha creati, se è un utente reale.
            migrationBuilder.Sql(
                "UPDATE Aziende SET ProprietarioId = CreatedBy WHERE CreatedBy IN (SELECT Id FROM AspNetUsers);");
            migrationBuilder.Sql(
                "UPDATE RecordOggetto SET ProprietarioId = CreatedBy WHERE CreatedBy IN (SELECT Id FROM AspNetUsers);");
            // Quelli senza un utente reale erano visibili e modificabili da tutti: restano condivisi con tutti (Modifica),
            // e il proprietario diventa il primo Admin per data di creazione (poi email). Nessun record resta senza proprietario.
            migrationBuilder.Sql(
                "INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) " +
                "SELECT 'azienda', Id, '*', 'Modifica', datetime('now'), 'migrazione', datetime('now') FROM Aziende WHERE ProprietarioId IS NULL;");
            migrationBuilder.Sql(
                "INSERT INTO CondivisioneRecord (Entita, RecordId, UtenteId, Diritto, CreatedAt, CreatedBy, UpdatedAt) " +
                "SELECT 'oggetto', Id, '*', 'Modifica', datetime('now'), 'migrazione', datetime('now') FROM RecordOggetto WHERE ProprietarioId IS NULL;");
            const string adminPredefinito =
                "(SELECT u.Id FROM AspNetUsers u JOIN AspNetUserRoles ur ON ur.UserId = u.Id " +
                "JOIN AspNetRoles r ON r.Id = ur.RoleId WHERE r.NormalizedName = 'ADMIN' ORDER BY u.CreatedAt, u.Email LIMIT 1)";
            migrationBuilder.Sql($"UPDATE Aziende SET ProprietarioId = {adminPredefinito} WHERE ProprietarioId IS NULL;");
            migrationBuilder.Sql($"UPDATE RecordOggetto SET ProprietarioId = {adminPredefinito} WHERE ProprietarioId IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CondivisioneRecord");

            migrationBuilder.DropColumn(
                name: "ProprietarioId",
                table: "RecordOggetto");

            migrationBuilder.DropColumn(
                name: "ProprietarioId",
                table: "Aziende");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "AspNetUsers");
        }
    }
}
