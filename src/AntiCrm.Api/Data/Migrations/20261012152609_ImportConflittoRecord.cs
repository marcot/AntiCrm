using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ImportConflittoRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConflittoEntita",
                table: "RigheImport",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConflittoEtichetta",
                table: "RigheImport",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConflittoId",
                table: "RigheImport",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConflittoEntita",
                table: "RigheImport");

            migrationBuilder.DropColumn(
                name: "ConflittoEtichetta",
                table: "RigheImport");

            migrationBuilder.DropColumn(
                name: "ConflittoId",
                table: "RigheImport");
        }
    }
}
