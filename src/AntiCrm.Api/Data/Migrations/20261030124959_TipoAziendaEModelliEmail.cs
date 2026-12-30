using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TipoAziendaEModelliEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TipoAzienda",
                table: "Aziende",
                type: "TEXT",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ModelliEmailPersonali",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UtenteId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Oggetto = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    CorpoHtml = table.Column<string>(type: "TEXT", maxLength: 100000, nullable: false),
                    TipoAzienda = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Predefinito = table.Column<bool>(type: "INTEGER", nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelliEmailPersonali", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ModelliEmailPersonali_UtenteId_TipoAzienda_Attivo",
                table: "ModelliEmailPersonali",
                columns: new[] { "UtenteId", "TipoAzienda", "Attivo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ModelliEmailPersonali");

            migrationBuilder.DropColumn(
                name: "TipoAzienda",
                table: "Aziende");
        }
    }
}
