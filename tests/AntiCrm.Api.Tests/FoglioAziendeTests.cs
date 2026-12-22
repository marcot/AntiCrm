using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.SharePoint;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Il foglio pubblicato su SharePoint ha il formato del file di import: reimportato con la mappatura che
/// l'import suggerisce da sé, non deve cambiare nulla.
/// </summary>
public class FoglioAziendeTests(TestApp app) : ApiTest(app)
{
    private async Task<FoglioGenerato> GeneraAsync(IReadOnlyCollection<string>? escluse = null)
    {
        using var scope = App.Services.CreateScope();
        return await FoglioAziende.GeneraAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            scope.ServiceProvider.GetRequiredService<ChiaveBlackList>(), scope.ServiceProvider.GetRequiredService<QueryService>(), escluse, new DateTime(2026, 10, 7, 12, 30, 0, DateTimeKind.Utc),
            null, CancellationToken.None);
    }

    private static readonly SemaphoreSlim Popolamento = new(1, 1);

    private async Task PopolaAsync(ApiClient c)
    {
        await Popolamento.WaitAsync();
        try
        {
            if (App.WithDb(db => db.Aziende.Any(a => a.PartitaIva == "07207120010"))) return;
            await CreaDatiAsync(c);
        }
        finally { Popolamento.Release(); }
    }

    private async Task CreaDatiAsync(ApiClient c)
    {
        var a1 = await c.CreaAziendaAsync("Insoft Osra S.r.l.", new()
        {
            ["partitaIva"] = "07207120010", ["citta"] = "Venaria Reale", ["provincia"] = "TO", ["sito"] = "https://www.insoftosra.it",
            ["fatturato"] = "4044958", ["note"] = "Cliente storico", ["custom.stato_verifica_sito"] = "Sito confermato",
        });
        await c.CreaContattoAsync(a1, "Ugo Gallini", new()
        {
            ["ruolo"] = "Responsabile Commerciale", ["email"] = "ugo.gallini@insoftosra.it", ["tipoEmail"] = "nominativa",
            ["telefono"] = "+39 011 1234567", ["linkedIn"] = "https://www.linkedin.com/in/ugo-gallini", ["principale"] = "true",
        });
        await c.CreaContattoAsync(a1, "Altro Contatto", new() { ["email"] = "altro@insoftosra.it" });
        var a2 = await c.CreaAziendaAsync("01 Informatica S.r.l.", new() { ["partitaIva"] = "01156360479", ["citta"] = "Pescia", ["provincia"] = "PT" });
        await c.CreaContattoAsync(a2, "Roberto Maltagliati", new() { ["ruolo"] = "Amministratore Delegato", ["email"] = "info@info01.it", ["principale"] = "true" });
        await c.CreaAziendaAsync("Senza Piva Srl", new() { ["citta"] = "Torino", ["provincia"] = "TO" });
    }

    [Fact]
    public async Task Il_foglio_pubblicato_si_reimporta_senza_modifiche()
    {
        var c = await App.ClientAsync();
        await PopolaAsync(c);
        var foglio = await GeneraAsync();
        Assert.True(foglio.Righe >= 3);
        Assert.Equal("Chiave CRM", foglio.Colonne[^1]);

        var up = await ImportTests.UploadAsync(c, foglio.Contenuto, "pubblicato.xlsx");
        var fogli = up.GetProperty("fogli").EnumerateArray().Select(f => f.GetProperty("nome").GetString()).ToList();
        Assert.Contains(FoglioAziende.NomeFoglio, fogli);
        var fileId = up.GetProperty("fileId").GetString()!;
        var ant = await c.PostJsonAsync("/api/import/anteprima", new { fileId, foglio = FoglioAziende.NomeFoglio });
        var colonne = ant.GetProperty("colonne").EnumerateArray().ToList();
        // Ogni colonna pubblicata è riconosciuta dall'import senza intervento dell'utente.
        // La colonna «Contattabilità» è solo informativa: non si reimporta, quindi non è tra quelle da riconoscere.
        var nonRiconosciute = colonne.Where(x => x.GetProperty("suggerito").ValueKind != JsonValueKind.String
                && x.GetProperty("nome").GetString() != "Contattabilità")
            .Select(x => x.GetProperty("nome").GetString()).ToList();
        Assert.Empty(nonRiconosciute);
        // La colonna informativa non si mappa: l'operatore la ignora.
        var mapping = colonne.Where(x => x.GetProperty("nome").GetString() != "Contattabilità")
            .Select(x => new { colonna = x.GetProperty("indice").GetInt32(), target = x.GetProperty("suggerito").GetString() }).ToList();

        foreach (var chiave in new[] { "crmKey", "partitaIva" })
        {
            var cfg = new { fileId, nomeFile = "pubblicato.xlsx", foglio = FoglioAziende.NomeFoglio, mapping, chiave, modalita = "Upsert", svuotaCelleVuote = false, creaQualifiche = false };
            var dry = await ImportTests.AnalizzaEApplicaAsync(c, cfg, applica: false);
            Assert.True(dry.GetProperty("righe").GetInt32() >= 3);
            Assert.Equal(0, dry.GetProperty("nuovi").GetInt32());
            Assert.Equal(0, dry.GetProperty("aggiornati").GetInt32());
            // Con la Partita IVA come chiave resta fuori solo la riga che non ce l'ha: per questo il foglio ha la «Chiave CRM».
            var senzaPiva = chiave == "partitaIva" ? App.WithDb(db => db.Aziende.Count(x => x.PartitaIva == null)) : 0;
            Assert.True(dry.GetProperty("errori").GetInt32() <= senzaPiva, $"Errori con chiave {chiave}: {dry}");
            if (chiave == "crmKey") Assert.Equal(dry.GetProperty("righe").GetInt32(), dry.GetProperty("invariati").GetInt32());
        }
    }

    [Fact]
    public async Task Solo_il_contatto_principale_finisce_nel_foglio_e_i_valori_non_sono_formule()
    {
        var c = await App.ClientAsync();
        await PopolaAsync(c);
        var foglio = await GeneraAsync();
        using var wb = new XLWorkbook(new MemoryStream(foglio.Contenuto));
        var ws = wb.Worksheet(FoglioAziende.NomeFoglio);
        var intestazioni = ws.Row(1).CellsUsed().Select(x => x.GetString()).ToList();
        var riga = ws.RowsUsed().Skip(1).Single(r => r.Cell(intestazioni.IndexOf("Nome azienda") + 1).GetString() == "Insoft Osra S.r.l.");
        string Val(string h) => riga.Cell(intestazioni.IndexOf(h) + 1).GetString();
        Assert.Equal("Ugo Gallini", Val("Nome contatto target"));
        Assert.Equal("ugo.gallini@insoftosra.it", Val("Email"));
        Assert.Equal("nominativa", Val("Tipo email"));
        Assert.Equal("+39 011 1234567", Val("Telefono"));
        Assert.Equal("07207120010", Val("Partita IVA"));
        Assert.Equal("Sito confermato", Val("Stato verifica sito"));
        Assert.DoesNotContain("altro@insoftosra.it", ws.CellsUsed().Select(x => x.GetString()));
        Assert.DoesNotContain(ws.CellsUsed(), x => x.HasFormula);
        Assert.True(ws.IsProtected);
        Assert.True(ws.AutoFilter.IsEnabled);
        Assert.Contains("Ultimo aggiornamento riuscito: 07/10/2026 14:30", wb.Worksheet(FoglioAziende.NomeLeggimi).Cell(2, 1).GetString());
    }

    [Fact]
    public async Task Le_colonne_escluse_dall_Admin_spariscono_ma_la_chiave_CRM_resta()
    {
        var c = await App.ClientAsync();
        await PopolaAsync(c);
        var foglio = await GeneraAsync(["email", "telefonoContatto", "crmKey"]);
        Assert.DoesNotContain("Email", foglio.Colonne);
        Assert.DoesNotContain("Telefono", foglio.Colonne);
        Assert.Equal("Chiave CRM", foglio.Colonne[^1]);
    }

    [Fact]
    public async Task La_validazione_accetta_il_foglio_pubblicato_e_rifiuta_gli_altri_file()
    {
        var c = await App.ClientAsync();
        await PopolaAsync(c);
        Assert.True(FoglioAziende.Valida((await GeneraAsync()).Contenuto).Valido);

        byte[] Cartella(Action<XLWorkbook> f) { using var wb = new XLWorkbook(); f(wb); using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray(); }
        var altroFoglio = Cartella(wb => wb.AddWorksheet("Dati").Cell(1, 1).Value = "x");
        var senzaChiave = Cartella(wb => { var w = wb.AddWorksheet(FoglioAziende.NomeFoglio); w.Cell(1, 1).Value = "Nome azienda"; w.Cell(1, 2).Value = "Citta"; });
        var inglese = Cartella(wb => { var w = wb.AddWorksheet(FoglioAziende.NomeFoglio); w.Cell(1, 1).Value = "Company"; w.Cell(1, 2).Value = "VAT"; });

        var r1 = FoglioAziende.Valida(altroFoglio);
        Assert.False(r1.Valido);
        Assert.Contains(r1.Problemi, p => p.Contains("Tutte le aziende"));
        Assert.Contains(FoglioAziende.Valida(senzaChiave).Problemi, p => p.Contains("Partita IVA"));
        Assert.False(FoglioAziende.Valida(inglese).Valido);
        Assert.False(FoglioAziende.Valida("non è un excel"u8.ToArray()).Valido);
        Assert.False(FoglioAziende.Valida([]).Valido);
    }

    [Fact]
    public async Task Contatto_principale_bloccato_non_riporta_email_e_telefono_e_lo_dice_nella_colonna()
    {
        var c = await App.ClientAsync();
        var piva = Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();
        var az = await c.CreaAziendaAsync($"Bloccata {Guid.NewGuid():N}", new() { ["partitaIva"] = piva });
        var email = $"blocco-{Guid.NewGuid():N}@example.com";
        await c.CreaContattoAsync(az, "Lia Ferri", new() { ["email"] = email, ["telefono"] = "+39 02 7654321", ["principale"] = "true" });
        App.WithDb(db =>
        {
            new AntiCrm.Api.Features.BlackList.BlackListService(db, App.BlackListKey).AggiungiOptOutAsync(email, AntiCrm.Api.Domain.OrigineBlackList.Manuale).GetAwaiter().GetResult();
            return 0;
        });

        var foglio = await GeneraAsync();
        using var wb = new ClosedXML.Excel.XLWorkbook(new System.IO.MemoryStream(foglio.Contenuto));
        var ws = wb.Worksheet(FoglioAziende.NomeFoglio);
        var colonne = ws.Row(1).CellsUsed().ToDictionary(x => x.GetString(), x => x.Address.ColumnNumber);
        var riga = ws.RowsUsed().First(r => r.Cell(colonne["Partita IVA"]).GetString() == piva);
        Assert.Equal("", riga.Cell(colonne["Email"]).GetString());
        Assert.Equal("", riga.Cell(colonne["Telefono"]).GetString());
        Assert.StartsWith("NO", riga.Cell(colonne["Contattabilità"]).GetString(), StringComparison.Ordinal);
    }
}
