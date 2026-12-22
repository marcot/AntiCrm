using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Data;

/// <summary>
/// Dati dimostrativi interamente fittizi (nomi generati, domini <c>.example</c>, partite IVA non reali) per provare l'app
/// subito dopo l'installazione. Si attiva solo con <c>ANTICRM_SEED_DEMO=true</c> e solo su un database senza Aziende:
/// non tocca mai dati esistenti. Generazione deterministica (seme fisso), quindi uguale a ogni installazione.
/// </summary>
public static class DemoSeeder
{
    private static readonly string[] Prefissi = ["Alfa", "Beta", "Delta", "Nova", "Orizzonte", "Pixel", "Vega", "Zenit", "Aurora", "Borea", "Cometa", "Dedalo", "Eco", "Faro", "Giano", "Helios", "Iride", "Kappa", "Lince", "Meridiana"];
    private static readonly string[] Suffissi = ["Software", "Sistemi", "Consulting", "Digital", "Soluzioni", "Network", "Labs", "Servizi", "Informatica", "Group"];
    private static readonly (string Citta, string Provincia, string Regione)[] Luoghi =
    [
        ("Milano", "MI", "Lombardia"), ("Torino", "TO", "Piemonte"), ("Bologna", "BO", "Emilia-Romagna"), ("Padova", "PD", "Veneto"),
        ("Firenze", "FI", "Toscana"), ("Roma", "RM", "Lazio"), ("Napoli", "NA", "Campania"), ("Bari", "BA", "Puglia"),
    ];
    private static readonly string[] Nomi = ["Anna", "Luca", "Giulia", "Marco", "Sara", "Paolo", "Elena", "Matteo", "Chiara", "Davide", "Marta", "Andrea", "Laura", "Simone", "Irene"];
    private static readonly string[] Cognomi = ["Rossi", "Bianchi", "Verdi", "Neri", "Gallo", "Costa", "Fontana", "Ricci", "Moretti", "Conti", "Bruno", "Greco", "Lombardi", "Marino", "Esposito"];
    private static readonly string[] Ruoli = ["CEO", "CTO", "Responsabile Commerciale", "Responsabile IT", "Direttore Marketing", "Head of Partnerships", "Sales Manager", "Project Manager"];

    public static async Task SeedAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await db.Aziende.IgnoreQueryFilters().AnyAsync(ct))
        {
            logger.LogInformation("Dati demo non creati: il database contiene già delle Aziende");
            return;
        }

        db.Audit.Imposta(AuditContext.Sistema, Origine.Sistema);
        var qualifiche = await db.Qualifiche.OrderBy(q => q.Ordine).Select(q => q.Id).ToListAsync(ct);
        if (qualifiche.Count == 0) return;
        var rnd = new Random(20260101);
        var tipi = Enum.GetValues<TipoAzienda>();

        for (var i = 0; i < 50; i++)
        {
            var nome = $"{Prefissi[i % Prefissi.Length]} {Suffissi[i / Prefissi.Length * 3 % Suffissi.Length]}";
            var slug = nome.ToLowerInvariant().Replace(' ', '-');
            var (citta, prov, reg) = Luoghi[rnd.Next(Luoghi.Length)];
            var azienda = new Azienda
            {
                RagioneSociale = $"{nome} S.r.l.",
                PartitaIva = $"9{i:D10}",
                QualificaId = qualifiche[rnd.Next(qualifiche.Count)],
                Fatturato = rnd.Next(2, 400) * 50_000m,
                Sito = $"https://www.{slug}.example",
                Telefono = $"+39 02 0100 {1000 + i}",
                Citta = citta, Provincia = prov, Regione = reg, Paese = "IT",
                TipoAzienda = tipi[rnd.Next(tipi.Length)],
                Note = "Azienda fittizia generata dai dati demo.",
            };
            var quanti = 1 + rnd.Next(3);
            for (var j = 0; j < quanti; j++)
            {
                var n = Nomi[rnd.Next(Nomi.Length)];
                var c = Cognomi[rnd.Next(Cognomi.Length)];
                azienda.Contatti.Add(new Contatto
                {
                    Nome = n, Cognome = c, Ruolo = Ruoli[rnd.Next(Ruoli.Length)],
                    Email = $"{n.ToLowerInvariant()}.{c.ToLowerInvariant()}@{slug}.example",
                    Telefono = $"+39 333 {rnd.Next(1000000, 9999999)}",
                    Principale = j == 0,
                });
            }
            db.Aziende.Add(azienda);
        }
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Creati i dati demo: {Aziende} Aziende fittizie", 50);
    }
}
