using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// I Contatti già presenti di un'Azienda, per riconoscere le persone lette da LinkedIn o dal web: per profilo LinkedIn,
/// poi per nome. Condiviso da «Trova referenti» e «Trova referenti Light».
/// </summary>
public sealed class ReferentiEsistenti
{
    private readonly HashSet<string> _profili = [];
    private readonly HashSet<string> _nomi = [];
    private readonly Dictionary<string, (int Id, string? Ruolo)> _perProfilo = [];
    private readonly Dictionary<string, (int Id, string? Ruolo)> _perNome = [];

    public static async Task<ReferentiEsistenti> LeggiAsync(AppDbContext db, int aziendaId, CancellationToken ct)
    {
        var r = new ReferentiEsistenti();
        var esistenti = await db.Contatti.AsNoTracking().Where(c => c.AziendaId == aziendaId)
            .Select(c => new { c.Id, c.Nome, c.Cognome, c.LinkedIn, c.Ruolo }).ToListAsync(ct);
        foreach (var c in esistenti)
        {
            var nome = PersonFinder.NormalizzaPersona($"{c.Nome} {c.Cognome}");
            r._nomi.Add(nome);
            r._perNome.TryAdd(nome, (c.Id, c.Ruolo));
            if (c.LinkedIn is not null && PersonFinder.ProfileIdDaUrl(c.LinkedIn) is { Length: > 0 } pid)
            {
                r._profili.Add(pid);
                r._perProfilo.TryAdd(pid, (c.Id, c.Ruolo));
            }
        }
        return r;
    }

    /// <summary>Vero se la persona è già in anagrafica (stesso profilo o stesso nome), o non ha un nome.</summary>
    public bool Presente(PersonEntry p)
    {
        if (p.Name.Trim().Length == 0) return true;
        return PersonFinder.ProfileIdDaUrl(p.LinkedInUrl) is { Length: > 0 } profilo && _profili.Contains(profilo)
            || _nomi.Contains(PersonFinder.NormalizzaPersona(p.Name));
    }

    /// <summary>Il Contatto già presente della persona, per profilo e poi per nome; tra quelli letti dal database.</summary>
    public bool Trova(PersonEntry p, out (int Id, string? Ruolo) noto)
    {
        return PersonFinder.ProfileIdDaUrl(p.LinkedInUrl) is { Length: > 0 } profilo && _perProfilo.TryGetValue(profilo, out noto)
            || _perNome.TryGetValue(PersonFinder.NormalizzaPersona(p.Name), out noto);
    }

    /// <summary>Registra una persona appena importata: una seconda occorrenza nella stessa lettura risulta presente.</summary>
    public void Aggiungi(PersonEntry p)
    {
        if (PersonFinder.ProfileIdDaUrl(p.LinkedInUrl) is { Length: > 0 } profilo) _profili.Add(profilo);
        _nomi.Add(PersonFinder.NormalizzaPersona(p.Name));
    }

    /// <summary>
    /// Crea il Contatto della persona (nome, ruolo, LinkedIn) e lo aggiunge al contesto, senza salvare. Null con il motivo
    /// se la validazione lo rifiuta.
    /// </summary>
    public async Task<(Contatto? Contatto, string? Scartato)> CreaAsync(ContestoItem ctx, EntitaService entita, int aziendaId, PersonEntry p, CancellationToken ct)
    {
        var c = new Contatto { AziendaId = aziendaId };
        try
        {
            await entita.ApplicaContattoAsync(c, new Dictionary<string, string?> { ["nomeCompleto"] = p.Name, ["ruolo"] = p.Role, ["linkedIn"] = p.LinkedInUrl }, ctx.Rif, ct);
        }
        catch (ValidazioneException ex)
        {
            return (null, $"{p.Name} ({string.Join("; ", ex.Errori.Values.SelectMany(x => x))})");
        }
        ctx.Db.Contatti.Add(c);
        Aggiungi(p);
        return (c, null);
    }
}
