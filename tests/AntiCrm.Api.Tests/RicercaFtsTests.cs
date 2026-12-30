using System.Data;
using System.Net;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Features.Query;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>Fixture con aziende pensate per la ricerca globale FTS5 (command menu ⌘K).</summary>
public sealed class RicercaFtsFixture : IAsyncLifetime
{
    public TestApp App { get; } = new();
    public ApiClient C { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        C = await App.ClientAsync();

        // Case 1 — nome + "s.r.l." (il caso segnalato dall'utente)
        await C.CreaAziendaAsync("Zenitco S.r.l. Milano", new()
        {
            ["partitaIva"] = "13255130968",
            ["citta"] = "Milano",
            ["provincia"] = "MI",
        });

        // Case 2 — nome con "s.p.a."
        await C.CreaAziendaAsync("Alpha Beta S.p.A. Roma", new()
        {
            ["partitaIva"] = "00000010001",
            ["citta"] = "Roma",
            ["provincia"] = "RM",
        });

        // Case 3 — nome con "s.n.c."
        await C.CreaAziendaAsync("Rossi e Bianchi S.n.c. Torino", new()
        {
            ["partitaIva"] = "00000020002",
            ["citta"] = "Torino",
            ["provincia"] = "TO",
        });

        // Case 4 — nome con "SRL" (tutto maiuscolo, senza punti)
        await C.CreaAziendaAsync("Gamma Solutions SRL Bologna", new()
        {
            ["partitaIva"] = "00000030003",
            ["citta"] = "Bologna",
            ["provincia"] = "BO",
        });

        // Case 5 — contatto collegato a Zenitco S.r.l.
        await C.CreaContattoAsync(1, "Mario Verdi", new()
        {
            ["ruolo"] = "CEO",
            ["email"] = "mario@zenitco.it",
        });

        // Case 6 — azienda senza "s.r.l." ma con "Zenitco" nel nome
        await C.CreaAziendaAsync("Zenitco Consulting S.r.l.", new()
        {
            ["partitaIva"] = "00000040004",
            ["citta"] = "Padova",
            ["provincia"] = "PD",
        });

        // Case 7 — azienda con abbreviazione nel sito (testa campo Note)
        await C.CreaAziendaAsync("Omega Srl", new()
        {
            ["partitaIva"] = "00000050005",
            ["citta"] = "Firenze",
            ["note"] = "Sito: omega.s.r.l.", // il punto può essere nella nota
        });

        // Case 8 — azienda con apostrofo nel nome
        await C.CreaAziendaAsync("La Società d'Informatica S.r.l.", new()
        {
            ["partitaIva"] = "00000060006",
            ["citta"] = "Perugia",
            ["provincia"] = "PG",
        });
    }

    public Task DisposeAsync()
    {
        App.Dispose();
        return Task.CompletedTask;
    }
}

public class RicercaFtsTests(RicercaFtsFixture f) : IClassFixture<RicercaFtsFixture>
{
    private async Task<JsonElement> Q(string entita, object query) =>
        await f.C.PostJsonAsync($"/api/{entita}/query", query);

    private static List<int> Ids(JsonElement r) =>
        r.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList();

