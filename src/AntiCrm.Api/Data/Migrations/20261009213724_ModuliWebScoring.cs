using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ModuliWebScoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ModuliWeb",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Slug = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    Configurazione = table.Column<string>(type: "TEXT", maxLength: 32000, nullable: false),
                    HtmlTemplate = table.Column<string>(type: "TEXT", maxLength: 100000, nullable: false),
                    CssTemplate = table.Column<string>(type: "TEXT", maxLength: 100000, nullable: false),
                    VersioneInformativaId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModuliWeb", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ModuliWeb_VersioniInformativa_VersioneInformativaId",
                        column: x => x.VersioneInformativaId,
                        principalTable: "VersioniInformativa",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "RegoleScoringLead",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Campo = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Operatore = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Valore = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    Punti = table.Column<int>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegoleScoringLead", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ModuliWeb_Slug",
                table: "ModuliWeb",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModuliWeb_VersioneInformativaId",
                table: "ModuliWeb",
                column: "VersioneInformativaId");

            migrationBuilder.CreateIndex(
                name: "IX_RegoleScoringLead_Campo_Nome",
                table: "RegoleScoringLead",
                columns: new[] { "Campo", "Nome" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ModuliWeb");

            migrationBuilder.DropTable(
                name: "RegoleScoringLead");
        }
    }
}
