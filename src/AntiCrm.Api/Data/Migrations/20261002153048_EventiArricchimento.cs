using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class EventiArricchimento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Livello",
                table: "StoricoModifiche",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DopoJobId",
                table: "Jobs",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Livello",
                table: "StoricoModifiche");

            migrationBuilder.DropColumn(
                name: "DopoJobId",
                table: "Jobs");
        }
    }
}