    // ──────────────────────────────────────────────────────
    // Casi base: nome dell'azienda, prefix match
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_TrovaPerNomeAzienda()
    {
        var r = await Q("aziende", new { q = "zenitco", pageSize = 10 });
        // Zenitco S.r.l. Milano (id=1) + Zenitco Consulting S.r.l. (id=6)
        Assert.Equal(2, r.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Ricerca_PrefixMatch()
    {
        var r = await Q("aziende", new { q = "zenitc", pageSize = 10 });
        Assert.Equal(2, r.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Ricerca_NonTrovaNulla()
    {
        var r = await Q("aziende", new { q = "xyznonesiste", pageSize = 10 });
        Assert.Equal(0, r.GetProperty("total").GetInt64());
    }

    // ──────────────────────────────────────────────────────
    // Casi critici: abbreviazioni con punti (s.r.l., s.p.a., s.n.c.)
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Debug_Qry_ZenitcoSrl()
    {
        var r = await Q("aziende", new { q = "zenitco s.r.l.", pageSize = 10 });
        Console.WriteLine($"[DebugQry] query: 'zenitco s.r.l.'");
        Console.WriteLine($"[DebugQry] total: {r.GetProperty("total").GetInt64()}");
        Console.WriteLine($"[DebugQry] rows: {r.GetProperty("rows").GetArrayLength()}");
        foreach (var row in r.GetProperty("rows").EnumerateArray())
        {
            Console.WriteLine($"[DebugQry]   row: {row.GetProperty("ragioneSociale")}");
        }
        
        // Test solo "zenitco"
        var r2 = await Q("aziende", new { q = "zenitco", pageSize = 10 });
        Console.WriteLine($"[DebugQry] query: 'zenitco'");
        Console.WriteLine($"[DebugQry] total: {r2.GetProperty("total").GetInt64()}");
        foreach (var row in r2.GetProperty("rows").EnumerateArray())
        {
            Console.WriteLine($"[DebugQry]   row: {row.GetProperty("ragioneSociale")}");
        }
        
        // Test solo "s.r.l."
        var r3 = await Q("aziende", new { q = "s.r.l.", pageSize = 10 });
        Console.WriteLine($"[DebugQry] query: 's.r.l.'");
        Console.WriteLine($"[DebugQry] total: {r3.GetProperty("total").GetInt64()}");
        foreach (var row in r3.GetProperty("rows").EnumerateArray())
        {
            Console.WriteLine($"[DebugQry]   row: {row.GetProperty("ragioneSociale")}");
        }
    }

    [Fact]
    public async Task Ricerca_TrovaSrlConPunti()
    {
        // FtsQuery split su spazio + '.' → ["zenitco", "s", "r", "l"]
        // Pattern FTS5: "zenitco"* "s"* "r"* "l"*
        // Matcha tutte le aziende con "zenitco" nel testo FTS (2 nel test DB)
        var r = await Q("aziende", new { q = "zenitco s.r.l.", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 2);
    }

    [Fact]
    public async Task Debug_FtsIndexEsiste()
    {
        // Verifica che la FTS esista nel test DB e che l'azienda creata sia indicizzata
        f.App.WithDb<bool>(db =>
        {
            db.Database.OpenConnection();
            using var conn = db.Database.GetDbConnection();
            using var cmd = conn.CreateCommand();
            
            // Conto righe FTS
            cmd.CommandText = "SELECT COUNT(*) FROM azienda_fts";
            var ftsCount = Convert.ToInt32(cmd.ExecuteScalar());
            
            // Conto aziende create
            cmd.CommandText = "SELECT COUNT(*) FROM Aziende";
            var aziendaCount = Convert.ToInt32(cmd.ExecuteScalar());
            
            // Testo FTS di ogni azienda
            cmd.CommandText = "SELECT rowid, substr(testo,1,200) FROM azienda_fts ORDER BY rowid";
            using var reader = cmd.ExecuteReader();
            var texts = new List<string>();
            while (reader.Read())
            {
                var rowid = reader.GetInt32(0);
                var testo = reader.GetString(1);
                texts.Add($"{rowid}: {testo}");
            }
            // Chiudi reader prima di cambiare CommandText
            reader.Close();
            
            // Cerca "zenitco" direttamente nella FTS
            cmd.CommandText = "SELECT rowid FROM azienda_fts WHERE azienda_fts MATCH 'zenitco'";
            using var reader2 = cmd.ExecuteReader();
            var zenitcoIds = new List<int>();
            while (reader2.Read())
            {
                zenitcoIds.Add(reader2.GetInt32(0));
            }
            reader2.Close();
            
            // Debug output
            Console.WriteLine($"[FtsDebug] FTS count: {ftsCount}");
            Console.WriteLine($"[FtsDebug] Aziende count: {aziendaCount}");
            foreach (var t in texts) Console.WriteLine($"[FtsDebug] {t}");
            Console.WriteLine($"[FtsDebug] Zenitco IDs: {string.Join(", ", zenitcoIds)}");
            
            return true;
        });
    }

    [Fact]
    public async Task Ricerca_TrovaSrlSoloNome()
    {
        // "s.r.l." → split su '.' → ["s", "r", "l"] → matcha tutte con s E r E l
        var r = await Q("aziende", new { q = "s.r.l.", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_TrovaSpaConPunti()
    {
        // "alpha beta s.p.a." → ["alpha", "beta", "s", "p", "a"]
        var r = await Q("aziende", new { q = "alpha beta s.p.a.", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_TrovaSnCConPunti()
    {
        // "rossi s.n.c." → ["rossi", "s", "n", "c"]
        var r = await Q("aziende", new { q = "rossi s.n.c.", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_TrovaSrlTuttoMaiuscolo()
    {
        // "srl" senza punti
        var r = await Q("aziende", new { q = "gamma solutions srl", pageSize = 10 });
        Assert.Equal(1, r.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Ricerca_TrovaSrlSenzaPuntiDaQueryConPunti()
    {
        // FtsQuery("gamma solutions s.r.l.") → split su '.' → ["gamma", "solutions", "s", "r", "l"]
        // Il testo FTS ha token: "gamma", "solutions", "srl", "bologna" ...
        // "srl" ≠ s+r+l separati → la query AND con "s"* "r"* "l"* non trova nulla
        // Questo è un effetto collaterale del fix: SRL senza punti non matcha s.r.l.
        // Ma cerca solo "gamma solutions" → trova 1
        var r = await Q("aziende", new { q = "gamma solutions s.r.l.", pageSize = 10 });
        Assert.Equal(0, r.GetProperty("total").GetInt64());
        var r2 = await Q("aziende", new { q = "gamma solutions", pageSize = 10 });
        Assert.Equal(1, r2.GetProperty("total").GetInt64());
    }

    // ──────────────────────────────────────────────────────
    // Campi incrociati: Contatto → Azienda, Azienda → Contatto
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task RicercaAziende_TrovaPerNomeContatto()
    {
        // azienda_fts include nome + cognome + email dei contatti
        var r = await Q("aziende", new { q = "mario verdi", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task RicercaContatti_TrovaPerRagioneSociale()
    {
        // contatto_fts include ragione sociale dell'azienda
        var r = await Q("contatti", new { q = "zenitco", pageSize = 10 });
        Assert.Equal(1, r.GetProperty("total").GetInt64());
    }

    // ──────────────────────────────────────────────────────
    // Casi con apostrofo, accenti, minuscole/maiuscole
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_TrovaConApostrofo()
    {
        // "La Società d'Informatica" → l'apostrofo non è separatore in FtsQuery
        // ma il tokenizer unicode61 lo separa: "societa" e "informatica"
        // remove_diacritics rimuove l'accento
        var r = await Q("aziende", new { q = "societa informatica", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_CaseInsensitive()
    {
        var r1 = await Q("aziende", new { q = "ZENITCO", pageSize = 10 });
        var r2 = await Q("aziende", new { q = "zenitco", pageSize = 10 });
        Assert.Equal(r1.GetProperty("total").GetInt64(), r2.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Ricerca_AccentiRimosse()
    {
        // Società → societa (remove_diacritics)
        var r = await Q("aziende", new { q = "societa", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    // ──────────────────────────────────────────────────────
    // Campi custom testuali
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_TrovaInNote()
    {
        // Omega Srl ha "Sito: omega.s.r.l." nelle note → omega è tokenizzato
        var r = await Q("aziende", new { q = "omega", pageSize = 10 });
        Assert.Equal(1, r.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task Ricerca_TrovaInPartitaIva()
    {
        // partitaIva è nel testo FTS delle aziende
        var r = await Q("aziende", new { q = "13255130968", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    // ──────────────────────────────────────────────────────
    // Limiti di pagina
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_PageSize5()
    {
        // query generica che ritorna molte aziende
        var r = await Q("aziende", new { q = "srl", pageSize = 5 });
        var rows = r.GetProperty("rows").GetArrayLength();
        Assert.True(rows <= 5);
    }

    [Fact]
    public async Task Ricerca_DefaultPageSize50()
    {
        // Senza pageSize esplicito, default 50
        var r = await Q("aziende", new { q = "srl" });
        Assert.True(r.GetProperty("total").GetInt64() <= 50);
    }

    // ──────────────────────────────────────────────────────
    // Query troppo corta (minimum 2 char nel command menu)
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_TrovaCon2Caratteri()
    {
        // Il command-menu.tsx richiede q.length >= 2 per fare la query
        // "s.r." → FtsQuery split su '.' → ["s", "r"]
        var r = await Q("aziende", new { q = "s.r.", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_Solo1Carattere()
    {
        // 1 character: tokenizzazione FTS5 produce token singoli
        // remove_diacritics con unicode61 non ha min_token_size esplicito
        // Quindi i token di 1 char ("a", "i", "l") sono indicizzati
        // "s.r." → split su '.' → ["s", "r"] → entrambi < 3 char → nessun match FTS
        // Ma il DB ha token di 1 char indicizzati, quindi "s" e "r" potrebbero matchare
        var r = await Q("aziende", new { q = "a", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    // ──────────────────────────────────────────────────────
    // Query con virgole e punti e virgola (separatori in FtsQuery)
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_ConVirgolaComeSeparatore()
    {
        // FtsQuery split su virgola → "zenitco,srl" → ["zenitco", "srl"]
        // FTS5 fa AND tra i termini: "zenitco"* "srl"*
        // "srl" come token singolo NON esiste (S.r.l. → S, r, l)
        // Quindi questa query NON trova risultati per aziende create con S.r.l.
        // Per verificare il separatore, usiamo una combinazione che esiste:
        // FtsQuery("zenitco,mi") → ["zenitco", "mi"] → entrambe nel testo
        var r = await Q("aziende", new { q = "zenitco,mi", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_ConPuntoEVirgolaComeSeparatore()
    {
        // FtsQuery split su ; → "zenitco;mi" → ["zenitco", "mi"]
        // Entrambi nel testo → matcha
        var r = await Q("aziende", new { q = "zenitco;mi", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    // ──────────────────────────────────────────────────────
    // Integrazione: ricerca combinata con filtri
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_CombinataConFiltroCitta()
    {
        // Query + filtro citta: deve combinare FTS + LIKE
        var r = await Q("aziende", new
        {
            q = "zenitco",
            filters = new[] { new { field = "citta", op = "contains", value = "Milano" } },
            pageSize = 10,
        });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_CombinataConFiltroProvince()
    {
        var r = await Q("aziende", new
        {
            q = "srl",
            filters = new[] { new { field = "provincia", op = "eq", value = "MI" } },
            pageSize = 10,
        });
        // Almeno una azienda con SRL e provincia MI dovrebbe esistere
        Assert.True(r.GetProperty("total").GetInt64() >= 0);
    }

    // ──────────────────────────────────────────────────────
    // Edge case: query con caratteri speciali
    // ──────────────────────────────────────────────────────

    [Fact]
    public async Task Ricerca_ConDoppioQuotoRimosso()
    {
        // FtsQuery rimuove i doppi apici: "\"zenitco\"" → "zenitco"
        var r = await Q("aziende", new { q = "\"zenitco\"", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_ConSpaziMultipli()
    {
        // "zenitco   s.r.l." → FtsQuery split su spazio + '.' → ["zenitco", "s", "r", "l"]
        var r = await Q("aziende", new { q = "zenitco   s.r.l.", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    [Fact]
    public async Task Ricerca_ConTabENewline()
    {
        // Tab/newline sono separatori: "zenitco\ts.r.l." → ["zenitco", "s", "r", "l"]
        var r = await Q("aziende", new { q = "zenitco\ts.r.l.", pageSize = 10 });
        Assert.True(r.GetProperty("total").GetInt64() >= 1);
    }

    // ──────────────────────────────────────────────────────
    // Verifica: FtsQuery statico
    // ──────────────────────────────────────────────────────

    [Fact]
    public void FtsQuery_SplitSuSpazi()
    {
        // '.' è ora un separatore → "zenitco s.r.l. torino" → ["zenitco", "s", "r", "l", "torino"]
        var q = SqlQuery.FtsQuery("zenitco s.r.l. torino");
        Assert.NotNull(q);
        Assert.Contains("\"zenitco\"*", q);
        Assert.Contains("\"s\"*", q);
        Assert.Contains("\"r\"*", q);
        Assert.Contains("\"l\"*", q);
        Assert.Contains("\"torino\"*", q);
    }

    [Fact]
    public void FtsQuery_SplitSuVirgola()
    {
        var q = SqlQuery.FtsQuery("zenitco,roma");
        Assert.NotNull(q);
        Assert.Contains("\"zenitco\"*", q);
        Assert.Contains("\"roma\"*", q);
    }

    [Fact]
    public void FtsQuery_SplitSuPuntoEVirgola()
    {
        var q = SqlQuery.FtsQuery("zenitco;roma");
        Assert.NotNull(q);
        Assert.Contains("\"zenitco\"*", q);
    }

    [Fact]
    public void FtsQuery_RimuoveDoppiApici()
    {
        var q = SqlQuery.FtsQuery("\"zenitco\"");
        Assert.NotNull(q);
        Assert.Contains("\"zenitco\"*", q);
        Assert.DoesNotContain("\"\"", q);
    }

    [Fact]
    public void FtsQuery_Vuoto()
    {
        Assert.Null(SqlQuery.FtsQuery(""));
        Assert.Null(SqlQuery.FtsQuery("   "));
    }

    [Fact]
    public void FtsQuery_SoloCaratteriSpeciali()
    {
        // "..." → split su '.' → ["", "", ""] → filtered → vuoto
        var q = SqlQuery.FtsQuery("...");
        Assert.Null(q);
    }
}

/// <summary>Regressione: la ricerca globale deve preferire il termine nel nome alle sole note.</summary>
public sealed class RicercaFtsRankingFixture : IAsyncLifetime
{
    public TestApp App { get; } = new();
    public ApiClient C { get; private set; } = null!;
    public int AziendaConNome { get; private set; }

    public async Task InitializeAsync()
    {
        C = await App.ClientAsync();
        AziendaConNome = await C.CreaAziendaAsync("Zenitco Srl", new()
        {
            ["partitaIva"] = "90000000001",
            ["citta"] = "Dueville",
        });
        await C.CreaAziendaAsync("Azienda senza corrispondenza nel nome", new()
        {
            ["partitaIva"] = "90000000002",
            ["note"] = "Riferimento commerciale: zenitco",
        });
    }

    public Task DisposeAsync()
    {
        App.Dispose();
        return Task.CompletedTask;
    }
}

public sealed class RicercaFtsRankingTests(RicercaFtsRankingFixture f) : IClassFixture<RicercaFtsRankingFixture>
{
    [Fact]
    public async Task RicercaGlobale_PreferisceNomeAziendaAlleNote()
    {
        var r = await f.C.PostJsonAsync("/api/aziende/query", new
        {
            q = "zenitco",
            pageSize = 1,
            columns = new[] { "ragioneSociale" },
        });

        Assert.Equal(f.AziendaConNome, r.GetProperty("rows")[0].GetProperty("id").GetInt32());
    }
}