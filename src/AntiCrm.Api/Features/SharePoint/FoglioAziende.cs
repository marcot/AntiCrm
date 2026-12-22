using System.Globalization;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Query;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.SharePoint;

/// <summary>Una colonna del foglio pubblicato: intestazione, colonna del catalogo da cui viene e se è inclusa di partenza.</summary>
public sealed record ColonnaFoglio(string Id, string Intestazione, string ChiaveCatalogo, bool Predefinita = true);

public sealed record FoglioGenerato(byte[] Contenuto, int Righe, IReadOnlyList<string> Colonne);

public sealed record EsitoValidazioneFoglio(bool Valido, IReadOnlyList<string> Problemi);

/// <summary>
/// Il foglio pubblicato su SharePoint: lo stesso formato del file di import «FINALE-….xlsx». Un solo foglio,
/// «Tutte le aziende», una riga per Azienda con alcuni campi del solo Contatto principale. Le intestazioni sono quelle
/// che l'import riconosce da sé, così il foglio si può reimportare con la mappatura già suggerita. Valori, non formule.
/// </summary>
public static class FoglioAziende
{
    public const string NomeFoglio = "Tutte le aziende";
    public const string NomeLeggimi = "Leggimi";
    public const string NomeFilePredefinito = "AntiCRM-aziende.xlsx";
    private const int LimiteVociZip = 2000;
    private const long LimiteDecompresso = 200L * 1024 * 1024;

    /// <summary>Colonne fisse in ordine; seguono i campi custom delle Aziende e, in coda, la Chiave CRM.</summary>
    public static readonly IReadOnlyList<ColonnaFoglio> Fisse =
    [
        new("partitaIva", "Partita IVA", "partitaIva"),
        new("ragioneSociale", "Nome azienda", "ragioneSociale"),
        new("qualifica", "Qualifica", "qualifica"),
        new("fatturato", "fatturato", "fatturato"),
        new("sito", "Sito", "sito"),
        new("citta", "Citta", "citta"),
        new("provincia", "Provincia", "provincia"),
        new("regione", "Regione", "regione"),
        new("nazione", "Nazione", "nazione"),
        new("contatto", "Nome contatto target", "contattoPrincipale"),
        new("ruolo", "Ruolo", "contattoRuolo"),
        new("email", "Email", "contattoEmail"),
        new("esitoEmail", "Check email (Reacher)", "pubb.contattoEsitoEmail"),
        new("tipoEmail", "Tipo email", "pubb.contattoTipoEmail"),
        new("telefonoContatto", "Telefono", "pubb.contattoTelefono"),
        new("linkedInContatto", "LinkedIn", "pubb.contattoLinkedIn"),
        new("telefonoAzienda", "Telefono (azienda)", "telefono", false),
        new("confidenza", "Livello di confidenza", "confidenza"),
        new("fontePrincipale", "Fonte principale", "fontePrincipale"),
        new("note", "Note", "note"),
        new("linkedInAzienda", "pagina LinkedIn aziendale", "linkedInAzienda"),
    ];

    public static readonly ColonnaFoglio ChiaveCrm = new("crmKey", "Chiave CRM", "crmKey");

    private const string PrincipaleDi = "(SELECT c.{0} FROM Contatti c WHERE c.AziendaId = a.Id AND c.Principale = 1)";

    /// <summary>Il catalogo delle Aziende con in più i campi del Contatto principale che l'elenco non mostra.</summary>
    private static Catalogo ConContattoPrincipale(Catalogo basale)
    {
        Colonna Extra(string chiave, string etichetta, string campo) =>
            new($"pubb.{chiave}", etichetta, TipoColonna.Testo, string.Format(PrincipaleDi, campo), "Pubblicazione");
        return new Catalogo(
        [
            .. basale.Colonne,
            Extra("contattoEsitoEmail", "Esito verifica email", "EsitoVerificaEmail"),
            Extra("contattoTipoEmail", "Tipo email", "TipoEmail"),
            Extra("contattoTelefono", "Telefono contatto", "Telefono"),
            Extra("contattoLinkedIn", "LinkedIn contatto", "LinkedIn"),
        ], basale.ErroriCalcolati);
    }

