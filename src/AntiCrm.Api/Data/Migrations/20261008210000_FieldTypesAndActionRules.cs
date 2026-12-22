using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

using AntiCrm.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace AntiCrm.Api.Data.Migrations;

[Migration("20261008210000_FieldTypesAndActionRules")]
[DbContext(typeof(AppDbContext))]
public partial class FieldTypesAndActionRules : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "CampiCustom", "CampiOggetto" })
        {
            migrationBuilder.AddColumn<string>(name: "CodiceValuta", table: table, type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<int>(name: "Scala", table: table, type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<string>(name: "FormatoAutoNumero", table: table, type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<long>(name: "ProssimoAutoNumero", table: table, type: "INTEGER", nullable: true);
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "CampiCustom", "CampiOggetto" })
        {
            migrationBuilder.DropColumn(name: "CodiceValuta", table: table);
            migrationBuilder.DropColumn(name: "Scala", table: table);
            migrationBuilder.DropColumn(name: "FormatoAutoNumero", table: table);
            migrationBuilder.DropColumn(name: "ProssimoAutoNumero", table: table);
        }
    }
}
