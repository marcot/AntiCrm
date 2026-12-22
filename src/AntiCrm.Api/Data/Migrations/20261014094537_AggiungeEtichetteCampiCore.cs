using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiungeEtichetteCampiCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EtichetteCampiCore",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    Chiave = table.Column<string>(type: "TEXT", nullable: false),
                    Etichetta = table.Column<string>(type: "TEXT", nullable: true),
                    VisibileInLista = table.Column<bool>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EtichetteCampiCore", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EtichetteCampiCore_Entita_Chiave",
                table: "EtichetteCampiCore",
                columns: new[] { "Entita", "Chiave" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EtichetteCampiCore");
        }
    }
}
