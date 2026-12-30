using System.Globalization;
using System.Security.Claims;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Entita;
using ClosedXML.Excel;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.BlackList;

public sealed record VoceBlackListDto(int Id, string Livello, string Motivo, string? Valore, string? Note, string Origine,
    int? ContattoId, int? AziendaId, DateTime CreatedAt, DateTime UpdatedAt, DateTime? RimossaIl, string? RimossaDa, string? MotivoRimozione,
    /// <summary>Nome del record collegato, se l'utente lo può vedere: il filtro di visibilità dei Contatti e delle Aziende è globale.</summary>
    string? Collegato = null, string TipoLista = "Business", string? Nome = null);

public sealed record AggiungiVoceRequest(string? Livello, string? Valore, string? Motivo, string? Note, string? Nome = null);
/// <summary>Campi assenti o vuoti restano com'erano; <c>note</c> vuote svuotano la nota.</summary>
public sealed record ModificaVoceRequest(string? Livello, string? Valore, string? Motivo, string? Note, string? Nome = null);
public sealed record RimuoviVoceRequest(string? Motivo);
public sealed record ImportVociRequest(string? Csv);
public sealed record EsportaExcelRequest(List<string>? Intestazioni, List<List<string?>>? Righe);
public sealed record ImportEmailEscluseRequest(string? Csv);
public sealed record MotivoUtenteRequest(string? Motivo, string? Note);
public sealed record EmailEsclusaDto(long Id, string Email, int? ContattoId, string? ContattoNome, string? ContattoCognome,
    int? AziendaId, string? Azienda, DateTime CreataIl, DateTime? DecisaIl, string? DecisaDa);
public sealed record EmailEsclusePageDto(int Totale, IReadOnlyList<EmailEsclusaDto> Righe);

public static class BlackListEndpoints
{
    public static void MapBlackList(this IEndpointRouteBuilder app)
    {
        // Elenco, aggiunta e rimozione sono per tutti gli utenti autenticati. Gli opt-out e l'import CSV restano dell'Admin.
        var voci = app.MapGroup("/api/black-list").RequireAuthorization();
        var admin = app.MapGroup("/api/admin/black-list").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        var gdpr = app.MapGroup("/api/admin/esclusioni-gdpr").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        gdpr.MapGet("", async (string? email, AppDbContext db, ChiaveBlackList hasher, CancellationToken ct) =>
        {
            var q = db.EsclusioniGdpr.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(email))
            {
                var normalizzata = KeyNormalizer.Email(email);
                if (normalizzata is null) return Results.Ok(Array.Empty<object>());
                var hash = hasher.HashGdpr(LivelloBlackList.Contatto, normalizzata);
                q = q.Where(x => x.Livello == LivelloBlackList.Contatto && x.ValoreHash == hash);
            }
            return Results.Ok(await q.OrderByDescending(x => x.GenerataIl).Take(1000).Select(x => new
            {
                x.Id, livello = x.Livello.ToString(), x.ValoreHash, x.ConsensoId, x.FinalitaTrattamentoId,
                origine = x.Origine.ToString(), x.GenerataIl, x.ScadeIl, x.RimossaIl, x.RimossaDa, x.MotivoRimozione,
            }).ToListAsync(ct));
        });
        gdpr.MapPost("/import", ImportGdprAsync);

