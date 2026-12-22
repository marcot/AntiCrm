using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiungeCestinoRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CestinoRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Tipo = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    OggettoCustomId = table.Column<int>(type: "INTEGER", nullable: true),
                    RecordId = table.Column<int>(type: "INTEGER", nullable: false),
                    Titolo = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    ProprietarioId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true),
                    EliminatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EliminatoDa = table.Column<string>(type: "TEXT", maxLength: 450, nullable: false),
                    NContatti = table.Column<int>(type: "INTEGER", nullable: false),
                    NCorrelati = table.Column<int>(type: "INTEGER", nullable: false),
                    Riferimenti = table.Column<string>(type: "TEXT", nullable: false),
                    Emails = table.Column<string>(type: "TEXT", nullable: false),
                    Payload = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CestinoRecord", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CestinoRecord_EliminatoDa",
                table: "CestinoRecord",
                column: "EliminatoDa");

            migrationBuilder.CreateIndex(
                name: "IX_CestinoRecord_EliminatoIl",
                table: "CestinoRecord",
                column: "EliminatoIl");

            migrationBuilder.CreateIndex(
                name: "IX_CestinoRecord_ProprietarioId",
                table: "CestinoRecord",
                column: "ProprietarioId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CestinoRecord");
        }
    }
}