    /// <summary>Tutte le colonne disponibili (per la configurazione): fisse, campi custom delle Aziende, Chiave CRM.</summary>
    public static async Task<IReadOnlyList<ColonnaFoglio>> DisponibiliAsync(AppDbContext db, CancellationToken ct)
    {
        var custom = await db.CampiCustom.Where(c => c.Attivo && c.Entita == EntitaTipo.Azienda)
            .OrderBy(c => c.Ordine).ThenBy(c => c.Id).ToListAsync(ct);
        return [.. Fisse, .. custom.Select(c => new ColonnaFoglio($"custom.{c.Chiave}", c.Etichetta, $"custom.{c.Chiave}")), ChiaveCrm];
    }

    /// <summary>La chiave CRM resta sempre: senza non si riconoscono le righe (la Partita IVA è facoltativa).</summary>
    public static IReadOnlyList<ColonnaFoglio> Scelte(IReadOnlyList<ColonnaFoglio> disponibili, IReadOnlyCollection<string>? escluse) =>
        [.. disponibili.Where(c => c.Id == ChiaveCrm.Id || (escluse is null ? c.Predefinita : !escluse.Contains(c.Id)))];

    private static readonly string[] ChiaveContattoBloccabili = ["contattoEmail", "pubb.contattoTelefono"];

    /// <summary>Aziende il cui Contatto principale non è contattabile, con il motivo del primo blocco.</summary>
    private static async Task<Dictionary<string, string>> BloccatiPerCrmKeyAsync(AppDbContext db, ChiaveBlackList hasher, CancellationToken ct)
    {
        var principali = await db.Aziende.AsNoTracking()
            .Select(a => new { a.CrmKey, Contatto = a.Contatti.Where(c => c.Principale).Select(c => (int?)c.Id).FirstOrDefault() })
            .Where(x => x.Contatto != null).ToListAsync(ct);
        var ids = principali.Select(x => x.Contatto!.Value).Distinct().ToArray();
        var esiti = await new ContattabilitaService(db, hasher).ValutaContattiAsync(ids, ct);
        return principali
            .Where(x => esiti.TryGetValue(x.Contatto!.Value, out var e) && !e.Contattabile)
            .ToDictionary(x => x.CrmKey, x => esiti[x.Contatto!.Value].Blocchi[0].Descrizione);
    }

    public static async Task<FoglioGenerato> GeneraAsync(AppDbContext db, ChiaveBlackList hasher, QueryService qs, IReadOnlyCollection<string>? escluse,
        DateTime ora, string? messaggioStato, CancellationToken ct)
    {
        var colonne = Scelte(await DisponibiliAsync(db, ct), escluse);
        var catalogo = ConContattoPrincipale(await qs.CatalogoAsync(EntitaTipo.Azienda, ct));
        // La chiave CRM serve a riconoscere la riga per la contattabilità, anche se la colonna non è tra quelle scelte.
        var chiavi = colonne.Select(c => c.ChiaveCatalogo).ToList();
        if (!chiavi.Contains(ChiaveCrm.ChiaveCatalogo)) chiavi.Add(ChiaveCrm.ChiaveCatalogo);
        var query = new EntityQuery { Columns = [.. chiavi], Sort = [new Ordinamento("crmKey", false)] };
        var sql = new SqlQuery(catalogo, EntitaTipo.Azienda, query, qs.Visibilita);
        var cols = sql.ColonneSelezionate();

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(NomeFoglio);
        for (var i = 0; i < colonne.Count; i++) ws.Cell(1, i + 1).Value = colonne[i].Intestazione;
        ws.Cell(1, colonne.Count + 1).Value = "Contattabilità";
        var testata = ws.Range(1, 1, 1, colonne.Count + 1);
        testata.Style.Font.Bold = true;
        testata.Style.Font.FontColor = XLColor.White;
        testata.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E78");

        var bloccati = await BloccatiPerCrmKeyAsync(db, hasher, ct);
        var riga = 1;
        await foreach (var r in qs.LeggiAsync(sql, cols, paged: false, ct).WithCancellation(ct))
        {
            riga++;
            // Un Contatto principale bloccato non riporta email e telefono: il foglio serve all'outreach.
            var motivo = r.GetValueOrDefault(ChiaveCrm.ChiaveCatalogo) is string crm && bloccati.TryGetValue(crm, out var m) ? m : null;
            ws.Cell(riga, colonne.Count + 1).Value = motivo is null ? "OK" : $"NO · {motivo}";
            for (var i = 0; i < colonne.Count; i++)
            {
                var cella = ws.Cell(riga, i + 1);
                if (motivo is not null && ChiaveContattoBloccabili.Contains(colonne[i].ChiaveCatalogo)) continue;
                var valore = r.GetValueOrDefault(colonne[i].ChiaveCatalogo);
                if (valore is null) continue;
                switch (cols[i].Tipo)
                {
                    case TipoColonna.Numero:
                        cella.Value = Convert.ToDouble(valore, CultureInfo.InvariantCulture);
                        break;
                    case TipoColonna.Data when valore is string giorno && DateTime.TryParseExact(giorno, "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var g):
                        cella.Value = g;
                        cella.Style.NumberFormat.Format = "dd/mm/yyyy";
                        break;
                    case TipoColonna.Booleano:
                        cella.Value = valore is true ? "Sì" : "No";
                        break;
                    default:
                        // Sempre testo: Partita IVA e chiavi mantengono gli zeri iniziali e nessuna cella diventa una formula.
                        cella.SetValue(Convert.ToString(valore, CultureInfo.InvariantCulture) ?? "");
                        cella.Style.NumberFormat.Format = "@";
                        break;
                }
            }
        }
        ws.Range(1, 1, Math.Max(riga, 2), colonne.Count).SetAutoFilter();
        ws.SheetView.FreezeRows(1);
        ws.Columns(1, colonne.Count).AdjustToContents(1, Math.Min(riga, 200), 8, 60);

        var leggimi = wb.AddWorksheet(NomeLeggimi);
        var roma = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(ora, DateTimeKind.Utc), Features.Export.ExportEndpoints.Roma);
        string[] righeLeggimi =
        [
            "Questo file è generato da AntiCRM: non modificarlo.",
            $"Ultimo aggiornamento riuscito: {roma:dd/MM/yyyy HH:mm} (ora italiana).",
            $"Aziende pubblicate: {riga - 1}.",
            "AntiCRM è la fonte dei dati: le modifiche fatte qui vengono sovrascritte alla pubblicazione successiva. Correggi i dati in AntiCRM.",
            messaggioStato ?? "",
        ];
        for (var i = 0; i < righeLeggimi.Length; i++) leggimi.Cell(i + 1, 1).Value = righeLeggimi[i];
        leggimi.Cell(1, 1).Style.Font.Bold = true;
        leggimi.Column(1).Width = 110;

        // Il foglio è una vista: celle protette, ma filtri e ordinamento restano utilizzabili.
        ws.Protect().AllowElement(XLSheetProtectionElements.AutoFilter).AllowElement(XLSheetProtectionElements.SelectLockedCells)
            .AllowElement(XLSheetProtectionElements.FormatColumns);
        leggimi.Protect();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new FoglioGenerato(ms.ToArray(), riga - 1, [.. colonne.Select(c => c.Intestazione)]);
    }