        // La chiave in chiaro (email o P.IVA) la vede solo l'Admin: un utente vede il motivo e il record collegato,
        // non un indirizzo che potrebbe non essere nel suo perimetro di visibilità.
        voci.MapGet("", async (string? stato, string? q, ClaimsPrincipal utente, AppDbContext db, CancellationToken ct) =>
        {
            // La route storica black-list espone esclusivamente le esclusioni business. Le proiezioni GDPR
            // hanno un registro separato e non devono essere rimosse o reinterpretate da questa API.
            var query = db.BlackList.AsNoTracking().Where(x => x.TipoLista == TipoListaEsclusione.Business);
            query = stato switch
            {
                "rimosse" => query.Where(x => x.RimossaIl != null),
                "tutte" => query,
                _ => query.Where(x => x.RimossaIl == null),
            };
            var voci = await query.OrderByDescending(x => x.CreatedAt).Take(1000).ToListAsync(ct);
            var admin = utente.IsInRole(Ruoli.Admin);
            // I nomi dei record collegati passano dai filtri di visibilità: un record non visibile non torna, e la voce resta senza nome.
            var idContatti = voci.Where(v => v.ContattoId is not null).Select(v => v.ContattoId!.Value).Distinct().ToArray();
            var idAziende = voci.Where(v => v.AziendaId is not null).Select(v => v.AziendaId!.Value).Distinct().ToArray();
            var nomiContatti = (await db.Contatti.AsNoTracking().Where(c => idContatti.Contains(c.Id))
                .Select(c => new { c.Id, c.Nome, c.Cognome }).ToListAsync(ct))
                .ToDictionary(c => c.Id, c => $"{c.Nome} {c.Cognome}".Trim());
            var nomiAziende = (await db.Aziende.AsNoTracking().Where(a => idAziende.Contains(a.Id))
                .Select(a => new { a.Id, a.RagioneSociale }).ToListAsync(ct))
                .ToDictionary(a => a.Id, a => a.RagioneSociale);
            // Le voci create per email o P.IVA senza un record collegato: il nome si cerca per chiave, fra i record visibili.
            var emailSenzaLink = voci.Where(v => v.ContattoId is null && v.Livello == LivelloBlackList.Contatto && v.Valore is not null)
                .Select(v => v.Valore!).Distinct().ToArray();
            var nomiPerEmail = emailSenzaLink.Length == 0 ? new Dictionary<string, string>() : (await db.Contatti.AsNoTracking()
                .Where(c => c.Email != null && emailSenzaLink.Contains(c.Email.ToLower()))
                .Select(c => new { Email = c.Email!.ToLower(), c.Nome, c.Cognome }).ToListAsync(ct))
                .GroupBy(c => c.Email).ToDictionary(g => g.Key, g => { var c = g.First(); return $"{c.Nome} {c.Cognome}".Trim(); });
            var pivaSenzaLink = voci.Where(v => v.AziendaId is null && v.Livello == LivelloBlackList.Azienda && v.Valore is not null)
                .Select(v => v.Valore!).ToHashSet();
            var nomiPerPiva = pivaSenzaLink.Count == 0 ? new Dictionary<string, string>() : (await db.Aziende.AsNoTracking()
                .Where(a => a.PartitaIva != null)
                .Select(a => new { a.PartitaIva, a.RagioneSociale }).ToListAsync(ct))
                .Select(a => (Piva: KeyNormalizer.PartitaIva(a.PartitaIva), a.RagioneSociale))
                .Where(a => a.Piva is not null && pivaSenzaLink.Contains(a.Piva))
                .GroupBy(a => a.Piva!).ToDictionary(g => g.Key, g => g.First().RagioneSociale);
            var righe = voci.Select(v =>
            {
                var collegato = v.ContattoId is { } c ? nomiContatti.GetValueOrDefault(c)
                    : v.AziendaId is { } a ? nomiAziende.GetValueOrDefault(a)
                    : v.Livello == LivelloBlackList.Contatto && v.Valore is not null ? nomiPerEmail.GetValueOrDefault(v.Valore)
                    : v.Livello == LivelloBlackList.Azienda && v.Valore is not null ? nomiPerPiva.GetValueOrDefault(v.Valore)
                    : null;
                var dto = Dto(v, admin, collegato);
                // Gli id dei record non visibili all'utente non si mostrano: rivelerebbero che esistono.
                return admin || collegato is not null ? dto : dto with { ContattoId = null, AziendaId = null };
            }).ToList();
            // Ricerca testuale (⌘K e pagina di ricerca): motivo, nota, record collegato e, per l'Admin, la chiave.
            // Si applica alle voci già caricate (massimo 1000), come il filtro della pagina.
            var testo = q?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(testo))
                righe = righe.Where(r => new[] { r.Motivo, r.Note, r.Collegato, r.Valore, r.Nome }
                    .Any(x => x is not null && x.ToLowerInvariant().Contains(testo))).ToList();
            return Results.Ok(righe);
        });

        voci.MapPost("", AggiungiBusinessAsync);

        voci.MapPost("/export.xlsx", (EsportaExcelRequest r) =>
        {
            const int colonneMassime = 8;
            const int righeMassime = 1000;
            const int caratteriMassimiPerCella = 32767;
            const int caratteriMassimiTotali = 4_000_000;
            if (r.Intestazioni is not { Count: colonneMassime } intestazioni
                || r.Righe is null || r.Righe.Count > righeMassime
                || r.Righe.Any(riga => riga is null || riga.Count != colonneMassime))
                return Errore.Bad("L'esportazione deve contenere 8 colonne e al massimo 1000 righe");

            var tutteLeCelle = intestazioni.Cast<string?>().Concat(r.Righe.SelectMany(riga => riga));
            if (tutteLeCelle.Any(cella => cella?.Length > caratteriMassimiPerCella)
                || tutteLeCelle.Sum(cella => (long)(cella?.Length ?? 0)) > caratteriMassimiTotali)
                return Errore.Bad("Il foglio supera i limiti di dimensione Excel");

            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet("Esclusioni");
            for (var colonna = 0; colonna < colonneMassime; colonna++)
                ws.Cell(1, colonna + 1).Value = intestazioni[colonna];
            ws.Range(1, 1, 1, colonneMassime).Style.Font.Bold = true;
            for (var riga = 0; riga < r.Righe.Count; riga++)
                for (var colonna = 0; colonna < colonneMassime; colonna++)
                {
                    var cella = ws.Cell(riga + 2, colonna + 1);
                    cella.Value = r.Righe[riga][colonna] ?? "";
                    cella.Style.NumberFormat.Format = "@";
                }
            if (r.Righe.Count > 0) ws.Range(1, 1, r.Righe.Count + 1, colonneMassime).SetAutoFilter();
            ws.SheetView.FreezeRows(1);

            using var stream = new MemoryStream();
            wb.SaveAs(stream);
            return Results.File(stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "esclusioni-business.xlsx");
        });

        // Nuovo nome esplicito, mantenendo /api/black-list come alias tecnico compatibile.
        var business = app.MapGroup("/api/admin/esclusioni-business").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        business.MapPost("", AggiungiBusinessAsync);
        business.MapPost("/import", ImportBusinessAsync);
        // La modifica è dell'Admin: le voci business le gestisce lui, e ogni modifica resta nel log di sistema.
        business.MapPut("/{id:int}", ModificaBusinessAsync);

        voci.MapPost("/{id:int}/rimuovi", async (int id, RimuoviVoceRequest r, ClaimsPrincipal utente, AppDbContext db, BlackListService bl, CancellationToken ct) =>
        {
            var voce = await db.BlackList.AsNoTracking().Where(x => x.Id == id && x.RimossaIl == null)
                .Select(x => new { x.Motivo, x.TipoLista }).FirstOrDefaultAsync(ct);
            if (voce is null) return Errore.NotFound("Voce non trovata");
            // Le nuove proiezioni GDPR non transitano da questa route. L'eccezione legacy resta leggibile
            // e rimovibile solo dall'Admin per non rompere migrazioni già presenti.
            if (voce.TipoLista != TipoListaEsclusione.Business && !utente.IsInRole(Ruoli.Admin))
                return Errore.Forbidden("Solo un Admin può rimuovere una proiezione GDPR legacy");
            if (voce.Motivo == MotivoBlackList.OptOut && !utente.IsInRole(Ruoli.Admin))
                return Errore.Forbidden("Solo un Admin può rimuovere un'opposizione dell'interessato");
            try
            {
                await bl.RimuoviAsync(id, r.Motivo ?? "", ct);
                return Results.NoContent();
            }
            catch (ArgumentException ex) { return Errore.Bad(ex.Message); }
            catch (KeyNotFoundException) { return Errore.NotFound("Voce non trovata"); }
        });

        // CSV con colonne tipo;valore;motivo;note (la prima riga di intestazione è facoltativa). Le righe non valide
        // non bloccano le altre: il risultato le elenca.
        admin.MapPost("/import", ImportBusinessAsync);

        var emailEscluse = app.MapGroup("/api/admin/esclusioni-email").RequireAuthorization(p => p.RequireRole(Ruoli.Admin));
        emailEscluse.MapGet("", async (string? q, int? page, int? pageSize, AppDbContext db, CancellationToken ct) =>
        {
            var numeroPagina = Math.Max(1, page ?? 1);
            var dimensionePagina = Math.Clamp(pageSize ?? 50, 1, 100);
            var query =
                from p in db.Proposte.AsNoTracking()
                join c0 in db.Contatti.AsNoTracking() on p.EntitaId equals c0.Id into contatti
                from c in contatti.DefaultIfEmpty()
                join a0 in db.Aziende.AsNoTracking() on p.AziendaId equals (int?)a0.Id into aziende
                from a in aziende.DefaultIfEmpty()
                where p.Entita == EntitaTipo.Contatto
                    && p.Campo == "email"
                    && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale
                    && p.Stato == StatoProposta.Rifiutata
                    && p.ValoreProposto != null
                select new
                {
                    p.Id,
                    Email = p.ValoreProposto!,
                    ContattoId = c == null ? null : (int?)c.Id,
                    ContattoNome = c == null ? null : c.Nome,
                    ContattoCognome = c == null ? null : c.Cognome,
                    AziendaId = a == null ? p.AziendaId : (int?)a.Id,
                    Azienda = a == null ? null : a.RagioneSociale,
                    p.CreataIl,
                    p.DecisaIl,
                    p.DecisaDa,
                };

            var testo = q?.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(testo))
            {
                query = query.Where(x => x.Email.ToLower().Contains(testo)
                    || (x.ContattoNome != null && x.ContattoNome.ToLower().Contains(testo))
                    || (x.ContattoCognome != null && x.ContattoCognome.ToLower().Contains(testo))
                    || (x.Azienda != null && x.Azienda.ToLower().Contains(testo)));
            }

            var totale = await query.CountAsync(ct);
            var righe = await query
                .OrderByDescending(x => x.DecisaIl ?? x.CreataIl)
                .ThenByDescending(x => x.Id)
                .Skip((numeroPagina - 1) * dimensionePagina)
                .Take(dimensionePagina)
                .ToListAsync(ct);

            var idUtenti = righe.Where(x => x.DecisaDa != null).Select(x => x.DecisaDa!).Distinct().ToArray();
            var utenti = await db.Users.AsNoTracking()
                .Where(x => idUtenti.Contains(x.Id))
                .Select(x => new { x.Id, x.NomeVisualizzato, x.Email })
                .ToDictionaryAsync(x => x.Id, x => string.IsNullOrWhiteSpace(x.NomeVisualizzato) ? x.Email : x.NomeVisualizzato, ct);

            var risultato = righe.Select(x => new EmailEsclusaDto(
                x.Id,
                x.Email,
                x.ContattoId,
                x.ContattoNome,
                x.ContattoCognome,
                x.AziendaId,
                x.Azienda,
                x.CreataIl,
                x.DecisaIl,
                x.DecisaDa is { } id && utenti.TryGetValue(id, out var nome) ? nome : null)).ToList();

            return Results.Ok(new EmailEsclusePageDto(totale, risultato));
        });
        emailEscluse.MapDelete("/{id:long}", async (long id, AppDbContext db, CancellationToken ct) =>
        {
            var cancellate = await db.Proposte
                .Where(p => p.Id == id
                    && p.Entita == EntitaTipo.Contatto
                    && p.Campo == "email"
                    && p.Tipo == CampiSpeciali.TipoEsclusioneEmailManuale
                    && p.Stato == StatoProposta.Rifiutata)
                .ExecuteDeleteAsync(ct);
            return cancellate == 0 ? Errore.NotFound("Esclusione email non trovata") : Results.NoContent();
        });
        emailEscluse.MapPost("/import", ImportEmailEscluseAsync);

        admin.MapGet("/verifica", async (string? email, string? partitaIva, ContattabilitaService c, CancellationToken ct) =>
            Results.Ok(await c.ValutaChiaviAsync(email, partitaIva, ct)));

        // Dalla scheda: qualunque utente che vede il record può segnalarlo, come dall'elenco.
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/contatti/{id:int}/contattabilita", async (int id, ContattabilitaService c, CancellationToken ct) =>
            await c.ValutaContattoAsync(id, ct) is { } esito ? Results.Ok(esito) : Errore.NotFound());

        api.MapGet("/aziende/{id:int}/contattabilita", async (int id, ContattabilitaService c, CancellationToken ct) =>
            await c.ValutaAziendaAsync(id, ct) is { } esito ? Results.Ok(esito) : Errore.NotFound());

        // I contatti di un'azienda che non si possono contattare per ragioni proprie (email in lista, GDPR, consenso):
        // l'esclusione dell'intera azienda è già nel suo banner e qui non si ripete per ogni contatto.
        api.MapGet("/aziende/{id:int}/contatti-non-contattabili", async (int id, AppDbContext db, ContattabilitaService c, CancellationToken ct) =>
        {
            if (!await db.Aziende.AsNoTracking().AnyAsync(a => a.Id == id, ct)) return Errore.NotFound();
            var contatti = await db.Contatti.AsNoTracking().Where(x => x.AziendaId == id).OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.Nome, x.Cognome }).ToListAsync(ct);
            var esiti = await c.ValutaContattiAsync(contatti.Select(x => x.Id).ToList(), ct);
            // Ciò che dipende dall'azienda (esclusione per P.IVA o per record) vale per tutti i contatti e non è «del contatto».
            var dellAzienda = (await c.ValutaAziendaAsync(id, ct))?.Blocchi.Select(b => (b.Fonte, b.Descrizione)).ToHashSet() ?? [];
            var bloccati = contatti
                .Select(x => (Contatto: x, Blocchi: (esiti.GetValueOrDefault(x.Id)?.Blocchi ?? []).Where(b => !dellAzienda.Contains((b.Fonte, b.Descrizione))).ToList()))
                .Where(x => x.Blocchi.Count > 0)
                .Select(x => new
                {
                    x.Contatto.Id,
                    Nome = string.IsNullOrWhiteSpace(x.Contatto.Cognome) ? x.Contatto.Nome : $"{x.Contatto.Nome} {x.Contatto.Cognome}",
                    Motivo = x.Blocchi[0].Descrizione,
                }).ToList();
            return Results.Ok(new { totale = contatti.Count, bloccati });
        });

        api.MapPost("/contatti/{id:int}/black-list", async (int id, MotivoUtenteRequest r, AppDbContext db, BlackListService bl, CancellationToken ct) =>
        {
            if (!Enum.TryParse<MotivoBlackList>(r.Motivo, true, out var motivo) || motivo == MotivoBlackList.OptOut)
                return Errore.Bad("Motivo non valido: l'opposizione dell'interessato si registra dal consenso o dalla richiesta");
            var contatto = await db.Contatti.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.Email, x.AziendaId }).FirstOrDefaultAsync(ct);
            if (contatto is null) return Errore.NotFound();
            if (string.IsNullOrWhiteSpace(contatto.Email)) return Errore.Bad("Il contatto non ha un'email: si può bloccare l'Azienda dalla sua scheda");
            var voce = await bl.AggiungiAsync(LivelloBlackList.Contatto, contatto.Email, motivo, OrigineBlackList.Manuale, r.Note,
                contattoId: contatto.Id, aziendaId: contatto.AziendaId, ct: ct);
            return Results.Ok(new { voce.Id, livello = voce.Livello.ToString() });
        });

        api.MapPost("/aziende/{id:int}/black-list", async (int id, MotivoUtenteRequest r, AppDbContext db, BlackListService bl, CancellationToken ct) =>
        {
            if (!Enum.TryParse<MotivoBlackList>(r.Motivo, true, out var motivo) || motivo == MotivoBlackList.OptOut)
                return Errore.Bad("Motivo non valido");
            var azienda = await db.Aziende.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.PartitaIva }).FirstOrDefaultAsync(ct);
            if (azienda is null) return Errore.NotFound();
            if (string.IsNullOrWhiteSpace(azienda.PartitaIva)) return Errore.Bad("Serve la Partita IVA per bloccare l'Azienda");
            var voce = await bl.AggiungiAsync(LivelloBlackList.Azienda, azienda.PartitaIva, motivo, OrigineBlackList.Manuale, r.Note, aziendaId: azienda.Id, ct: ct);
            return Results.Ok(new { voce.Id, livello = voce.Livello.ToString() });
        });
    }

    private static async Task<IResult> AggiungiBusinessAsync(AggiungiVoceRequest r, ClaimsPrincipal utente, BlackListService bl, CancellationToken ct)
    {
        if (!Enum.TryParse<LivelloBlackList>(r.Livello, true, out var livello)) return Errore.Bad("Livello non valido");
        if (!Enum.TryParse<MotivoBlackList>(r.Motivo, true, out var motivo) || motivo == MotivoBlackList.OptOut)
            return Errore.Bad("Motivo non valido: l'opposizione dell'interessato si registra dal consenso o dalla richiesta");
        try
        {
            var voce = await bl.AggiungiAsync(livello, r.Valore ?? "", motivo, OrigineBlackList.Manuale, r.Note, nome: r.Nome, ct: ct);
            return Results.Ok(Dto(voce, utente.IsInRole(Ruoli.Admin)));
        }
        catch (ArgumentException ex) { return Errore.Bad(ex.Message); }
    }

    private static async Task<IResult> ModificaBusinessAsync(int id, ModificaVoceRequest r, HttpContext ctx,
        BlackListService bl, RegistroLogSistema registro, CancellationToken ct)
    {
        LivelloBlackList? livello = null;
        if (!string.IsNullOrWhiteSpace(r.Livello))
        {
            if (!Enum.TryParse<LivelloBlackList>(r.Livello, true, out var l)) return Errore.Bad("Livello non valido");
            livello = l;
        }
        MotivoBlackList? motivo = null;
        if (!string.IsNullOrWhiteSpace(r.Motivo))
        {
            if (!Enum.TryParse<MotivoBlackList>(r.Motivo, true, out var m) || m == MotivoBlackList.OptOut)
                return Errore.Bad("Motivo non valido: l'opposizione dell'interessato si registra dal consenso o dalla richiesta");
            motivo = m;
        }
        try
        {
            var (voce, cambi) = await bl.ModificaAsync(id, livello, r.Valore, motivo, r.Note, r.Nome, ct);
            if (cambi.Count > 0)
                await registro.SicurezzaAsync(ctx, "esclusione-business.modificata",
                    $"Esclusione business #{voce.Id} ({voce.Livello} {voce.Valore}): {string.Join("; ", cambi)}", ct: ct);
            return Results.Ok(Dto(voce));
        }
        catch (ArgumentException ex) { return Errore.Bad(ex.Message); }
        catch (KeyNotFoundException) { return Errore.NotFound("Voce non trovata"); }
        catch (InvalidOperationException ex) { return Errore.Conflict(ex.Message); }
    }

    private static async Task<IResult> ImportGdprAsync(ImportVociRequest r, AppDbContext db, ChiaveBlackList hasher, CancellationToken ct)
    {
        var aggiunte = 0;
        var errori = new List<string>();
        var righe = (r.Csv ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var numero = 0;
        foreach (var riga in righe)
        {
            numero++;
            var campi = riga.Split(';', 5);
            if (numero == 1 && campi[0].Equals("tipo", StringComparison.OrdinalIgnoreCase)) continue;
            if (campi.Length < 3) { errori.Add($"Riga {numero}: servono tipo, chiave, origine e data evento"); continue; }
            var livello = campi[0].Equals("contatto", StringComparison.OrdinalIgnoreCase) ? LivelloBlackList.Contatto
                : campi[0].Equals("azienda", StringComparison.OrdinalIgnoreCase) ? LivelloBlackList.Azienda : (LivelloBlackList?)null;
            if (livello is null) { errori.Add($"Riga {numero}: tipo non valido ({campi[0]})"); continue; }
            if (!Enum.TryParse<OrigineBlackList>(campi[2], true, out var origine))
            { errori.Add($"Riga {numero}: origine non valida ({campi[2]})"); continue; }
            if (campi.Length < 4 || !DateTime.TryParse(campi[3], CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var generata))
            { errori.Add($"Riga {numero}: data evento non valida"); continue; }
            var input = campi[1].Trim();
            var hash = input.StartsWith("gdpr:", StringComparison.OrdinalIgnoreCase) && input.Length == 69
                ? input[5..].ToUpperInvariant()
                : input.Length == 64 && input.All(Uri.IsHexDigit) ? input.ToUpperInvariant() : null;
            if (hash is null)
            {
                var chiave = ChiaveBlackList.Normalizza(livello.Value, input);
                if (chiave is null) { errori.Add($"Riga {numero}: chiave non valida"); continue; }
                hash = hasher.HashGdpr(livello.Value, chiave);
            }
            try
            {
                var esistente = await db.EsclusioniGdpr.FirstOrDefaultAsync(x => x.Livello == livello && x.ValoreHash == hash
                    && x.RimossaIl == null && x.FinalitaTrattamentoId == null, ct);
                if (esistente is null)
                    db.EsclusioniGdpr.Add(new EsclusioneGdpr
                    {
                        Livello = livello.Value, ValoreHash = hash, Origine = origine, GenerataIl = generata,
                        ScadeIl = generata.AddYears(3),
                    });
                else
                {
                    esistente.GenerataIl = generata;
                    esistente.ScadeIl = generata.AddYears(3);
                    esistente.Origine = origine;
                }
                await db.SaveChangesAsync(ct);
                aggiunte++;
            }
            catch (ArgumentException ex) { errori.Add($"Riga {numero}: {ex.Message}"); }
        }
        return Results.Ok(new { aggiunte, errori });
    }

    private static async Task<IResult> ImportBusinessAsync(ImportVociRequest r, BlackListService bl, CancellationToken ct)
    {
        var aggiunte = 0;
        var errori = new List<string>();
        var righe = (r.Csv ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var numero = 0;
        foreach (var riga in righe)
        {
            numero++;
            var campi = riga.Split(';', 4);
            if (numero == 1 && campi[0].Equals("tipo", StringComparison.OrdinalIgnoreCase)) continue;
            if (campi.Length < 3) { errori.Add($"Riga {numero}: servono tipo, valore e motivo"); continue; }
            var livello = campi[0].Equals("contatto", StringComparison.OrdinalIgnoreCase) ? LivelloBlackList.Contatto
                : campi[0].Equals("azienda", StringComparison.OrdinalIgnoreCase) ? LivelloBlackList.Azienda : (LivelloBlackList?)null;
            if (livello is null) { errori.Add($"Riga {numero}: tipo non valido ({campi[0]})"); continue; }
            if (!Enum.TryParse<MotivoBlackList>(campi[2], true, out var motivo) || motivo == MotivoBlackList.OptOut)
            { errori.Add($"Riga {numero}: motivo business non valido ({campi[2]})"); continue; }
            try
            {
                await bl.AggiungiAsync(livello.Value, campi[1], motivo, OrigineBlackList.Import, campi.Length == 4 ? campi[3] : null, ct: ct);
                aggiunte++;
            }
            catch (ArgumentException ex) { errori.Add($"Riga {numero}: {ex.Message}"); }
        }
        return Results.Ok(new { aggiunte, errori });
    }

    private static async Task<IResult> ImportEmailEscluseAsync(ImportEmailEscluseRequest r, AppDbContext db,
        EntitaService entita, ClaimsPrincipal utente, CancellationToken ct)
    {
        var errori = new List<string>();
        var emailNonTrovate = new List<string>();
        var email = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var righe = (r.Csv ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (var indice = 0; indice < righe.Length; indice++)
        {
            var numero = indice + 1;
            var valore = righe[indice].Trim().TrimStart('\uFEFF');
            var primaColonna = valore.Split([';', ','], 2)[0].Trim();
            if (numero == 1 && primaColonna.Equals("email", StringComparison.OrdinalIgnoreCase)) continue;
            var normalizzata = KeyNormalizer.Email(primaColonna);
            if (normalizzata is null || !ValoriCampo.EmailValida(normalizzata))
            {
                errori.Add($"Riga {numero}: email non valida");
                continue;
            }
            if (!email.TryAdd(normalizzata, normalizzata))
                errori.Add($"Riga {numero}: email duplicata");
        }

        var contatti = await db.Contatti.Where(c => c.Email != null).ToListAsync(ct);
        var perEmail = contatti.Select(c => (Contatto: c, Email: KeyNormalizer.Email(c.Email)))
            .Where(x => x.Email is not null).GroupBy(x => x.Email!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Contatto).ToList(), StringComparer.OrdinalIgnoreCase);
        var corrispondenze = 0;
        foreach (var indirizzo in email.Keys)
        {
            if (!perEmail.TryGetValue(indirizzo, out var trovati))
            {
                emailNonTrovate.Add(indirizzo);
                continue;
            }
            foreach (var contatto in trovati)
            {
                await entita.EscludiEmailAsync(contatto, utente.Id(), ct);
                corrispondenze++;
            }
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            lette = email.Count,
            corrispondenze,
            nonTrovate = emailNonTrovate.Count,
            emailNonTrovate,
            errori,
        });
    }

    private static VoceBlackListDto Dto(VoceBlackList v, bool vedeChiave = true, string? collegato = null) => new(v.Id, v.Livello.ToString(), v.Motivo.ToString(), vedeChiave ? v.Valore : null, v.Note,
        v.Origine.ToString(), v.ContattoId, v.AziendaId, v.CreatedAt, v.UpdatedAt, v.RimossaIl, v.RimossaDa, v.MotivoRimozione, collegato, v.TipoLista.ToString(), vedeChiave ? v.Nome : null);
}
