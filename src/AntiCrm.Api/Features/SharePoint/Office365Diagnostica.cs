using System.Collections.Concurrent;
using AntiCrm.Api.Infrastructure;

namespace AntiCrm.Api.Features.SharePoint;

/// <summary>Un motivo per cui le bozze Outlook non sono utilizzabili, con il dettaglio tecnico per l'amministratore.</summary>
public sealed record MotivoOffice365(string Codice, string Messaggio, string Dettagli);

/// <summary>Registro dedicato all'integrazione Outlook / Office 365: ogni evento finisce nei Log di sistema (categoria «Office365»).</summary>
public sealed class Office365Log(RegistroLogSistema registro)
{
    public const string Categoria = "Office365";
    public const string Informazione = "Informazione";
    public const string Avviso = "Avviso";
    public const string Errore = "Errore";

    // Le diagnosi dello stato vengono richieste a ogni apertura di un contatto: si registrano solo al cambio (o dopo un'ora).
    private readonly ConcurrentDictionary<string, (string Impronta, DateTime Quando)> _ultimeDiagnosi = new();

    public async Task ScriviAsync(string livello, string evento, string messaggio, string? dettagli = null,
        string? utenteId = null, string? utenteEmail = null, HttpContext? ctx = null, CancellationToken ct = default)
    {
        try
        {
            var origine = ctx is null ? (Client: (string?)null, Catena: (string?)null) : RegistroLogSistema.Origine(ctx);
            await registro.ScriviAsync(new NuovoLogSistema(
                DateTime.UtcNow, livello, evento, Categoria, messaggio, dettagli,
                utenteId ?? ctx?.User.Id(), utenteEmail ?? ctx?.User.Identity?.Name,
                origine.Client, origine.Catena, ctx?.Request.Method, ctx?.Request.Path.Value, ctx?.TraceIdentifier), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Un guasto al registro non deve rompere il flusso Outlook.
            Console.Error.WriteLine($"Impossibile persistere l'evento {evento}: {ex.Message}");
        }
    }

    /// <summary>Registra l'esito della diagnosi di un utente solo se è cambiato rispetto all'ultima volta.</summary>
    public async Task DiagnosiAsync(string utenteId, IReadOnlyList<MotivoOffice365> motivi, HttpContext ctx, CancellationToken ct)
    {
        var impronta = string.Join("|", motivi.Select(m => m.Codice));
        var ora = DateTime.UtcNow;
        if (_ultimeDiagnosi.TryGetValue(utenteId, out var prec) && prec.Impronta == impronta && ora - prec.Quando < TimeSpan.FromHours(1))
            return;
        _ultimeDiagnosi[utenteId] = (impronta, ora);

        if (motivi.Count == 0)
            await ScriviAsync(Informazione, "office365.abilitata", "Bozze Outlook abilitate per l'utente: configurazione e account collegato sono validi",
                utenteId: utenteId, ctx: ctx, ct: ct);
        else
            await ScriviAsync(Avviso, "office365.non-abilitata",
                "Bozze Outlook non utilizzabili: " + string.Join("; ", motivi.Select(m => m.Messaggio)),
                string.Join("\n", motivi.Select(m => $"[{m.Codice}] {m.Dettagli}")), utenteId: utenteId, ctx: ctx, ct: ct);
    }
}