    private static string Norma(string? s) => KeyNormalizer.SenzaAccenti((s ?? "").Trim().ToLowerInvariant())
        .Replace('_', ' ').Replace("(", "").Replace(")", "");

    /// <summary>
    /// Un file esistente si usa come destinazione solo se ha il formato previsto: un `.xlsx` col foglio «Tutte le aziende»,
    /// con il nome dell'azienda e almeno la Partita IVA o la Chiave CRM. Altrimenti non si sovrascrive mai.
    /// </summary>
    public static EsitoValidazioneFoglio Valida(byte[] contenuto)
    {
        var problemi = new List<string>();
        try
        {
            // Un .xlsx è uno zip: prima di aprirlo si controlla che non si espanda oltre il ragionevole (file «bomba»).
            using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(contenuto), System.IO.Compression.ZipArchiveMode.Read))
                if (zip.Entries.Count > LimiteVociZip || zip.Entries.Sum(e => e.Length) > LimiteDecompresso)
                    return new(false, ["Il file è troppo grande una volta decompresso"]);
            using var wb = new XLWorkbook(new MemoryStream(contenuto));
            if (!wb.TryGetWorksheet(NomeFoglio, out var ws))
                return new(false, [$"Manca il foglio «{NomeFoglio}»"]);
            var intestazioni = ws.Row(1).CellsUsed().Select(c => Norma(c.GetString())).ToHashSet();
            if (intestazioni.Count == 0) problemi.Add("La prima riga non ha intestazioni");
            if (!intestazioni.Contains("nome azienda") && !intestazioni.Contains("ragione sociale"))
                problemi.Add("Manca la colonna «Nome azienda»");
            if (!intestazioni.Contains("partita iva") && !intestazioni.Contains("chiave crm"))
                problemi.Add("Manca la colonna «Partita IVA» o «Chiave CRM»");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(false, ["Il file non è un foglio Excel (.xlsx) valido"]);
        }
        return new(problemi.Count == 0, problemi);
    }
}
