using AntiCrm.Api.Features.Query;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Attività CRM come oggetto di sistema: ha i campi e le opzioni iniziali, si collega ad Azienda e Contatto,
/// e il collegamento compare nelle schede del record collegato (il pulsante «Nuova attività» precompila la relazione).
/// </summary>
public class AttivitaCrmTests(TestApp app) : ApiTest(app)
{
    [Fact]
    public async Task Attivita_EOggettoDiSistemaConOpzioniDeiCampiLista()
    {
        var admin = await App.ClientAsync();
        var oggetti = (await admin.GetJsonAsync("/api/admin/object-manager/oggetti")).EnumerateArray().ToList();
        var riga = oggetti.Single(o => o.GetProperty("name").GetString() == "attivita");
        Assert.Equal("custom", riga.GetProperty("tipo").GetString());
        Assert.True(riga.GetProperty("modificabile").GetBoolean());

        var opzioni = App.WithDb(db => db.CampiOggetto
            .Where(c => (c.Chiave == "tipo" || c.Chiave == "stato")
                && db.OggettiCustom.Any(o => o.Id == c.OggettoCustomId && o.Codice == "attivita"))
            .Select(c => c.Opzioni)
            .ToList());
        Assert.Equal(2, opzioni.Count);
        Assert.All(opzioni, o => Assert.False(string.IsNullOrWhiteSpace(o)));

        var catalogo = (await admin.GetJsonAsync($"/api/oggetti/{riga.GetProperty("id").GetInt32()}/catalogo"))
            .EnumerateArray().Select(c => c.GetProperty("key").GetString()).ToHashSet();
        foreach (var chiave in new[]
        {
            "custom.tipo", "custom.scadenza", "custom.stato", "custom.consegnaControllata",
            "custom.inviataIl", "custom.note", "custom.destinatario", "custom.oggettoEmail",
            "custom.corpoHtml", "custom.corpoTesto", "custom.templateId", "custom.templateVersione",
            "custom.outlookWebUrl", "custom.outlookMessageId", "custom.errore",
        })
            Assert.Contains(chiave, catalogo);
    }

    [Fact]
    public async Task Attivita_SiCollegaAdAziendaEMostraLaRelazioneNelloSchema()
    {
        var c = await App.ClientAsync();
        var oggettoId = (await c.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == "attivita").GetProperty("id").GetInt32();

        var schema = (await c.GetJsonAsync("/api/relazioni/schema?tipo=azienda")).EnumerateArray().ToList();
        var def = schema.Single(d => d.GetProperty("sorgenteOggettoId").ValueKind == System.Text.Json.JsonValueKind.Number
            && d.GetProperty("sorgenteOggettoId").GetInt32() == oggettoId);
        Assert.Equal("azienda", def.GetProperty("name").GetString());
        Assert.Equal("Attività", def.GetProperty("etichettaInversa").GetString());
    }

    [Fact]
    public async Task Attivita_CreataDallaSchedaAziendaComparenoNeiLinkDellAzienda()
    {
        var c = await App.ClientAsync();
        var azienda = await c.CreaAziendaAsync("Cliente Beta");
        var oggettoId = (await c.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == "attivita").GetProperty("id").GetInt32();
        var defId = (await c.GetJsonAsync("/api/relazioni/schema?tipo=oggetto&oggettoId=" + oggettoId))
            .EnumerateArray().Single(d => d.GetProperty("name").GetString() == "azienda")
            .GetProperty("id").GetInt32();

        var rec = await c.PostJsonAsync($"/api/oggetti/{oggettoId}/records", new
        {
            campi = new { name = "Chiamare per rinnovo", tipo = "Chiamata", stato = "Da fare" },
            relazioni = new Dictionary<int, int?> { [defId] = azienda },
        });
        var id = rec.GetProperty("id").GetInt32();

        var links = await c.GetJsonAsync($"/api/relazioni/azienda/{azienda}/links");
        Assert.Contains(links.EnumerateArray(), l => l.GetProperty("direzione").GetString() == "entrata" && l.GetProperty("recordId").GetInt32() == id);
    }

    [Fact]
    public async Task FiltroInseritoIlGteToday_UsaIlGiornoLocalePerAttivita()
    {
        var c = await App.ClientAsync();
        var oggettoId = (await c.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == "attivita").GetProperty("id").GetInt32();
        var recente = await CreaAttivitaAsync(c, oggettoId, "Email di oggi");
        var precedente = await CreaAttivitaAsync(c, oggettoId, "Email di ieri");

        App.WithDb(db =>
        {
            var inizioOggi = DateLiteral.InizioGiornoUtc(DateLiteral.OggiLocale());
            db.Database.ExecuteSqlInterpolated($"UPDATE RecordOggetto SET CreatedAt = {inizioOggi.AddMinutes(15)} WHERE Id = {recente}");
            return db.Database.ExecuteSqlInterpolated($"UPDATE RecordOggetto SET CreatedAt = {inizioOggi.AddMinutes(-15)} WHERE Id = {precedente}");
        });

        var risultato = await c.PostJsonAsync($"/api/oggetti/{oggettoId}/query", new
        {
            filters = new[] { new { field = "createdAt", op = "gte", value = "TODAY" } },
            columns = new[] { "id" },
        });
        var ids = risultato.GetProperty("rows").EnumerateArray()
            .Select(r => r.GetProperty("id").GetInt32()).ToList();

        var timestamp = App.WithDb(db => db.RecordOggetto.Where(r => r.Id == recente || r.Id == precedente)
            .Select(r => new { r.Id, r.CreatedAt }).ToList());
        Assert.Contains(recente, ids);
        Assert.False(ids.Contains(precedente),
            $"Confine locale UTC: {DateLiteral.TimestampSqlUtc(DateLiteral.OggiLocale())}; record: {string.Join(", ", timestamp.Select(x => $"{x.Id}={x.CreatedAt:O}"))}");
    }

