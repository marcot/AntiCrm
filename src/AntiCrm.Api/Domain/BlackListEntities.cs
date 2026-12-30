using System.Security.Cryptography;
using System.Text;

namespace AntiCrm.Api.Domain;

/// <summary>Livello di una voce: la persona (chiave email) oppure l'Azienda (chiave Partita IVA, vale per tutti i suoi Contatti).</summary>
public enum LivelloBlackList { Contatto, Azienda }

public enum MotivoBlackList { OptOut, Cliente, Partner, Concorrente, Altro }

/// <summary>Discriminante tecnico delle liste: le esclusioni business non hanno scadenza automatica.</summary>
public enum TipoListaEsclusione { Business, Gdpr }

public enum OrigineBlackList { Manuale, RevocaConsenso, RichiestaInteressato, Import, CancellazioneGdpr }

/// <summary>
/// Voce della lista di esclusione dei contatti da non contattare. Per il motivo <see cref="MotivoBlackList.OptOut"/> si conserva solo
/// l'hash della chiave, mai l'email in chiaro: così l'opposizione resta anche dopo la cancellazione dei dati.
/// Le voci non si cancellano: la rimozione è logica e lascia il motivo e chi l'ha fatta.
/// </summary>
public class VoceBlackList : AuditableEntity
{
    public LivelloBlackList Livello { get; set; }
    public TipoListaEsclusione TipoLista { get; set; } = TipoListaEsclusione.Business;
    public string ValoreHash { get; set; } = "";
    /// <summary>Email o Partita IVA normalizzata in chiaro; null per <see cref="MotivoBlackList.OptOut"/>.</summary>
    public string? Valore { get; set; }
    /// <summary>Ragione sociale o nome della persona a cui si riferisce la chiave: serve a ritrovare la voce cercando per nome.</summary>
    public string? Nome { get; set; }
    public MotivoBlackList Motivo { get; set; }
    public string? Note { get; set; }
    public OrigineBlackList Origine { get; set; }
    public int? RichiestaInteressatoId { get; set; }
    public int? ContattoId { get; set; }
    public int? AziendaId { get; set; }
    public DateTime? RimossaIl { get; set; }
    public string? RimossaDa { get; set; }
    public string? MotivoRimozione { get; set; }
    /// <summary>Valorizzata solo per le vecchie righe OptOut migrate; le righe business non scadono.</summary>
    public DateTime? ScadeIl { get; set; }
}

/// <summary>
/// Proiezione operativa delle opposizioni e revoche. Non contiene mai la chiave in chiaro: il valore è un HMAC
/// con dominio diverso dalla lista business, così le due responsabilità non possono collidere.
/// </summary>
public class EsclusioneGdpr : AuditableEntity
{
    public LivelloBlackList Livello { get; set; }
    public string ValoreHash { get; set; } = "";
    public int? ContattoId { get; set; }
    public int? AziendaId { get; set; }
    public int? ConsensoId { get; set; }
    public int? FinalitaTrattamentoId { get; set; }
    public OrigineBlackList Origine { get; set; }
    public int? RichiestaInteressatoId { get; set; }
    public DateTime GenerataIl { get; set; }
    public DateTime ScadeIl { get; set; }
    public DateTime? RimossaIl { get; set; }
    public string? RimossaDa { get; set; }
    public string? MotivoRimozione { get; set; }
}

/// <summary>
/// Chiavi della lista di esclusione: normalizzazione e HMAC-SHA256 con un segreto applicativo, separato per livello.
/// L'istanza contiene il segreto della singola applicazione: non deve essere statico, perché i test e gli host
/// affiancati possono avere database e chiavi diversi nello stesso processo.
/// </summary>
public sealed class ChiaveBlackList
{
    private readonly byte[] _segreto;

    /// <summary>Carica il segreto da ANTICRM_BLACKLIST_KEY oppure da un file locale generato al primo avvio.</summary>
    public ChiaveBlackList(string? segretoBase64, string cartellaChiavi)
    {
        if (!string.IsNullOrWhiteSpace(segretoBase64))
        {
            _segreto = Convert.FromBase64String(segretoBase64);
        }
        else
        {
            Directory.CreateDirectory(cartellaChiavi);
            var file = Path.Combine(cartellaChiavi, "blacklist.key");
            if (!File.Exists(file)) File.WriteAllBytes(file, RandomNumberGenerator.GetBytes(32));
            _segreto = File.ReadAllBytes(file);
        }
        if (_segreto.Length < 32) throw new InvalidOperationException("Il segreto della lista di esclusione deve avere almeno 32 byte");
    }

    public static string? Normalizza(LivelloBlackList livello, string? valore) =>
        livello == LivelloBlackList.Contatto ? KeyNormalizer.Email(valore) : KeyNormalizer.PartitaIva(valore);

    public string Hash(LivelloBlackList livello, string chiaveNormalizzata) =>
        Convert.ToHexString(HMACSHA256.HashData(_segreto, Encoding.UTF8.GetBytes($"blacklist:{livello}:{chiaveNormalizzata}")));

    /// <summary>HMAC della proiezione GDPR, volutamente incompatibile con l'hash business.</summary>
    public string HashGdpr(LivelloBlackList livello, string chiaveNormalizzata) =>
        Convert.ToHexString(HMACSHA256.HashData(_segreto, Encoding.UTF8.GetBytes($"gdpr:{livello}:{chiaveNormalizzata}")));
}
