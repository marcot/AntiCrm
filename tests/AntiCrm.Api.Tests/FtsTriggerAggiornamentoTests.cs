using AntiCrm.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Tests;

/// <summary>
/// I trigger FTS di aggiornamento scattano solo se cambia una colonna del testo indicizzato: la ricerca resta
/// allineata per ogni colonna rilevante e un UPDATE che non ne tocca nessuna non riscrive gli indici.
/// </summary>
public class FtsTriggerAggiornamentoTests(TestApp app) : ApiTest(app)
{
    private static string Token() => "zz" + Guid.NewGuid().ToString("N")[..12];

    private int Trova(string tabella, string token) => App.WithDb(db =>
        db.Database.SqlQueryRaw<int>($"SELECT rowid AS Value FROM {tabella} WHERE {tabella} MATCH '{token}'").ToList().Count);

    private void Sql(string sql) => App.WithDb(db => db.Database.ExecuteSqlRaw(sql));

    private async Task<(int azienda, int contatto, string cognome)> CreaCoppiaAsync()
    {
        var c = await App.ClientAsync();
        var t = Token();
        var azienda = await c.CreaAziendaAsync($"Azienda {t}");
        var cognome = Token();
        var contatto = await c.CreaContattoAsync(azienda, $"Mario {cognome}");
        return (azienda, contatto, cognome);
    }

    [Fact]
    public async Task ColonneAzienda_AggiornanoLeVociDiAziendaEDeiSuoiContatti()
    {
        var (azienda, contatto, _) = await CreaCoppiaAsync();
        var nuovo = Token();
        Sql($"UPDATE Aziende SET RagioneSociale = 'Rinominata {nuovo}' WHERE Id = {azienda}");
        // La ragione sociale è nel testo dell'azienda e in quello di ogni suo contatto.
        Assert.Equal(1, Trova("azienda_fts", nuovo));
        Assert.Equal(1, Trova("contatto_fts", nuovo));

        var citta = Token();
        Sql($"UPDATE Aziende SET Citta = '{citta}' WHERE Id = {azienda}");
        Assert.Equal(1, Trova("azienda_fts", citta));
        Assert.Equal(0, Trova("contatto_fts", citta)); // la città non entra nel testo dei contatti
        Assert.True(contatto > 0);
    }

    [Fact]
    public async Task ColonneContatto_AggiornanoLeVociDelContattoEDellAzienda()
    {
        var (azienda, contatto, _) = await CreaCoppiaAsync();
        var email = Token();
        Sql($"UPDATE Contatti SET Email = '{email}@example.com' WHERE Id = {contatto}");
        Assert.Equal(1, Trova("contatto_fts", email));
        Assert.Equal(1, Trova("azienda_fts", email)); // l'email dei contatti è nel testo dell'azienda

        var note = Token();
        Sql($"UPDATE Contatti SET Note = '{note}' WHERE Id = {contatto}");
        Assert.Equal(1, Trova("contatto_fts", note));
        Assert.Equal(0, Trova("azienda_fts", note)); // le note del contatto no
        Assert.True(azienda > 0);
    }

    [Fact]
    public async Task SpostareUnContatto_AggiornaSiaLaVecchiaSiaLaNuovaAzienda()
    {
        var (vecchia, contatto, cognome) = await CreaCoppiaAsync();
        var c = await App.ClientAsync();
        var nuova = await c.CreaAziendaAsync($"Destinazione {Token()}");
        Assert.Equal(1, Trova("azienda_fts", cognome));

        Sql($"UPDATE Contatti SET AziendaId = {nuova} WHERE Id = {contatto}");

        Assert.Equal(1, Trova("azienda_fts", cognome)); // ora solo la nuova azienda lo contiene
        var inVecchia = App.WithDb(db => db.Database
            .SqlQueryRaw<int>($"SELECT rowid AS Value FROM azienda_fts WHERE azienda_fts MATCH '{cognome}'").ToList());
        Assert.Equal([nuova], inVecchia);
        Assert.NotEqual(vecchia, nuova);
    }

    [Fact]
    public async Task UpdateSenzaColonneIndicizzate_NonRiscriveGliIndici()
    {
        var (azienda, contatto, _) = await CreaCoppiaAsync();
        var sentinella = Token();
        Sql($"UPDATE azienda_fts SET testo = '{sentinella}' WHERE rowid = {azienda}");
        Sql($"UPDATE contatto_fts SET testo = '{sentinella}' WHERE rowid = {contatto}");

        // Colonne che non entrano in nessun testo: versione, esiti di verifica, flag.
        Sql($"UPDATE Aziende SET Version = Version + 1, Fatturato = 123 WHERE Id = {azienda}");
        Sql($"UPDATE Contatti SET Version = Version + 1, EsitoVerificaEmail = 'safe', ConfidenzaEmail = 90, Principale = 1 WHERE Id = {contatto}");

        Assert.Equal(2, Trova("azienda_fts", sentinella) + Trova("contatto_fts", sentinella));

        // Una colonna indicizzata ripristina invece il testo vero.
        Sql($"UPDATE Contatti SET Cognome = 'Verdi' WHERE Id = {contatto}");
        Assert.Equal(0, Trova("contatto_fts", sentinella));
    }
}
