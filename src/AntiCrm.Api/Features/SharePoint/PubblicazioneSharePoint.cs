using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.SharePoint;

public sealed record EsitoPubblicazione(bool Eseguita, bool Riuscita, string? Messaggio);

/// <summary>
/// Pubblica il foglio su SharePoint e tiene lo stato. Silenziosa quando funziona; ogni anomalia finisce nel Log di
/// sistema (categoria «SharePoint»), nei banner per Admin e utenti e, per gli Admin, in una email.
/// </summary>
public sealed class PubblicazioneSharePoint(IServiceScopeFactory scopes, ILogger<PubblicazioneSharePoint> logger)
{
    public const string Categoria = "SharePoint";
    public static readonly TimeSpan[] Attese = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(16)];
    public static readonly TimeSpan AttesaDopoErrore = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan AttesaModifiche = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan RipetizioneLog = TimeSpan.FromHours(6);
    public static readonly TimeSpan PromemoriaEmail = TimeSpan.FromHours(24);
    public const int GiorniAvvisoSegreto = 30;

    /// <summary>L'orologio: i test lo spostano.</summary>
    public Func<DateTime> Adesso { get; set; } = () => DateTime.UtcNow;

    private readonly SemaphoreSlim _uno = new(1, 1);

    public static TimeSpan SogliaRitardo(ConfigSharePoint cfg) => TimeSpan.FromMinutes(2 * cfg.FrequenzaMinuti + 10);

    /// <summary>Vero se la pubblicazione è attiva, senza anomalie dichiarate, ma nessun controllo riuscito da troppo tempo.</summary>
    public static bool InRitardo(ConfigSharePoint cfg, StatoSharePoint s, DateTime ora) =>
        cfg.Attiva && cfg.Destinazione && s.Stato == StatoPubblicazione.Ok &&
        (s.UltimoControllo ?? s.UltimoSuccesso) is { } ultimo && ora - ultimo > SogliaRitardo(cfg);

    /// <summary>Cosa vedono tutti gli utenti: c'è un'anomalia e da quando, senza dettagli tecnici.</summary>
    public static (bool Anomalia, DateTime? Dal) AnomaliaPubblica(ConfigSharePoint cfg, StatoSharePoint s, DateTime ora)
    {
        if (!cfg.Attiva || !cfg.Destinazione) return (false, null);
        if (s.Stato is StatoPubblicazione.Errore or StatoPubblicazione.DaRicollegare) return (true, s.AnomaliaDal ?? s.UltimoTentativo);
        if (InRitardo(cfg, s, ora)) return (true, s.UltimoControllo ?? s.UltimoSuccesso);
        return (false, null);
    }

    // ---- Impronta dei dati

    public static async Task<(string Impronta, DateTime? UltimaModifica)> ImprontaAsync(AppDbContext db, ConfigSharePoint cfg, CancellationToken ct)
    {
        var a = await db.Aziende.AsNoTracking().GroupBy(_ => 1).Select(g => new { N = g.Count(), M = g.Max(x => (DateTime?)x.UpdatedAt) }).FirstOrDefaultAsync(ct);
        var c = await db.Contatti.AsNoTracking().GroupBy(_ => 1).Select(g => new { N = g.Count(), M = g.Max(x => (DateTime?)x.UpdatedAt) }).FirstOrDefaultAsync(ct);
        var campi = await db.CampiCustom.AsNoTracking().Where(x => x.Attivo && x.Entita == EntitaTipo.Azienda).OrderBy(x => x.Id)
            .Select(x => x.Chiave + ":" + x.Etichetta + ":" + x.Ordine).ToListAsync(ct);
        var qualifiche = await db.Qualifiche.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Nome).ToListAsync(ct);
        var testo = $"{a?.N}|{a?.M:O}|{c?.N}|{c?.M:O}|{string.Join(',', campi)}|{string.Join(',', qualifiche)}|{string.Join(',', cfg.ColonneEscluse.Order())}";
        var ultima = new[] { a?.M, c?.M }.Where(x => x is not null).DefaultIfEmpty().Max();
        return (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo)))[..24], ultima);
    }

    // ---- Controllo periodico (chiamato dal lavoro in background)

    public async Task ControllaAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<SharePointStore>();
        var cfg = await store.ConfigAsync(ct);
        if (!cfg.Attiva || !cfg.AppConfigurata || !cfg.Destinazione) return;
        var s = await store.StatoAsync(ct);
        var ora = Adesso();

        var cambiato = await ControllaSegretoAsync(scope.ServiceProvider, cfg, s, ora, ct);
        if (s.Stato == StatoPubblicazione.Ok && InRitardo(cfg, s, ora) && !s.InRitardoSegnalato)
        {
            cambiato = true;
            s.InRitardoSegnalato = true;
            await ScriviLogAsync(scope.ServiceProvider, "Avviso", "sharepoint.in_ritardo",
                $"Il foglio SharePoint non è stato controllato da più di {(int)SogliaRitardo(cfg).TotalMinutes} minuti (ultimo controllo: {s.UltimoControllo:O}): il lavoro di pubblicazione era fermo");
        }

        if (s.Stato is StatoPubblicazione.Avviso or StatoPubblicazione.Errore)
        {
            if (s.ProssimoTentativo is { } quando && ora >= quando) await PubblicaAsync(manuale: false, ct);
            else if (cambiato) await store.SalvaStatoAsync(s, ct);
            return;
        }
        if (s.Stato == StatoPubblicazione.DaRicollegare)
        {
            if (cambiato) await store.SalvaStatoAsync(s, ct);
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (impronta, ultimaModifica) = await ImprontaAsync(db, cfg, ct);
        if (s.Stato == StatoPubblicazione.NonConfigurata || s.Impronta is null)
        {
            // Prima pubblicazione dopo la configurazione.
            await PubblicaAsync(manuale: false, ct);
            return;
        }
        if (impronta == s.Impronta)
        {
            // Si aggiorna il controllo al massimo ogni 5 minuti per non scrivere sul database a ogni giro.
            if (cambiato || s.InRitardoSegnalato || s.UltimoControllo is null || ora - s.UltimoControllo >= TimeSpan.FromMinutes(5))
            {
                s.UltimoControllo = ora;
                s.InRitardoSegnalato = false;
                await store.SalvaStatoAsync(s, ct);
            }
            return;
        }
        if (cambiato) await store.SalvaStatoAsync(s, ct);
        // I dati sono cambiati: si aspetta che le modifiche si fermino e che sia passata la frequenza dall'ultimo tentativo.
        var quieti = ultimaModifica is null || ora - DateTime.SpecifyKind(ultimaModifica.Value, DateTimeKind.Utc) >= AttesaModifiche;
        var passato = s.UltimoTentativo is null || ora - s.UltimoTentativo.Value >= TimeSpan.FromMinutes(cfg.FrequenzaMinuti);
        if (quieti && passato) await PubblicaAsync(manuale: false, ct);
    }

    private async Task<bool> ControllaSegretoAsync(IServiceProvider sp, ConfigSharePoint cfg, StatoSharePoint s, DateTime ora, CancellationToken ct)
    {
        if (cfg.SegretoScade is not { } scade) return false;
        var giorni = (scade - ora).TotalDays;
        if (giorni > GiorniAvvisoSegreto) return false;
        if (s.SegretoAvvisoIl is { } ultimo && ora - ultimo < TimeSpan.FromDays(7)) return false;
        s.SegretoAvvisoIl = ora;
        var testo = giorni < 0 ? $"Il segreto dell'app Microsoft è scaduto il {scade:dd/MM/yyyy}: la pubblicazione su SharePoint non funzionerà finché non ne viene inserito uno nuovo"
            : $"Il segreto dell'app Microsoft scade il {scade:dd/MM/yyyy} (tra {Math.Max(0, (int)Math.Ceiling(giorni))} giorni): chiedi all'IT di crearne uno nuovo";
        await ScriviLogAsync(sp, giorni < 0 ? "Errore" : "Avviso", "sharepoint.segreto_in_scadenza", testo);
        await InviaAdminAsync(sp, "AntiCRM — il segreto dell'app SharePoint sta per scadere", testo + ". Aggiornalo in Impostazioni › SharePoint.");
        return true;
    }

    // ---- Pubblicazione

    public async Task<EsitoPubblicazione> PubblicaAsync(bool manuale, CancellationToken ct)
    {
        // Una pubblicazione alla volta e niente coda: chi preme «Pubblica ora» più volte non accumula lavoro.
        if (!await _uno.WaitAsync(0, ct)) return new(false, false, "Una pubblicazione è già in corso");
        try { return await PubblicaInternaAsync(manuale, ct); }
        finally { _uno.Release(); }
    }

    private async Task<EsitoPubblicazione> PubblicaInternaAsync(bool manuale, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var store = sp.GetRequiredService<SharePointStore>();
        var cfg = await store.ConfigAsync(ct);
        var s = await store.StatoAsync(ct);
        if (!cfg.AppConfigurata || !cfg.Destinazione) return new(false, false, "La pubblicazione non è ancora configurata");
        var ora = Adesso();
        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        s.UltimoTentativo = ora;
        var statoPrima = s.Stato;
        try
        {
            var graph = sp.GetRequiredService<GraphClient>();
            var db = sp.GetRequiredService<AppDbContext>();
            var (impronta, _) = await ImprontaAsync(db, cfg, ct);

            var meta = await ConTokenAsync(sp, store, cfg, t => graph.ElementoAsync(t, cfg.DriveId!, cfg.FileId!, ct), ct);
            if (s.ETag is not null && meta.ETag != s.ETag)
            {
                // Qualcuno ha cambiato il file fuori da AntiCRM: si sovrascrive (è una vista), ma prima si controlla che sia ancora il nostro formato.
                List<string> problemi = [];
                if (meta.Dimensione > GraphClient.LimiteDownload) problemi.Add($"pesa {meta.Dimensione / 1048576} MB, molto più del nostro foglio");
                else
                {
                    try
                    {
                        var attuale = await ConTokenAsync(sp, store, cfg, t => graph.ScaricaAsync(t, cfg.DriveId!, cfg.FileId!, ct), ct);
                        problemi = [.. FoglioAziende.Valida(attuale).Problemi];
                    }
                    catch (GraphException ex) when (ex.Stato == 413) { problemi.Add("pesa molto più del nostro foglio"); }
                }
                if (problemi.Count > 0)
                    return await FallitaAsync(sp, store, cfg, s, statoPrima, "sharepoint.file_non_valido", "Errore",
                        $"Il file «{meta.Nome}» su SharePoint non ha più il formato previsto ({string.Join("; ", problemi)}): non lo sovrascrivo",
                        "Il file di destinazione non è più nel formato previsto", "Scegli un altro file", null, definitivo: true, ora, manuale);
                await ScriviLogAsync(sp, "Avviso", "sharepoint.modifica_esterna",
                    $"Il file «{meta.Nome}» è stato modificato fuori da AntiCRM (da {meta.ModificatoDa ?? "utente sconosciuto"}): le modifiche vengono sovrascritte");
            }

            var foglio = await FoglioAziende.GeneraAsync(db, sp.GetRequiredService<ChiaveBlackList>(),
                sp.GetRequiredService<QueryService>(), cfg.ColonneEscluse, ora, null, ct);
            var nuovo = await ConTokenAsync(sp, store, cfg, t => graph.SostituisciAsync(t, cfg.DriveId!, cfg.FileId!, foglio.Contenuto, ct), ct);

            cronometro.Stop();
            s.Stato = StatoPubblicazione.Ok;
            s.UltimoSuccesso = s.UltimoControllo = ora;
            s.Impronta = impronta;
            s.ETag = nuovo.ETag;
            s.Righe = foglio.Righe;
            s.DurataMs = cronometro.ElapsedMilliseconds;
            s.Tentativi = 0;
            s.ProssimoTentativo = null;
            s.Motivo = s.Azione = null;
            s.InRitardoSegnalato = false;
            var ripristino = statoPrima is StatoPubblicazione.Errore or StatoPubblicazione.DaRicollegare or StatoPubblicazione.Avviso && s.AnomaliaDal is not null;
            var avevaEmail = s.EmailAdminIl is not null;
            s.AnomaliaDal = null;
            s.UltimoEvento = null; s.UltimoEventoIl = null; s.Ripetizioni = 0;
            s.EmailAdminIl = s.EmailPromemoriaIl = null;
            await store.SalvaStatoAsync(s, ct);
            if (ripristino)
            {
                await ScriviLogAsync(sp, "Informazione", "sharepoint.pubblicazione_ripristinata",
                    $"Pubblicazione su SharePoint ripristinata: {foglio.Righe} aziende in {cronometro.ElapsedMilliseconds} ms");
                if (avevaEmail) await InviaAdminAsync(sp, "AntiCRM — pubblicazione SharePoint ripristinata", "Il foglio su SharePoint è di nuovo aggiornato.");
            }
            else if (manuale)
                await ScriviLogAsync(sp, "Informazione", "sharepoint.pubblicazione_manuale",
                    $"Pubblicazione manuale su SharePoint riuscita: {foglio.Righe} aziende, {foglio.Contenuto.Length / 1024} KB, {cronometro.ElapsedMilliseconds} ms");
            return new(true, true, null);
        }
        catch (TokenException ex)
        {
            if (ex.Transitorio)
                return await FallitaAsync(sp, store, cfg, s, statoPrima, "sharepoint.pubblicazione_ritentata", "Avviso",
                    $"Microsoft non è raggiungibile per il rinnovo dell'accesso ({ex.Codice})", "Microsoft non è raggiungibile", null, null, definitivo: false, ora, manuale);
            var segreto = ex.Codice is "invalid_client" or "unauthorized_client";
            return await DaRicollegareAsync(sp, store, cfg, s, statoPrima, segreto
                    ? $"Il segreto dell'app Microsoft non è valido o è scaduto ({ex.Codice})"
                    : $"Il rinnovo dell'accesso Microsoft è stato rifiutato ({ex.Codice}: {ex.Message})",
                segreto ? "Il segreto dell'app Microsoft non è valido o è scaduto" : "L'accesso Microsoft non è più valido",
                segreto ? "Inserisci un nuovo segreto" : "Ricollega l'account", ora, manuale);
        }
        catch (GraphException ex)
        {
            if (ex.NonAutorizzato)
                return await DaRicollegareAsync(sp, store, cfg, s, statoPrima, $"Microsoft Graph rifiuta l'accesso ({ex.Dettagli})",
                    "L'accesso Microsoft non è più valido", "Ricollega l'account", ora, manuale);
            if (ex.Transitoria)
                return await FallitaAsync(sp, store, cfg, s, statoPrima, "sharepoint.pubblicazione_ritentata", "Avviso",
                    $"Pubblicazione non riuscita, si ritenta ({ex.Message})", "SharePoint non ha accettato l'aggiornamento", null, ex.Dettagli, definitivo: false, ora, manuale, ex.RiprovaDopo);
            var motivo = ex.NonTrovato ? "Il file di destinazione non esiste più o non è accessibile"
                : ex.Vietato ? "L'account collegato non ha il permesso di modificare il file"
                : "SharePoint ha rifiutato la pubblicazione";
            return await FallitaAsync(sp, store, cfg, s, statoPrima, "sharepoint.pubblicazione_fallita", "Errore", $"{motivo} ({ex.Message})", motivo,
                ex.NonTrovato ? "Scegli di nuovo il file" : ex.Vietato ? "Controlla i permessi sulla libreria" : null, ex.Dettagli, definitivo: false, ora, manuale, forzaErrore: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Pubblicazione SharePoint non riuscita per un errore imprevisto");
            return await FallitaAsync(sp, store, cfg, s, statoPrima, "sharepoint.pubblicazione_fallita", "Errore",
                $"Errore imprevisto nella pubblicazione ({ex.GetType().Name}: {ex.Message})", "Errore imprevisto nella pubblicazione", null, null, definitivo: false, ora, manuale, forzaErrore: true);
        }
    }

    private async Task<EsitoPubblicazione> DaRicollegareAsync(IServiceProvider sp, SharePointStore store, ConfigSharePoint cfg, StatoSharePoint s,
        StatoPubblicazione prima, string testoLog, string motivo, string azione, DateTime ora, bool manuale)
    {
        s.Stato = StatoPubblicazione.DaRicollegare;
        s.Motivo = motivo; s.Azione = azione;
        s.ProssimoTentativo = null;
        s.AnomaliaDal ??= ora;
        await LogDedupAsync(sp, s, "sharepoint.da_ricollegare", "Errore", testoLog, null, ora);
        await NotificaTransizioneAsync(sp, s, prima, ora);
        await store.SalvaStatoAsync(s, CancellationToken.None);
        return new(true, false, motivo);
    }

    private async Task<EsitoPubblicazione> FallitaAsync(IServiceProvider sp, SharePointStore store, ConfigSharePoint cfg, StatoSharePoint s,
        StatoPubblicazione prima, string evento, string livello, string testoLog, string motivo, string? azione, string? dettagli,
        bool definitivo, DateTime ora, bool manuale, TimeSpan? riprovaDopo = null, bool forzaErrore = false)
    {
        s.Motivo = motivo; s.Azione = azione;
        s.AnomaliaDal ??= ora;
        if (definitivo)
        {
            // Nessun ritentativo automatico: serve un intervento (es. file sostituito da un altro formato).
            s.Stato = StatoPubblicazione.Errore;
            s.ProssimoTentativo = null;
        }
        else
        {
            s.Tentativi++;
            if (forzaErrore || s.Tentativi >= Attese.Length)
            {
                s.Stato = StatoPubblicazione.Errore;
                s.ProssimoTentativo = ora + AttesaDopoErrore;
                evento = "sharepoint.pubblicazione_fallita"; livello = "Errore";
                testoLog = $"{testoLog} — dopo {s.Tentativi} tentativi";
            }
            else
            {
                s.Stato = StatoPubblicazione.Avviso;
                var attesa = Attese[Math.Min(s.Tentativi - 1, Attese.Length - 1)];
                if (riprovaDopo is { } r && r > attesa) attesa = r;
                s.ProssimoTentativo = ora + attesa;
            }
        }
        await LogDedupAsync(sp, s, evento, livello, testoLog, dettagli, ora);
        await NotificaTransizioneAsync(sp, s, prima, ora);
        await store.SalvaStatoAsync(s, CancellationToken.None);
        return new(true, false, motivo);
    }

    // ---- Accesso Microsoft

    /// <summary>Esegue una chiamata con un token valido; se Graph risponde 401 prova una volta a rinnovarlo.</summary>
    public async Task<T> ConTokenAsync<T>(IServiceProvider sp, SharePointStore store, ConfigSharePoint cfg, Func<string, Task<T>> chiamata, CancellationToken ct)
    {
        var token = await TokenValidoAsync(sp, store, cfg, forza: false, ct);
        try { return await chiamata(token); }
        catch (GraphException ex) when (ex.NonAutorizzato)
        {
            return await chiamata(await TokenValidoAsync(sp, store, cfg, forza: true, ct));
        }
    }

    public async Task<string> TokenValidoAsync(IServiceProvider sp, SharePointStore store, ConfigSharePoint cfg, bool forza, CancellationToken ct)
    {
        var t = await store.TokenAsync(ct) ?? throw new TokenException("account_assente", "Nessun account Microsoft collegato", transitorio: false);
        if (!forza && t.ScadeIl > Adesso().AddMinutes(2)) return t.AccessToken;
        var segreto = await store.SegretoAsync(ct) ?? throw new TokenException("invalid_client", "Segreto dell'app non impostato", transitorio: false);
        var r = await sp.GetRequiredService<GraphClient>().RinnovaAsync(cfg.TenantId!, cfg.ClientId!, segreto, t.RefreshToken, ct);
        t.AccessToken = r.AccessToken;
        if (!string.IsNullOrEmpty(r.RefreshToken)) t.RefreshToken = r.RefreshToken;
        t.ScadeIl = Adesso().AddSeconds(r.ScadeTraSecondi);
        await store.SalvaTokenAsync(t, ct);
        return t.AccessToken;
    }

    // ---- Log di sistema, anti-rumore e notifiche

    private async Task LogDedupAsync(IServiceProvider sp, StatoSharePoint s, string evento, string livello, string messaggio, string? dettagli, DateTime ora)
    {
        if (s.UltimoEvento == evento && s.UltimoEventoIl is { } ultimo && ora - ultimo < RipetizioneLog)
        {
            s.Ripetizioni++;
            return;
        }
        var testo = s.UltimoEvento == evento && s.Ripetizioni > 0 ? $"{messaggio} (altri {s.Ripetizioni} tentativi dall'ultima segnalazione)" : messaggio;
        s.UltimoEvento = evento; s.UltimoEventoIl = ora; s.Ripetizioni = 0;
        await ScriviLogAsync(sp, livello, evento, testo, $"tentativo {Math.Max(s.Tentativi, 1)}" + (dettagli is null ? "" : $"; {dettagli}"));
    }

    private async Task ScriviLogAsync(IServiceProvider sp, string livello, string evento, string messaggio, string? dettagli = null)
    {
        try
        {
            await sp.GetRequiredService<RegistroLogSistema>().ScriviAsync(
                new NuovoLogSistema(Adesso(), livello, evento, Categoria, messaggio, dettagli, TraceId: "sharepoint"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Un guasto del registro non deve fermare la pubblicazione.
            logger.LogWarning("Impossibile scrivere l'evento {Evento} nel log di sistema: {Errore}", evento, ex.Message);
        }
    }

    private async Task NotificaTransizioneAsync(IServiceProvider sp, StatoSharePoint s, StatoPubblicazione prima, DateTime ora)
    {
        if (s.Stato is not (StatoPubblicazione.Errore or StatoPubblicazione.DaRicollegare)) return;
        var eraGrave = prima is StatoPubblicazione.Errore or StatoPubblicazione.DaRicollegare;
        if (!eraGrave && s.EmailAdminIl is null)
        {
            s.EmailAdminIl = ora;
            await InviaAdminAsync(sp, "AntiCRM — la pubblicazione su SharePoint si è fermata",
                $"{s.Motivo}. {(s.Azione is null ? "" : s.Azione + " in Impostazioni › SharePoint. ")}I dati in AntiCRM sono corretti, ma il foglio condiviso non è aggiornato.");
        }
        else if (s.EmailAdminIl is { } primaEmail && ora - (s.EmailPromemoriaIl ?? primaEmail) >= PromemoriaEmail)
        {
            s.EmailPromemoriaIl = ora;
            await InviaAdminAsync(sp, "AntiCRM — promemoria: pubblicazione SharePoint ancora ferma",
                $"{s.Motivo} (dal {s.AnomaliaDal:dd/MM/yyyy HH:mm} UTC). {(s.Azione is null ? "" : s.Azione + " in Impostazioni › SharePoint.")}");
        }
    }

    /// <summary>Una email a ogni amministratore. Un errore di invio non interrompe nulla.</summary>
    private async Task InviaAdminAsync(IServiceProvider sp, string oggetto, string testo)
    {
        try
        {
            var users = sp.GetRequiredService<UserManager<AppUser>>();
            var mail = sp.GetRequiredService<IMailSender>();
            var html = $"<p>{System.Net.WebUtility.HtmlEncode(testo)}</p>";
            foreach (var admin in await users.GetUsersInRoleAsync(Ruoli.Admin))
                if (!string.IsNullOrWhiteSpace(admin.Email))
                    await mail.SendAsync(new MailMessage(admin.Email, oggetto, html, testo));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Impossibile avvisare gli amministratori per email: {Errore}", ex.Message);
        }
    }
}

/// <summary>Controlla ogni 30 secondi se serve pubblicare il foglio; senza configurazione non fa nulla.</summary>
public sealed class PubblicatoreSharePoint(PubblicazioneSharePoint pubblicazione, AppSettings settings, ILogger<PubblicatoreSharePoint> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.WorkerEnabled) return;
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try { await pubblicazione.ControllaAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Controllo della pubblicazione SharePoint non riuscito");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
