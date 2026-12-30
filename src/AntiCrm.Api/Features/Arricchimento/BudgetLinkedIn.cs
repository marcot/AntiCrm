using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Enrichment.LinkedIn;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Conta le richieste fatte a LinkedIn da ogni utente. Astrazione per i test.</summary>
public interface IConsumiLinkedIn
{
    Task RegistraAsync(string utenteId, string tipo, CancellationToken ct);
}

/// <summary>Contatore su database: una riga per utente e ora UTC, incrementata a ogni richiesta di rete.</summary>
public sealed class ConsumiLinkedInDb(IServiceScopeFactory scopes) : IConsumiLinkedIn
{
    public async Task RegistraAsync(string utenteId, string tipo, CancellationToken ct)
    {
        var adesso = DateTime.UtcNow;
        var giorno = adesso.Date;
        var ora = adesso.Hour;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Due tentativi: se la riga dell'ora nasce in parallelo (due account dello stesso utente non esistono, ma una prova
        // della Diagnostica può sovrapporsi a un job), il secondo trova la riga e la incrementa.
        for (var tentativo = 0; tentativo < 2; tentativo++)
        {
            var riga = db.ConsumiLinkedIn.Where(x => x.UtenteId == utenteId && x.Giorno == giorno && x.Ora == ora);
            var aggiornate = tipo switch
            {
                TipiRichiestaLinkedIn.Ricerca => await riga.ExecuteUpdateAsync(u => u.SetProperty(x => x.Ricerche, x => x.Ricerche + 1), ct),
                TipiRichiestaLinkedIn.Profilo => await riga.ExecuteUpdateAsync(u => u.SetProperty(x => x.Profili, x => x.Profili + 1), ct),
                _ => await riga.ExecuteUpdateAsync(u => u.SetProperty(x => x.Altre, x => x.Altre + 1), ct),
            };
            if (aggiornate > 0) return;
            db.ConsumiLinkedIn.Add(new ConsumoLinkedIn
            {
                UtenteId = utenteId, Giorno = giorno, Ora = ora,
                Ricerche = tipo == TipiRichiestaLinkedIn.Ricerca ? 1 : 0,
                Profili = tipo == TipiRichiestaLinkedIn.Profilo ? 1 : 0,
                Altre = tipo is TipiRichiestaLinkedIn.Ricerca or TipiRichiestaLinkedIn.Profilo ? 0 : 1,
            });
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException) { db.ChangeTracker.Clear(); }
        }
    }
}

/// <summary>
/// Costo massimo di un elemento in richieste LinkedIn. Un tipo che lo dichiara parte solo se il costo entra nel
/// residuo del tetto orario dell'account, così il tetto non si supera mai; gli altri partono finché il tetto non è raggiunto.
/// </summary>
public interface ICostoLinkedIn
{
    int RicercheMassime { get; }
    int ProfiliMassimi { get; }
}

/// <summary>
/// Budget di un account LinkedIn: tetti giornalieri di elementi avviati, ricerche e profili letti oggi (UTC) con
/// il cookie dell'utente, e tetti orari di ricerche e profili nell'ora UTC corrente. Si controlla prima di avviare
/// un elemento; quello in corso finisce anche se supera un tetto giornaliero.
/// </summary>
public static class BudgetLinkedIn
{
    /// <param name="Item">Elementi LinkedIn avviati oggi.</param>
    /// <param name="Ricerche">Ricerche di oggi.</param>
    /// <param name="Profili">Profili letti oggi.</param>
    /// <param name="Altre">Altre richieste di oggi.</param>
    /// <param name="RicercheOra">Ricerche nell'ora UTC corrente.</param>
    /// <param name="ProfiliOra">Profili letti nell'ora UTC corrente.</param>
    /// <param name="AltreOra">Altre richieste nell'ora UTC corrente.</param>
    public sealed record Uso(int Item, int Ricerche, int Profili, int Altre, int RicercheOra = 0, int ProfiliOra = 0, int AltreOra = 0);

    public sealed record Misura(int Corrente, int Massimo);

