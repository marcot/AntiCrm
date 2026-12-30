using System.Security.Claims;
using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Data;
using AntiCrm.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.EmailTemplates;

public sealed record EmailTemplateRequest(string? Name, string? Subject, string? HtmlBody, string? TipoAzienda, bool Predefinito, bool Attivo);
public sealed record EmailTemplateUpdateRequest(int? Version, string? Name, string? Subject, string? HtmlBody, string? TipoAzienda, bool Predefinito, bool Attivo);

/// <summary>CRUD autenticato dei modelli email personali.</summary>
public static partial class EmailTemplateEndpoints
{
    [GeneratedRegex("<(script|iframe|object|embed|base)\\b|\\bon[a-z]+\\s*=|javascript:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MarkupPericoloso();

    public static void MapEmailTemplates(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/email-templates").RequireAuthorization();
        g.MapGet("", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        Results.Ok((await db.ModelliEmailPersonali.AsNoTracking().Where(x => x.UtenteId == user.Id()).OrderBy(x => x.Nome).ThenBy(x => x.Id).ToListAsync(ct)).Select(Dto)));
        g.MapGet("/select", async (string? tipoAzienda, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            TipoAzienda? tipo = null;
            if (!string.IsNullOrWhiteSpace(tipoAzienda))
            {
                if (!TipoAziendaParser.TryParse(tipoAzienda, out var parsed)) return Errore.Bad("Tipo azienda non valido");
                tipo = parsed;
            }
            var selected = TemplateEmailService.Seleziona(await db.ModelliEmailPersonali.AsNoTracking().Where(x => x.UtenteId == user.Id()).ToListAsync(ct), tipo);
            return selected is null ? Errore.NotFound("Nessun modello email disponibile") : Results.Ok(Dto(selected));
        });
        g.MapGet("/{id:int}", GetAsync);
        g.MapPost("", CreateAsync);
        g.MapPut("/{id:int}", UpdateAsync);
        g.MapDelete("/{id:int}", DeleteAsync);
    }

    private static async Task<IResult> GetAsync(int id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        await db.ModelliEmailPersonali.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.UtenteId == user.Id(), ct) is { } item
            ? Results.Ok(Dto(item)) : Errore.NotFound();

    private static async Task<IResult> CreateAsync(EmailTemplateRequest request, ClaimsPrincipal user, AppDbContext db, CancellationToken ct)
    {
        if (!Valida(request.Name, request.Subject, request.HtmlBody, request.TipoAzienda, out var tipo, out var error)) return Errore.Bad(error);
        if (request.Predefinito)
            await AzzeraPredefinitoAsync(db, user.Id(), tipo, null, ct);
        var item = new ModelloEmailPersonale
        {
            UtenteId = user.Id(), Nome = request.Name!.Trim(), Oggetto = request.Subject!.Trim(), CorpoHtml = EmailHtmlNormalizer.Normalize(request.HtmlBody!),
            TipoAzienda = tipo, Predefinito = request.Predefinito, Attivo = request.Attivo, Version = 1,
        };
        db.ModelliEmailPersonali.Add(item);
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(item));
    }

    private static async Task<IResult> UpdateAsync(int id, EmailTemplateUpdateRequest request, ClaimsPrincipal user, AppDbContext db, CancellationToken ct)
    {
        if (request.Version is null) return Errore.Bad("Versione mancante");
        if (!Valida(request.Name, request.Subject, request.HtmlBody, request.TipoAzienda, out var tipo, out var error)) return Errore.Bad(error);
        var item = await db.ModelliEmailPersonali.FirstOrDefaultAsync(x => x.Id == id && x.UtenteId == user.Id(), ct);
        if (item is null) return Errore.NotFound();
        db.Entry(item).Property(x => x.Version).OriginalValue = request.Version.Value;
        if (request.Predefinito)
            await AzzeraPredefinitoAsync(db, user.Id(), tipo, item.Id, ct);
        item.Nome = request.Name!.Trim(); item.Oggetto = request.Subject!.Trim(); item.CorpoHtml = EmailHtmlNormalizer.Normalize(request.HtmlBody!);
        item.TipoAzienda = tipo; item.Predefinito = request.Predefinito; item.Attivo = request.Attivo;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Errore.Conflict("Il modello è stato modificato da un altro utente"); }
        return Results.Ok(Dto(item));
    }

    private static async Task<IResult> DeleteAsync(int id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct)
    {
        var item = await db.ModelliEmailPersonali.FirstOrDefaultAsync(x => x.Id == id && x.UtenteId == user.Id(), ct);
        if (item is null) return Errore.NotFound();
        db.ModelliEmailPersonali.Remove(item);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static bool Valida(string? name, string? subject, string? body, string? rawType, out TipoAzienda? type, out string error)
    {
        type = null; error = "";
        if (string.IsNullOrWhiteSpace(name)) { error = "Nome obbligatorio"; return false; }
        if (string.IsNullOrWhiteSpace(subject)) { error = "Oggetto obbligatorio"; return false; }
        if (string.IsNullOrWhiteSpace(body)) { error = "Corpo HTML obbligatorio"; return false; }
        if (body.Length > 100_000) { error = "Il corpo HTML supera il limite di 100.000 caratteri"; return false; }
        if (MarkupPericoloso().IsMatch(body)) { error = "Il corpo HTML contiene markup non consentito"; return false; }
        if (!string.IsNullOrWhiteSpace(rawType))
        {
            if (!TipoAziendaParser.TryParse(rawType, out var parsed)) { error = "Tipo azienda non valido"; return false; }
            type = parsed;
        }
        return true;
    }

    private static async Task AzzeraPredefinitoAsync(AppDbContext db, string userId, TipoAzienda? tipo, int? escluso, CancellationToken ct)
    {
        var precedenti = await db.ModelliEmailPersonali
            .Where(x => x.UtenteId == userId && x.TipoAzienda == tipo && x.Predefinito && (escluso == null || x.Id != escluso))
            .ToListAsync(ct);
        foreach (var precedente in precedenti) precedente.Predefinito = false;
    }

    private static object Dto(ModelloEmailPersonale x) => new
    {
        x.Id, Name = x.Nome, Subject = x.Oggetto, HtmlBody = EmailHtmlNormalizer.RimuoviContenitoreLegacy(x.CorpoHtml),
        TipoAzienda = x.TipoAzienda?.ToString(), x.Predefinito, x.Attivo, x.Version,
    };
}
