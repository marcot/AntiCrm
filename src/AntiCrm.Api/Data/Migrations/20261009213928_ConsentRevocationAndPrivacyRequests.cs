using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConsentRevocationAndPrivacyRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TokenRevocaHash",
                table: "Consensi",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TokenRevocaScadenza",
                table: "Consensi",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Consensi_TokenRevocaHash",
                table: "Consensi",
                column: "TokenRevocaHash",
                unique: true,
                filter: "TokenRevocaHash IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Consensi_TokenRevocaHash",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "TokenRevocaHash",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "TokenRevocaScadenza",
                table: "Consensi");
        }
    }
}