    public sealed record ConsumoDto(string GiornoUtc, int OraUtc, int ChiamateOggi, int ChiamateOra, int AltreOggi,
        Misura ElementiOggi, Misura RicercheOggi, Misura ProfiliOggi, Misura RicercheOra, Misura ProfiliOra, string? Avviso);

    /// <summary>Inizio del motivo di pausa del tetto orario: la ripresa automatica riconosce così i job fermati dal tetto.</summary>
    public const string PrefissoMotivoOrario = "Limite orario di richieste LinkedIn raggiunto";

    /// <summary>I tipi di arricchimento che usano il cookie LinkedIn e contano negli elementi del giorno.</summary>
    public static readonly string[] TipiLinkedIn =
        ["linkedin.cerca-contatto", "linkedin.importa-profilo", "linkedin.traccia-impiego", "linkedin.verifica-impiego", "azienda.trova-linkedin",
         "azienda.trova-referenti", TrovaReferentiLeggero.TipoJob];

    public static async Task<Uso> OggiAsync(AppDbContext db, string utenteId, CancellationToken ct, DateTime? istanteUtc = null)
    {
        var adesso = istanteUtc ?? DateTime.UtcNow;
        var oggi = adesso.Date;
        var item = await db.JobItems.CountAsync(i => i.AvviatoIl >= oggi && i.Job!.UtenteId == utenteId && TipiLinkedIn.Contains(i.Job.Tipo), ct);
        var ore = await db.ConsumiLinkedIn.AsNoTracking().Where(x => x.UtenteId == utenteId && x.Giorno == oggi).ToListAsync(ct);
        var ora = ore.FirstOrDefault(x => x.Ora == adesso.Hour);
        return new Uso(item, ore.Sum(x => x.Ricerche), ore.Sum(x => x.Profili), ore.Sum(x => x.Altre),
            ora?.Ricerche ?? 0, ora?.Profili ?? 0, ora?.Altre ?? 0);
    }

    /// <summary>Vero se uno dei tetti giornalieri è raggiunto. Ricerche e profili a 0 = nessun tetto.</summary>
    public static bool Superato(Uso u, LimitiRisorse l) =>
        u.Item >= l.LinkedInGiornaliero
        || l.LinkedInRicercheGiornaliere > 0 && u.Ricerche >= l.LinkedInRicercheGiornaliere
        || l.LinkedInProfiliGiornalieri > 0 && u.Profili >= l.LinkedInProfiliGiornalieri;

    /// <summary>
    /// Vero se un elemento con questo costo sforerebbe un tetto orario (0 = nessun tetto). Senza costo dichiarato vale come
    /// una richiesta: l'elemento parte finché il tetto non è raggiunto. Un costo più alto del tetto conta quanto il tetto,
    /// così l'elemento parte almeno a ora appena cominciata invece di restare fermo per sempre.
    /// </summary>
    public static bool SuperatoOrario(Uso u, LimitiRisorse l, ICostoLinkedIn? costo = null)
    {
        static bool Sfora(int usate, int tetto, int? costo) => tetto > 0 && usate + Math.Clamp(costo ?? 1, 1, tetto) > tetto;
        return Sfora(u.RicercheOra, l.LinkedInRicercheOrarie, costo?.RicercheMassime)
            || Sfora(u.ProfiliOra, l.LinkedInProfiliOrari, costo?.ProfiliMassimi);
    }

    /// <summary>Il motivo di pausa del tetto orario: dice quando riprende (inizio dell'ora UTC successiva).</summary>
    public static string MotivoOrario(DateTime adesso)
    {
        var ripresa = adesso.Date.AddHours(adesso.Hour + 1);
        return $"{PrefissoMotivoOrario}: riprende da solo dopo le {ripresa:HH:mm} UTC, oppure alza il limite in Setup › Arricchimenti.";
    }

    /// <summary>
    /// Il motivo di pausa se l'utente ha esaurito il budget giornaliero o se un elemento con questo costo sforerebbe il tetto
    /// orario, altrimenti null. Il giornaliero prevale: riprende più tardi.
    /// </summary>
    public static string? Motivo(Uso u, LimitiRisorse l, ICostoLinkedIn? costo, DateTime adesso) =>
        Superato(u, l) ? JobWorker.MotivoLimiteGiornalieroLinkedIn
        : SuperatoOrario(u, l, costo) ? MotivoOrario(adesso)
        : null;

