using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class CacheEConsumiLinkedIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CacheLinkedIn",
                columns: table => new
                {
                    Chiave = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    Corpo = table.Column<byte[]>(type: "BLOB", nullable: false),
                    LettoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ScadeIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CacheLinkedIn", x => x.Chiave);
                });

            migrationBuilder.CreateTable(
                name: "ConsumiLinkedIn",
                columns: table => new
                {
                    UtenteId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Giorno = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Ricerche = table.Column<int>(type: "INTEGER", nullable: false),
                    Profili = table.Column<int>(type: "INTEGER", nullable: false),
                    Altre = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsumiLinkedIn", x => new { x.UtenteId, x.Giorno });
                });

            migrationBuilder.CreateIndex(
                name: "IX_CacheLinkedIn_ScadeIl",
                table: "CacheLinkedIn",
                column: "ScadeIl");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CacheLinkedIn");

            migrationBuilder.DropTable(
                name: "ConsumiLinkedIn");
        }
    }
}
