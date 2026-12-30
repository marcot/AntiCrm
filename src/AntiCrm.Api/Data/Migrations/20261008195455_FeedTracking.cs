using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FeedTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Paese",
                table: "Aziende",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Settore",
                table: "Aziende",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EventiFeed",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Tipo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    EntitaId = table.Column<int>(type: "INTEGER", nullable: false),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Stato = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Confidenza = table.Column<int>(type: "INTEGER", nullable: false),
                    ValoreVecchio = table.Column<string>(type: "TEXT", nullable: true),
                    ValoreNuovo = table.Column<string>(type: "TEXT", nullable: true),
                    Evidenze = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    JobItemId = table.Column<long>(type: "INTEGER", nullable: true),
                    JobId = table.Column<int>(type: "INTEGER", nullable: true),
                    Paese = table.Column<string>(type: "TEXT", nullable: true),
                    Settore = table.Column<string>(type: "TEXT", nullable: true),
                    QualificaId = table.Column<int>(type: "INTEGER", nullable: true),
                    RilevatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ChiaveDedup = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventiFeed", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SnapshotImpieghiLinkedIn",
                columns: table => new
                {
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Azienda = table.Column<string>(type: "TEXT", nullable: true),
                    AziendaLinkedInUrl = table.Column<string>(type: "TEXT", nullable: true),
                    Ruolo = table.Column<string>(type: "TEXT", nullable: true),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Stato = table.Column<string>(type: "TEXT", nullable: false),
                    OsservatoIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SnapshotImpieghiLinkedIn", x => x.ContattoId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_Paese_Settore",
                table: "Aziende",
                columns: new[] { "Paese", "Settore" });

            migrationBuilder.CreateIndex(
                name: "IX_EventiFeed_AziendaId_RilevatoIl",
                table: "EventiFeed",
                columns: new[] { "AziendaId", "RilevatoIl" });

            migrationBuilder.CreateIndex(
                name: "IX_EventiFeed_ChiaveDedup",
                table: "EventiFeed",
                column: "ChiaveDedup",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EventiFeed_RilevatoIl_Id",
                table: "EventiFeed",
                columns: new[] { "RilevatoIl", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SnapshotImpieghiLinkedIn_OsservatoIl",
                table: "SnapshotImpieghiLinkedIn",
                column: "OsservatoIl");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EventiFeed");

            migrationBuilder.DropTable(
                name: "SnapshotImpieghiLinkedIn");

            migrationBuilder.DropIndex(
                name: "IX_Aziende_Paese_Settore",
                table: "Aziende");

            migrationBuilder.DropColumn(
                name: "Paese",
                table: "Aziende");

            migrationBuilder.DropColumn(
                name: "Settore",
                table: "Aziende");
        }
    }
}