    /// <summary>Messaggio con consumo e limiti correnti, usato quando un job non può partire o riprendere.</summary>
    public static string? Messaggio(Uso uso, LimitiRisorse limiti, ICostoLinkedIn? costo, DateTime adesso)
    {
        var motivo = Motivo(uso, limiti, costo, adesso);
        if (motivo is null) return null;

        var totaleOggi = uso.Ricerche + uso.Profili + uso.Altre;
        if (motivo == JobWorker.MotivoLimiteGiornalieroLinkedIn)
        {
            return $"{motivo} Consumo oggi UTC: elementi avviati {Valore(uso.Item, limiti.LinkedInGiornaliero)}; " +
                $"ricerche {Valore(uso.Ricerche, limiti.LinkedInRicercheGiornaliere)}; " +
                $"profili letti {Valore(uso.Profili, limiti.LinkedInProfiliGiornalieri)}; " +
                $"chiamate di rete totali {totaleOggi}. Aumenta il limite in Setup › Arricchimenti o attendi il prossimo giorno UTC.";
        }

        var ricerchePreviste = CostoPrevisto(costo?.RicercheMassime ?? 1, limiti.LinkedInRicercheOrarie);
        var profiliPrevisti = CostoPrevisto(costo?.ProfiliMassimi ?? 1, limiti.LinkedInProfiliOrari);
        var ripresa = adesso.Date.AddHours(adesso.Hour + 1);
        return $"{PrefissoMotivoOrario}: le chiamate correnti, sommate al costo massimo previsto per questo job " +
            $"(ricerche: {ricerchePreviste}; profili: {profiliPrevisti}), supererebbero il limite configurato. " +
            $"Consumo nell'ora UTC corrente: ricerche {Valore(uso.RicercheOra, limiti.LinkedInRicercheOrarie)}; " +
            $"profili letti {Valore(uso.ProfiliOra, limiti.LinkedInProfiliOrari)}. " +
            $"Il job riprenderà automaticamente dopo le {ripresa:HH:mm} UTC o quando aumenti il limite in Setup › Arricchimenti.";
    }

    /// <summary>Riepilogo personale per la pagina Impostazioni utente › Sessione LinkedIn.</summary>
    public static ConsumoDto Riepilogo(Uso uso, LimitiRisorse limiti, DateTime adessoUtc)
    {
        var avviso = Messaggio(uso, limiti, null, adessoUtc);
        return new ConsumoDto(
            adessoUtc.ToString("yyyy-MM-dd"), adessoUtc.Hour,
            uso.Ricerche + uso.Profili + uso.Altre,
            uso.RicercheOra + uso.ProfiliOra + uso.AltreOra,
            uso.Altre,
            new Misura(uso.Item, limiti.LinkedInGiornaliero),
            new Misura(uso.Ricerche, limiti.LinkedInRicercheGiornaliere),
            new Misura(uso.Profili, limiti.LinkedInProfiliGiornalieri),
            new Misura(uso.RicercheOra, limiti.LinkedInRicercheOrarie),
            new Misura(uso.ProfiliOra, limiti.LinkedInProfiliOrari),
            avviso);
    }

    private static string Valore(int corrente, int massimo) => massimo == 0 ? $"{corrente} (nessun limite)" : $"{corrente}/{massimo}";

    private static int CostoPrevisto(int costo, int limite) => limite > 0 ? Math.Clamp(costo, 1, limite) : Math.Max(costo, 1);

    /// <summary>
    /// Il motivo di pausa del limite giornaliero se l'utente ha esaurito il budget del giorno, altrimenti null. Lo usano gli
    /// endpoint che rifiutano l'avvio di un job: il tetto orario no, perché un job si può accodare e il worker lo avvia
    /// (e lo riprende) da solo quando l'ora lo permette.
    /// </summary>
    public static async Task<string?> MotivoSuperatoAsync(AppDbContext db, string utenteId, LimitiRisorse limiti, CancellationToken ct) =>
        Superato(await OggiAsync(db, utenteId, ct), limiti) ? JobWorker.MotivoLimiteGiornalieroLinkedIn : null;
}
