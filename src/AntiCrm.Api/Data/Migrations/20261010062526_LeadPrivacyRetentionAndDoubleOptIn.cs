using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class LeadPrivacyRetentionAndDoubleOptIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AnonimizzatoIl",
                table: "Lead",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RichiedeDoubleOptIn",
                table: "FinalitaTrattamento",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "AnonimizzatoIl",
                table: "Consensi",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RichiestoDoubleOptIn",
                table: "Consensi",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "TokenOptInHash",
                table: "Consensi",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TokenOptInScadenza",
                table: "Consensi",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerificatoIl",
                table: "Consensi",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Consensi_TokenOptInHash",
                table: "Consensi",
                column: "TokenOptInHash",
                unique: true,
                filter: "TokenOptInHash IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Consensi_TokenOptInHash",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "AnonimizzatoIl",
                table: "Lead");

            migrationBuilder.DropColumn(
                name: "RichiedeDoubleOptIn",
                table: "FinalitaTrattamento");

            migrationBuilder.DropColumn(
                name: "AnonimizzatoIl",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "RichiestoDoubleOptIn",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "TokenOptInHash",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "TokenOptInScadenza",
                table: "Consensi");

            migrationBuilder.DropColumn(
                name: "VerificatoIl",
                table: "Consensi");
        }
    }
}
