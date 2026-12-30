using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>Lettura dei lead nei test: un lead è un record dell'oggetto di sistema «lead» (non più la tabella Lead).</summary>
internal static class LeadRecordTestHelper
{
    private static IQueryable<RecordOggetto> Lead(AppDbContext db)
    {
        var oggettoId = db.OggettiCustom.Where(o => o.Codice == "lead").Select(o => o.Id).First();
        return db.RecordOggetto.Where(x => x.OggettoCustomId == oggettoId);
    }

    /// <summary>Campi del lead come dizionario (chiavi del record, valori JSON).</summary>
    public static Dictionary<string, JsonElement> Campi(TestApp app, int id) =>
        app.WithDb(db => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Lead(db).Single(x => x.Id == id).CustomFields) ?? []);

    /// <summary>True se esiste un lead con l'email e il campo indicato.</summary>
    public static bool Esiste(TestApp app, Func<Dictionary<string, JsonElement>, bool> condizione) =>
        app.WithDb(db => Lead(db).AsEnumerable().Any(r => condizione(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.CustomFields) ?? [])));

    /// <summary>Numero di lead nell'oggetto di sistema.</summary>
    public static int Conta(TestApp app) => app.WithDb(db => Lead(db).Count());

    /// <summary>True se il lead con questo id esiste (record dell'oggetto lead).</summary>
    public static bool Esiste(TestApp app, int id) => app.WithDb(db => Lead(db).Any(x => x.Id == id));

    /// <summary>Valore di un campo del primo lead con questa email, o null.</summary>
    public static string? ValorePerEmail(TestApp app, string email, string chiave) =>
        app.WithDb(db => Lead(db).AsEnumerable()
            .Select(r => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.CustomFields) ?? [])
            .Where(c => Testo(c, "email") == email)
            .Select(c => Testo(c, chiave)).FirstOrDefault());

    /// <summary>Valore stringa di un campo, o null.</summary>
    public static string? Testo(Dictionary<string, JsonElement> c, string chiave) =>
        c.TryGetValue(chiave, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
