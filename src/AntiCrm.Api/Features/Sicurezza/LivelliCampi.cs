using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Sicurezza;

/// <summary>
/// Livelli dei campi per il ruolo di chi legge o scrive (Object Manager, fase 7, punto 3). Senza un utente (job di
/// sistema, seeder, migrazioni) non c'è restrizione: <see cref="Liberi"/>. Con un utente vale il suo ruolo, Admin o User.
/// </summary>
public sealed class LivelliCampi
{
    /// <summary>Nessuna restrizione: usato dalla configurazione (Object Manager, editor dei campi calcolati) e dal sistema.</summary>
    public static readonly LivelliCampi Liberi = new(null, []);

    /// <summary>Chiavi del catalogo sempre visibili: sono il titolo del record o il suo identificativo.</summary>
    public static readonly IReadOnlySet<string> SempreVisibili = new HashSet<string>(StringComparer.Ordinal)
    {
        "id", "name", "titolo", "custom.nome", "ragioneSociale", "nomeCompleto", "azienda.ragioneSociale",
    };

    /// <summary>Il ruolo i cui livelli si applicano, o null se non c'è restrizione.</summary>
    public string? Ruolo { get; }
    // Le chiavi dei campi sono minuscole (regola del Developer Name): il confronto ignora la maiuscola per non lasciare varianti.
    private readonly Dictionary<string, string> _livelli;

    private LivelliCampi(string? ruolo, Dictionary<string, string> livelli)
    {
        Ruolo = ruolo;
        _livelli = livelli;
    }

    public bool Restretti => Ruolo is not null;

    /// <summary>Scope dei campi di Azienda e Contatto e dei campi di un oggetto custom («oggetto:{id}»).</summary>
    public const string Azienda = "azienda";
    public const string Contatto = "contatto";
    public static string ScopeOggetto(int oggettoId) => $"oggetto:{oggettoId}";

    /// <summary>Chiave di permesso di un campo di oggetto custom: come nel catalogo, «custom.{chiave}»; Name resta «name».</summary>
    public static string ChiaveCampoOggetto(string chiave) => chiave == "name" ? "name" : $"custom.{chiave}";

    /// <summary>Livello del campo per il ruolo corrente. Un campo non elencato è <see cref="LivelloCampo.Modifica"/>.</summary>
    public string Di(string oggetto, string chiave) =>
        SempreVisibili.Contains(chiave) ? LivelloCampo.Modifica : _livelli.GetValueOrDefault($"{oggetto}|{chiave}", LivelloCampo.Modifica);

    public bool Nascosto(string oggetto, string chiave) => Di(oggetto, chiave) == LivelloCampo.Nascosto;

    /// <summary>Chiavi nascoste per uno scope (azienda, contatto).</summary>
    public IEnumerable<string> ChiaviNascoste(string oggetto) =>
        _livelli.Where(x => x.Value == LivelloCampo.Nascosto && x.Key.StartsWith(oggetto + "|", StringComparison.Ordinal))
            .Select(x => x.Key[(oggetto.Length + 1)..]);

    /// <summary>
    /// Nome con cui lo storico registra un campo core: la proprietà C# con la maiuscola («telefono» → «Telefono»).
    /// I campi custom restano «custom.{chiave}» e le relazioni hanno il loro prefisso: si lasciano come sono.
    /// </summary>
    public static string CampoStorico(string chiave) =>
        chiave.Contains('.') || chiave.Length == 0 ? chiave : char.ToUpperInvariant(chiave[0]) + chiave[1..];

    /// <summary>Chiavi nascoste dei campi custom di qualsiasi oggetto, senza il prefisso «custom.» (lo storico le riporta così).</summary>
    public IEnumerable<string> ChiaviNascosteOggetti() =>
        _livelli.Where(x => x.Value == LivelloCampo.Nascosto && x.Key.StartsWith("oggetto:", StringComparison.Ordinal))
            .Select(x => x.Key[(x.Key.IndexOf('|') + 1)..])
            .Select(k => k.StartsWith("custom.", StringComparison.Ordinal) ? k["custom.".Length..] : k);

    /// <summary>Il campo si può leggere (non è nascosto).</summary>
    public bool Leggibile(string oggetto, string chiave) => !Nascosto(oggetto, chiave);

    /// <summary>Il campo si può cambiare: solo con livello Modifica.</summary>
    public bool Modificabile(string oggetto, string chiave) => Di(oggetto, chiave) == LivelloCampo.Modifica;

    /// <summary>Carica i livelli del ruolo di chi sta operando: una query sola per richiesta, la tabella è piccola.</summary>
    public static async Task<LivelliCampi> PerUtenteAsync(AppDbContext db, IVisibilitaContext vis, CancellationToken ct)
    {
        if (vis.UtenteId is null) return Liberi;
        var ruolo = vis.Admin ? Ruoli.Admin : Ruoli.User;
        var righe = await db.PermessiCampo.AsNoTracking()
            .Where(p => p.Ruolo == ruolo && p.Livello != LivelloCampo.Modifica)
            .ToListAsync(ct);
        return new(ruolo, righe.ToDictionary(p => $"{p.Oggetto}|{p.Chiave}", p => p.Livello, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Per le scritture di un record: messaggio di errore se il valore cambia su un campo non modificabile.</summary>
    public string? RifiutoScrittura(string oggetto, string chiave, string etichetta) => Di(oggetto, chiave) switch
    {
        LivelloCampo.Nascosto => $"Il campo «{etichetta}» non è disponibile per il tuo ruolo",
        LivelloCampo.SolaLettura => $"Il campo «{etichetta}» è in sola lettura per il tuo ruolo",
        _ => null,
    };
}
