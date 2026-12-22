using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RimuoveTabellaOpportunita : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Opportunita");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Opportunita",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: false),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: true),
                    FaseOpportunitaId = table.Column<int>(type: "INTEGER", nullable: false),
                    ChiusuraPrevista = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    CrmKey = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFields = table.Column<string>(type: "TEXT", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Note = table.Column<string>(type: "TEXT", nullable: true),
                    Probabilita = table.Column<int>(type: "INTEGER", nullable: false),
                    ProprietarioId = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    Valore = table.Column<double>(type: "REAL", nullable: true),
                    Valuta = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Opportunita", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Opportunita_Aziende_AziendaId",
                        column: x => x.AziendaId,
                        principalTable: "Aziende",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Opportunita_Contatti_ContattoId",
                        column: x => x.ContattoId,
                        principalTable: "Contatti",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Opportunita_FasiOpportunita_FaseOpportunitaId",
                        column: x => x.FaseOpportunitaId,
                        principalTable: "FasiOpportunita",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_AziendaId_FaseOpportunitaId",
                table: "Opportunita",
                columns: new[] { "AziendaId", "FaseOpportunitaId" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_ContattoId",
                table: "Opportunita",
                column: "ContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_CrmKey",
                table: "Opportunita",
                column: "CrmKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Opportunita_FaseOpportunitaId",
                table: "Opportunita",
                column: "FaseOpportunitaId");
        }
    }
}
