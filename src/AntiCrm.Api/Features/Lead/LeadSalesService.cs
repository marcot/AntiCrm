using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Lead;

public sealed record LeadMatch(string Tipo, int Id, string Etichetta, int Punteggio, string Motivo);

public sealed record ConversioneLeadRequest(int? AziendaId, int? ContattoId, string? RagioneSociale,
    string? NomeOpportunita, decimal? Valore, string? Valuta);

public sealed class LeadScoringService(AppDbContext db)
{
    public async Task<(int Punteggio, string Motivazione)> CalcolaAsync(RecordOggetto lead, CancellationToken ct)
    {
        var rules = await db.RegoleScoringLead.AsNoTracking().Where(x => x.Attiva).OrderBy(x => x.Id).ToListAsync(ct);
        var campi = LeadRecordService.CampiDi(lead);
        var motivi = new List<string>();
        var score = 0;
        foreach (var rule in rules)
        {
            var valore = Valore(campi, rule.Campo);
            if (!Soddisfa(valore, rule.Operatore, rule.Valore)) continue;
            score += rule.Punti;
            motivi.Add($"{rule.Nome} ({(rule.Punti >= 0 ? "+" : "")}{rule.Punti})");
        }
        return (score, string.Join(", ", motivi));
    }

    /// <summary>Valore del campo di scoring dal record: «azienda» è il campo aziendaDichiarata, «custom.X» il campo X.</summary>
    private static string? Valore(Dictionary<string, JsonElement> campi, string campo) => campo switch
    {
        "nome" => Scalare(campi, "nome"),
        "cognome" => Scalare(campi, "cognome"),
        "email" => Scalare(campi, "email"),
        "telefono" => Scalare(campi, "telefono"),
        "azienda" => Scalare(campi, "aziendaDichiarata"),
        "fonte" => Scalare(campi, "fonte"),
        _ when campo.StartsWith("custom.", StringComparison.Ordinal) => Scalare(campi, campo[7..]),
        _ => null,
    };

    private static string? Scalare(Dictionary<string, JsonElement> campi, string chiave) =>
        campi.TryGetValue(chiave, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
            _ => null,
        } : null;

