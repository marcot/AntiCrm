using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Admin;

public sealed record QualificaRequest(string Nome, string Colore, int Ordine, bool Attiva);
public sealed record TipoChiaveRequest(string Codice, string Nome, Normalizzazione Normalizzazione);
public sealed record CampoCustomRequest(EntitaTipo Entita, string Name, string Etichetta, TipoCampo Tipo, string[]? Opzioni,
    int Ordine, bool VisibileInLista, bool Attivo, string? Default = null, string? CodiceValuta = null, int? Scala = null,
    string? FormatoAutoNumero = null, string? Colore = null);
public sealed record DefaultCampoRequest(string? Valore);

public static class AdminEndpoints
{
    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        var admin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));

        // Impostazioni dell'applicazione (Setup › Impostazioni: Modello AI, Ricerca web, Email): modello linguistico, ricerca web, email.
        admin.MapGet("/impostazioni", async (ImpostazioniApplicazione imp, CancellationToken ct) => Results.Ok(await imp.LeggiAsync(ct)));
        admin.MapPut("/impostazioni", async (SalvaImpostazioniApplicazione r, ImpostazioniApplicazione imp, ModelloLlmFornitore fornitore, CancellationToken ct) =>
        {
            await imp.SalvaAsync(r, ct);
            await fornitore.RinnovaAsync(ct);
            return Results.NoContent();
        });

        // Letture per tutti gli utenti (servono a form e filtri)
        api.MapGet("/qualifiche", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Qualifiche.OrderBy(q => q.Ordine).ToListAsync(ct)));
        api.MapGet("/tipi-chiave", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.TipiChiaveEsterna.OrderBy(q => q.Codice).ToListAsync(ct)));
        api.MapGet("/campi-custom", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok((await db.CampiCustom.OrderBy(q => q.Entita).ThenBy(q => q.Ordine).ToListAsync(ct)).Select(CampoDto)));
        api.MapGet("/default-campi", async (EntitaTipo entita, AppDbContext db, CancellationToken ct) =>
        {
            var defaults = await db.DefaultCampi.AsNoTracking().Where(x => x.Entita == entita)
                .ToDictionaryAsync(x => x.Chiave, x => x.Valore, StringComparer.OrdinalIgnoreCase, ct);
            if (entita == EntitaTipo.Azienda) defaults.TryAdd("nazione", "Italia");
            var qualifiche = entita == EntitaTipo.Azienda ? await db.Qualifiche.Where(x => x.Attiva).Select(x => x.Nome).ToArrayAsync(ct) : null;
            return Results.Ok(CampiCore.Per(entita).Select(x => new { Name = x.Key, Tipo = x.Value.ToString(), Opzioni = x.Key == "qualifica" ? qualifiche : CampiCore.Opzioni(x.Key), Default = defaults.GetValueOrDefault(x.Key) }));
        });

        // Qualifiche
        admin.MapPost("/qualifiche", async (QualificaRequest r, AppDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome è obbligatorio");
            var q = new Qualifica { Nome = r.Nome.Trim(), Colore = r.Colore, Ordine = r.Ordine, Attiva = r.Attiva };
            db.Qualifiche.Add(q);
            await db.SaveChangesAsync(ct);
            return Results.Ok(q);
        });
        admin.MapPut("/qualifiche/{id:int}", async (int id, QualificaRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var q = await db.Qualifiche.FindAsync([id], ct);
            if (q is null) return Errore.NotFound();
            if (string.IsNullOrWhiteSpace(r.Nome)) return Errore.Bad("Il nome è obbligatorio");
            if (q.Nome == Qualifica.DaValutare && r.Nome.Trim() != q.Nome) return Errore.Bad("La qualifica predefinita non si può rinominare");
            (q.Nome, q.Colore, q.Ordine, q.Attiva) = (r.Nome.Trim(), r.Colore, r.Ordine, r.Attiva);
            await db.SaveChangesAsync(ct);
            return Results.Ok(q);
        });
        admin.MapDelete("/qualifiche/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var q = await db.Qualifiche.FindAsync([id], ct);
            if (q is null) return Errore.NotFound();
            if (await db.Aziende.AnyAsync(a => a.QualificaId == id, ct)) return Errore.Conflict("Qualifica in uso: disattivala invece di eliminarla");
            db.Qualifiche.Remove(q);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // Tipi chiave esterna
        admin.MapPost("/tipi-chiave", async (TipoChiaveRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var codice = r.Codice?.Trim().ToLowerInvariant() ?? "";
            if (!CatalogoBuilder.ChiaveSicura().IsMatch(codice)) return Errore.Bad("Codice non valido: usa lettere minuscole, cifre e _");
            var t = new TipoChiaveEsterna { Codice = codice, Nome = r.Nome.Trim(), Normalizzazione = r.Normalizzazione };
            db.TipiChiaveEsterna.Add(t);
            await db.SaveChangesAsync(ct);
            return Results.Ok(t);
        });
        admin.MapPut("/tipi-chiave/{id:int}", async (int id, TipoChiaveRequest r, AppDbContext db, CancellationToken ct) =>
        {
            var t = await db.TipiChiaveEsterna.FindAsync([id], ct);
            if (t is null) return Errore.NotFound();
            if (t.Normalizzazione != r.Normalizzazione && await db.ChiaviEsterne.AnyAsync(k => k.TipoId == id, ct))
                return Errore.Conflict("Non si può cambiare la normalizzazione di un tipo già in uso");
            t.Nome = r.Nome.Trim();
            t.Normalizzazione = r.Normalizzazione;
            await db.SaveChangesAsync(ct);
            return Results.Ok(t);
        });
        admin.MapDelete("/tipi-chiave/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var t = await db.TipiChiaveEsterna.FindAsync([id], ct);
            if (t is null) return Errore.NotFound();
            if (await db.ChiaviEsterne.AnyAsync(k => k.TipoId == id, ct)) return Errore.Conflict("Tipo in uso da alcune Aziende");
            db.TipiChiaveEsterna.Remove(t);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // Default dei campi core
        admin.MapPut("/default-campi/{entita}/{chiave}", async (EntitaTipo entita, string chiave, DefaultCampoRequest r, AppDbContext db, CancellationToken ct) =>
        {
            chiave = chiave.Trim();
            if (!CampiCore.Per(entita).TryGetValue(chiave, out var tipo)) return Errore.Bad("Campo core sconosciuto o non valorizzabile");
            var valore = r.Valore is null ? null : ValoriCampo.Default(tipo, r.Valore,
                tipo == TipoCampo.Lista
                    ? chiave.Equals("qualifica", StringComparison.OrdinalIgnoreCase)
                        ? await db.Qualifiche.Where(x => x.Attiva).Select(x => x.Nome).ToArrayAsync(ct)
                        : CampiCore.Opzioni(chiave)
                    : null);
            if (r.Valore is not null && valore is null) return Errore.Bad("Valore di default non valido per il tipo del campo");
            var d = await db.DefaultCampi.FirstOrDefaultAsync(x => x.Entita == entita && x.Chiave == chiave, ct);
            if (valore is null)
            {
                if (d is not null) db.DefaultCampi.Remove(d);
            }
            else if (d is null) db.DefaultCampi.Add(new DefaultCampo { Entita = entita, Chiave = chiave, Valore = valore });
            else d.Valore = valore;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { Name = chiave, Tipo = tipo.ToString(), Default = valore });
        });

        // Campi custom
        admin.MapPost("/campi-custom", async (CampoCustomRequest r, AppDbContext db, CancellationToken ct) =>
        {
            if (!EntitaTipoSupporto.Supportata(r.Entita)) return Errore.Bad($"I campi custom di «{r.Entita}» non sono ancora disponibili");
            var chiave = r.Name?.Trim().ToLowerInvariant() ?? "";
            if (!CatalogoBuilder.ChiaveSicura().IsMatch(chiave)) return Errore.Bad("Developer Name non valido: usa lettere minuscole, cifre e _");
            if (r.Tipo is TipoCampo.Lista or TipoCampo.ListaMultipla && (r.Opzioni is null || r.Opzioni.Length == 0)) return Errore.Bad("Un campo lista richiede le opzioni");
            if (ValidazioneMetadati(r) is { } metadataError) return Errore.Bad(metadataError);
            var opzioni = r.Opzioni?.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var valoreDefault = r.Default is null ? null : ValoriCampo.Default(r.Tipo, r.Default, opzioni);
            if (r.Default is not null && valoreDefault is null)
                return Errore.Bad("Valore di default non valido per il tipo del campo");
            var c = new CampoCustom
            {
                Entita = r.Entita, Chiave = chiave, Etichetta = r.Etichetta.Trim(), Tipo = r.Tipo,
                Opzioni = opzioni is null ? null : JsonSerializer.Serialize(opzioni), Default = valoreDefault,
                CodiceValuta = NormalizzaValuta(r.CodiceValuta), Scala = r.Scala, FormatoAutoNumero = r.FormatoAutoNumero?.Trim(),
                ProssimoAutoNumero = r.Tipo == TipoCampo.AutoNumero ? 1 : null, Colore = ColoriEvidenza.Normalizza(r.Colore),
                Ordine = r.Ordine, VisibileInLista = r.VisibileInLista, Attivo = r.Attivo,
            };
            db.CampiCustom.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Ok(CampoDto(c));
        });
        admin.MapPut("/campi-custom/{id:int}", async (int id, CampoCustomRequest r, bool? conferma, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.CampiCustom.FindAsync([id], ct);
            if (c is null) return Errore.NotFound();
            if (c.Attivo && !r.Attivo && Dipendenze.Blocco(
                    await Dipendenze.DiCampoAsync(db, Dipendenze.Proprietario.Di(c.Entita, null), c.Chiave, null, ct), conferma == true) is { } usato)
                return usato;
            if (c.Tipo != r.Tipo && await InUsoAsync(db, c, ct)) return Errore.Conflict("Non si può cambiare il tipo di un campo già valorizzato");
            if (c.Tipo is TipoCampo.Lista or TipoCampo.ListaMultipla && await OpzioniRimosseInUsoAsync(db, c, r.Opzioni, ct) is { } bloccate) return Errore.Conflict(bloccate);
            var opzioni = r.Opzioni?.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            // Campo di sistema: si può cambiare etichetta, visibilità, ordine e default, ma non tipo, dimensione né opzioni.
            if (CampiSistema.Protetto(c.Entita, c.Chiave)
                && (r.Tipo != c.Tipo || r.Scala != c.Scala || (opzioni is null ? null : JsonSerializer.Serialize(opzioni)) != c.Opzioni))
                return Errore.Conflict(CampiSistema.MessaggioTipoProtetto);
            var valoreDefault = r.Default is null ? null : ValoriCampo.Default(r.Tipo, r.Default, opzioni);
            if (r.Default is not null && valoreDefault is null)
                return Errore.Bad("Valore di default non valido per il tipo del campo");
            if (r.Tipo is TipoCampo.Lista or TipoCampo.ListaMultipla && (r.Opzioni is null || r.Opzioni.Length == 0)) return Errore.Bad("Un campo lista richiede le opzioni");
            if (ValidazioneMetadati(r) is { } metadataError) return Errore.Bad(metadataError);
            c.Etichetta = r.Etichetta.Trim();
            c.Tipo = r.Tipo;
            c.Opzioni = opzioni is null ? null : JsonSerializer.Serialize(opzioni);
            c.Default = valoreDefault;
            c.CodiceValuta = NormalizzaValuta(r.CodiceValuta); c.Scala = r.Scala; c.FormatoAutoNumero = r.FormatoAutoNumero?.Trim();
            c.ProssimoAutoNumero ??= r.Tipo == TipoCampo.AutoNumero ? 1 : null;
            c.Colore = ColoriEvidenza.Normalizza(r.Colore);
            c.Ordine = r.Ordine;
            c.VisibileInLista = r.VisibileInLista;
            c.Attivo = r.Attivo;
            await db.SaveChangesAsync(ct);
            return Results.Ok(CampoDto(c));
        });
        admin.MapDelete("/campi-custom/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var c = await db.CampiCustom.FindAsync([id], ct);
            if (c is null) return Errore.NotFound();
            if (CampiSistema.Protetto(c.Entita, c.Chiave)) return Errore.Conflict(CampiSistema.MessaggioProtetto);
            if (await InUsoAsync(db, c, ct)) return Errore.Conflict("Campo valorizzato su alcuni record: disattivalo invece di eliminarlo");
            db.CampiCustom.Remove(c);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static object CampoDto(CampoCustom c) => new
    {
        c.Id, c.Entita, Name = c.Chiave, c.Etichetta, c.Tipo,
        Opzioni = c.Opzioni is null ? null : JsonSerializer.Deserialize<string[]>(c.Opzioni),
        c.Default, c.Ordine, c.VisibileInLista, c.Attivo, c.CodiceValuta, c.Scala, c.FormatoAutoNumero, c.Colore,
        Protetto = CampiSistema.Protetto(c.Entita, c.Chiave),
    };

    private static string? NormalizzaValuta(string? codice) => string.IsNullOrWhiteSpace(codice) ? null : codice.Trim().ToUpperInvariant();
    private static string? ValidazioneMetadati(CampoCustomRequest r)
    {
        if (r.Tipo == TipoCampo.Valuta && (r.CodiceValuta?.Trim().Length != 3 || r.CodiceValuta.Any(c => !char.IsLetter(c)))) return "La valuta richiede un codice ISO di 3 lettere";
        if (r.Tipo is TipoCampo.Valuta or TipoCampo.Percentuale && r.Scala is < 0 or > 6) return "La scala deve essere compresa tra 0 e 6";
        if (r.Tipo == TipoCampo.AutoNumero && (string.IsNullOrWhiteSpace(r.FormatoAutoNumero) || !System.Text.RegularExpressions.Regex.IsMatch(r.FormatoAutoNumero, @"\{0(?::[^}]*)?\}"))) return "Il formato Auto Number deve contenere {0} o {0:0000}";
        if (!ColoriEvidenza.Valido(r.Colore)) return "Colore di evidenza non valido";
        return null;
    }

    /// <summary>Un'opzione tolta da una Lista mentre dei record la usano renderebbe quei valori non più salvabili.</summary>
    private static async Task<string?> OpzioniRimosseInUsoAsync(AppDbContext db, CampoCustom c, string[]? nuove, CancellationToken ct)
    {
        var path = $"$.\"{c.Chiave}\"";
        return await OpzioniInUso.MessaggioAsync(c.Opzioni, nuove, async opzione => c.Entita == EntitaTipo.Azienda
            ? await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM Aziende WHERE json_extract(CustomFields, {path}) = {opzione}").SingleAsync(ct)
            : await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM Contatti WHERE json_extract(CustomFields, {path}) = {opzione}").SingleAsync(ct));
    }

    private static async Task<bool> InUsoAsync(AppDbContext db, CampoCustom c, CancellationToken ct)
    {
        var path = $"$.\"{c.Chiave}\"";
        var n = c.Entita == EntitaTipo.Azienda
            ? await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM Aziende WHERE json_extract(CustomFields, {path}) IS NOT NULL").SingleAsync(ct)
            : await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM Contatti WHERE json_extract(CustomFields, {path}) IS NOT NULL").SingleAsync(ct);
        return n > 0;
    }
}
