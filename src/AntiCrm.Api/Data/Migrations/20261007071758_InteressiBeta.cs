using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InteressiBeta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InteressiBeta",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    EmailNormalizzata = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    ConsensoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    VersioneInformativa = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Origine = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InteressiBeta", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InteressiBeta_CreatedAt",
                table: "InteressiBeta",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_InteressiBeta_EmailNormalizzata",
                table: "InteressiBeta",
                column: "EmailNormalizzata",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InteressiBeta");
        }
    }
}
