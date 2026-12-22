using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class LogSistema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LogSistema",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Data = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Livello = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    Evento = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Categoria = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Messaggio = table.Column<string>(type: "TEXT", nullable: false),
                    Dettagli = table.Column<string>(type: "TEXT", nullable: true),
                    UtenteId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    UtenteEmail = table.Column<string>(type: "TEXT", maxLength: 320, nullable: true),
                    IndirizzoIp = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ProvenienzaIp = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    Metodo = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    Percorso = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    TraceId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LogSistema", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LogSistema_Data",
                table: "LogSistema",
                column: "Data");

            migrationBuilder.CreateIndex(
                name: "IX_LogSistema_Evento_Data",
                table: "LogSistema",
                columns: new[] { "Evento", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_LogSistema_Livello_Data",
                table: "LogSistema",
                columns: new[] { "Livello", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_LogSistema_UtenteId_Data",
                table: "LogSistema",
                columns: new[] { "UtenteId", "Data" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LogSistema");
        }
    }
}