    [Fact]
    public async Task FiltriAttivita_CopronoDateListeTestoNumeriBooleaniEVuoti()
    {
        var c = await App.ClientAsync();
        var oggettoId = (await c.GetJsonAsync("/api/oggetti")).EnumerateArray()
            .Single(o => o.GetProperty("name").GetString() == "attivita").GetProperty("id").GetInt32();
        var mese = new DateOnly(DateLiteral.OggiLocale().Year, DateLiteral.OggiLocale().Month, 1);
        var correnteData = DateLiteral.InizioGiornoUtc(mese).AddHours(2);
        var precedenteData = DateLiteral.InizioGiornoUtc(mese.AddMonths(-1)).AddHours(2);
        var prossimaData = DateLiteral.InizioGiornoUtc(mese.AddMonths(1)).AddHours(2);

        async Task<int> Crea(string nome, string tipo, string stato, DateTime data, bool? controllata, int? versione)
        {
            var campi = new Dictionary<string, string?>
            {
                ["name"] = nome,
                ["tipo"] = tipo,
                ["stato"] = stato,
                ["inviataIl"] = data.ToString("O"),
                ["destinatario"] = $"{nome}@example.it",
                ["consegnaControllata"] = controllata?.ToString().ToLowerInvariant(),
                ["templateVersione"] = versione?.ToString(),
                ["scadenza"] = versione is null ? null : data.ToString("O"),
            };
            var risposta = await c.PostJsonAsync($"/api/oggetti/{oggettoId}/records", new { campi });
            return risposta.GetProperty("id").GetInt32();
        }

        var corrente = await Crea("filtro-mese-corrente", "Email", "Inviata", correnteData, true, 3);
        var precedente = await Crea("filtro-mese-precedente", "Chiamata", "Da fare", precedenteData, false, 2);
        var prossimo = await Crea("filtro-mese-prossimo", "Riunione", "Annullata", prossimaData, null, null);
        App.WithDb(db =>
        {
            foreach (var (id, data) in new[] { (corrente, correnteData), (precedente, precedenteData), (prossimo, prossimaData) })
                db.Database.ExecuteSqlInterpolated($"UPDATE RecordOggetto SET CreatedAt = {data}, UpdatedAt = {data} WHERE Id = {id}");
            return 0;
        });

        async Task<int[]> Filtra(string field, string op, object? value = null)
        {
            var risultato = await c.PostJsonAsync($"/api/oggetti/{oggettoId}/query", new
            {
                q = "filtro-mese-",
                filters = new[] { new { field, op, value } },
                columns = new[] { "id" },
            });
            return risultato.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).Order().ToArray();
        }

        foreach (var field in new[] { "createdAt", "updatedAt", "custom.inviataIl", "custom.scadenza" })
            Assert.Equal([corrente], await Filtra(field, "eq", "THIS_MONTH"));
        Assert.Equal([prossimo], await Filtra("createdAt", "gt", "THIS_MONTH"));
        Assert.Equal([precedente], await Filtra("createdAt", "lt", "THIS_MONTH"));
        Assert.Equal([corrente, precedente], await Filtra("custom.inviataIl", "lte", "THIS_MONTH"));
        Assert.Equal([corrente], await Filtra("custom.scadenza", "between", new[]
        {
            mese.ToString("yyyy-MM-dd"), mese.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd"),
        }));
        Assert.Equal([corrente], await Filtra("custom.tipo", "in", new[] { "Email" }));
        Assert.Equal([precedente, prossimo], await Filtra("custom.tipo", "notIn", new[] { "Email" }));
        Assert.Equal([corrente], await Filtra("custom.stato", "eq", "Inviata"));
        Assert.Equal([precedente, prossimo], await Filtra("custom.stato", "neq", "Inviata"));
        Assert.Equal([corrente], await Filtra("custom.destinatario", "contains", "corrente"));
        Assert.Equal([precedente, prossimo], await Filtra("custom.destinatario", "notContains", "corrente"));
        Assert.Equal([corrente], await Filtra("custom.templateVersione", "gte", 3));
        Assert.Equal([corrente, precedente], await Filtra("custom.templateVersione", "between", new[] { 2, 3 }));
        Assert.Equal([corrente], await Filtra("custom.consegnaControllata", "eq", true));
        Assert.Equal([precedente], await Filtra("custom.consegnaControllata", "eq", false));
        Assert.Equal([prossimo], await Filtra("custom.scadenza", "isEmpty"));
        Assert.Equal([corrente, precedente], await Filtra("custom.scadenza", "isNotEmpty"));
    }

    private static async Task<int> CreaAttivitaAsync(ApiClient c, int oggettoId, string titolo)
    {
        var risposta = await c.PostJsonAsync($"/api/oggetti/{oggettoId}/records", new
        {
            campi = new { name = titolo, tipo = "Email", stato = "Inviata" },
        });
        return risposta.GetProperty("id").GetInt32();
    }
}
