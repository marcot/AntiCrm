using AntiCrm.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations;

/// <summary>Elimina il cookie LinkedIn storico condiviso e il suo stato globale.</summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261008120000_CookieLinkedInSoloPersonale")]
public partial class CookieLinkedInSoloPersonale : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DELETE FROM \"Impostazioni\" WHERE \"Chiave\" IN ('linkedin.li_at', 'linkedin.stato')");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Il segreto eliminato non può essere ripristinato: va reinserito dal singolo utente.
    }
}
