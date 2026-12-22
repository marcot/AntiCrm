using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Localizzazione : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Lingua",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Traduzioni",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Chiave = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Lingua = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Valore = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    Descrizione = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    AggiornataIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Traduzioni", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Traduzioni_Chiave_Lingua",
                table: "Traduzioni",
                columns: new[] { "Chiave", "Lingua" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Traduzioni");

            migrationBuilder.DropColumn(
                name: "Lingua",
                table: "AspNetUsers");
        }
    }
}
