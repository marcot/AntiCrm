using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AntiCrm.Api.Data;

/// <summary>Usata solo da dotnet-ef per generare le migrazioni.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=design.db").Options, new SistemaAuditContext(), new SistemaVisibilitaContext());
}

/// <summary>Contesto di audit fuori da una richiesta HTTP (worker, design time).</summary>
public sealed class SistemaAuditContext : IAuditContext
{
    public string UtenteId { get; private set; } = AuditContext.Sistema;
    public Origine Origine { get; private set; } = Origine.Sistema;
    public int? OrigineId { get; private set; }

    public void Imposta(string utenteId, Origine origine, int? origineId = null)
    {
        UtenteId = utenteId;
        Origine = origine;
        OrigineId = origineId;
    }
}

/// <summary>Visibilità fuori da una richiesta HTTP: nessun filtro (worker, design time).</summary>
public sealed class SistemaVisibilitaContext : IVisibilitaContext
{
    public bool Filtra => false;
    public bool Admin => true;
    public string? UtenteId => null;
    public void ImpostaUtente(string utenteId, bool admin) { }
}
