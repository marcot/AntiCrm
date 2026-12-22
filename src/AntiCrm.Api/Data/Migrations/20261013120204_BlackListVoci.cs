using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class BlackListVoci : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VoceBlackList",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Livello = table.Column<int>(type: "INTEGER", nullable: false),
                    ValoreHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Valore = table.Column<string>(type: "TEXT", maxLength: 320, nullable: true),
                    Motivo = table.Column<int>(type: "INTEGER", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Origine = table.Column<int>(type: "INTEGER", nullable: false),
                    RichiestaInteressatoId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    RimossaIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RimossaDa = table.Column<string>(type: "TEXT", nullable: true),
                    MotivoRimozione = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VoceBlackList", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VoceBlackList_AziendaId",
                table: "VoceBlackList",
                column: "AziendaId");

            migrationBuilder.CreateIndex(
                name: "IX_VoceBlackList_ContattoId",
                table: "VoceBlackList",
                column: "ContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_VoceBlackList_Livello_ValoreHash",
                table: "VoceBlackList",
                columns: new[] { "Livello", "ValoreHash" },
                unique: true,
                filter: "RimossaIl IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VoceBlackList");
        }
    }
}