    private static bool Soddisfa(string? actual, string op, string? expected)
    {
        var a = actual?.Trim() ?? "";
        var e = expected?.Trim() ?? "";
        return op.ToLowerInvariant() switch
        {
            "exists" => a.Length > 0,
            "notexists" => a.Length == 0,
            "contains" => a.Contains(e, StringComparison.OrdinalIgnoreCase),
            "equals" => string.Equals(a, e, StringComparison.OrdinalIgnoreCase),
            "not-equals" => !string.Equals(a, e, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }
}

public sealed class LeadConversionService(AppDbContext db, OpportunitaRecordService opportunita, LeadRecordService leads)
{
    public async Task<object?> ConvertiAsync(RecordOggetto lead, ConversioneLeadRequest request, string utenteId, CancellationToken ct)
    {
        var campi = LeadRecordService.CampiDi(lead);
        if (LeadRecordService.Testo(campi, "convertitoIl") is not null) return null;
        var nome = LeadRecordService.Testo(campi, "nome");
        var cognome = LeadRecordService.Testo(campi, "cognome");
        var email = LeadRecordService.Testo(campi, "email");
        var telefono = LeadRecordService.Testo(campi, "telefono");
        var aziendaDichiarata = LeadRecordService.Testo(campi, "aziendaDichiarata");
        var statoConvertito = await db.StatiLead.FirstOrDefaultAsync(x => x.Convertito && x.Attivo, ct);
        var fase = await db.FasiOpportunita.Where(x => x.Attiva && !x.Chiusa).OrderBy(x => x.Ordine).FirstOrDefaultAsync(ct);
        var qualifica = await db.Qualifiche.FirstOrDefaultAsync(x => x.Nome == Qualifica.DaValutare, ct);
        if (statoConvertito is null || fase is null || qualifica is null) throw new InvalidOperationException("Configurazione Sales incompleta");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Claim atomico: il record passa a convertito solo se il JSON letto è ancora quello salvato, quindi due richieste
        // concorrenti non possono convertire lo stesso Lead. Il rollback annulla il claim.
        var ora = DateTime.UtcNow;
        var convertito = new Dictionary<string, JsonElement>(campi)
        {
            ["stato"] = JsonSerializer.SerializeToElement(statoConvertito.Nome),
            ["convertitoIl"] = JsonSerializer.SerializeToElement(ora),
            ["convertitoDa"] = JsonSerializer.SerializeToElement(utenteId),
        };
        var jsonLetto = lead.CustomFields;
        var jsonConvertito = JsonSerializer.Serialize(convertito);
        var reclamati = await db.RecordOggetto.Where(x => x.Id == lead.Id && x.CustomFields == jsonLetto)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CustomFields, jsonConvertito)
                .SetProperty(x => x.Version, x => x.Version + 1), ct);
        if (reclamati == 0) return null;

        var azienda = request.AziendaId is { } aid
            ? await db.Aziende.FirstOrDefaultAsync(x => x.Id == aid, ct)
            : await db.Aziende.FirstOrDefaultAsync(x => x.RagioneSociale == request.RagioneSociale, ct);
        if (azienda is null)
        {
            var nomeAzienda = string.IsNullOrWhiteSpace(request.RagioneSociale) ? aziendaDichiarata : request.RagioneSociale;
            if (string.IsNullOrWhiteSpace(nomeAzienda)) throw new InvalidOperationException("Indica un'Azienda per convertire il Lead");
            azienda = new Azienda { RagioneSociale = nomeAzienda.Trim(), QualificaId = qualifica.Id };
            db.Aziende.Add(azienda);
        }

        Contatto? contatto = request.ContattoId is { } cid ? await db.Contatti.FirstOrDefaultAsync(x => x.Id == cid, ct) : null;
        if (contatto is null && !string.IsNullOrWhiteSpace(email)) contatto = await db.Contatti.FirstOrDefaultAsync(x => x.Email == email, ct);
        if (contatto is null)
        {
            contatto = new Contatto
            {
                Azienda = azienda, Nome = nome ?? email ?? "Lead", Cognome = cognome,
                Email = email, Telefono = telefono, Principale = !await db.Contatti.AnyAsync(x => x.AziendaId == azienda.Id, ct),
            };
            db.Contatti.Add(contatto);
        }
        else if (contatto.AziendaId != azienda.Id && contatto.AziendaId != 0)
        {
            throw new InvalidOperationException("Il Contatto selezionato appartiene a un'altra Azienda");
        }

        // Azienda e Contatto hanno già un id: l'opportunità è un record dell'oggetto di sistema, collegato a loro.
        await db.SaveChangesAsync(ct);
        var etichettaLead = nome ?? email ?? $"L-{lead.Id:D6}";
        var nomeOpportunita = string.IsNullOrWhiteSpace(request.NomeOpportunita) ? $"Opportunità da {etichettaLead}" : request.NomeOpportunita.Trim();
        var valuta = string.IsNullOrWhiteSpace(request.Valuta) ? "EUR" : request.Valuta.Trim().ToUpperInvariant();
        var nuovaOpportunita = await opportunita.CreaDaConversioneAsync(nomeOpportunita, azienda.Id, contatto.Id, fase.Id, request.Valore,
            valuta, fase.Probabilita, ct);

        await leads.CollegaAsync(lead.Id, LeadRecordService.RelAzienda, azienda.Id, ct);
        await leads.CollegaAsync(lead.Id, LeadRecordService.RelContatto, contatto.Id, ct);
        await leads.CollegaAsync(lead.Id, LeadRecordService.RelOpportunita, nuovaOpportunita.Id, ct);
        await transaction.CommitAsync(ct);
        return new { lead.Id, aziendaId = azienda.Id, contattoId = contatto.Id, opportunitaId = nuovaOpportunita.Id };
    }
}
