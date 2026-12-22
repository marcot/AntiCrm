using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiungeChiaviMcp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChiaviMcp",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    UtenteId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SolaLettura = table.Column<bool>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    Prefisso = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    HashSegreto = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UltimoUso = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DisattivataIl = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiaviMcp", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiaviMcp_Prefisso",
                table: "ChiaviMcp",
                column: "Prefisso",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiaviMcp_UtenteId",
                table: "ChiaviMcp",
                column: "UtenteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiaviMcp");
        }
    }
}
