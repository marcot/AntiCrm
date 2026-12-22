using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Report;

public sealed record NodoReport(string Tipo, int? OggettoId);
public sealed record JoinReport(string Id, string Da, int? RelazioneId, string? Core, bool Inversa, bool Opzionale);
/// <summary>
/// Campo di un report. <see cref="SoloData"/> vale solo nel raggruppamento di un campo Data o Data/ora: i valori si
/// raggruppano per giorno (fuso locale), ignorando l'orario; il gruppo mostra la sola data.
/// </summary>
public sealed record CampoReport(string Istanza, string Campo, bool SoloData = false);
/// <summary>
/// Filtro su un campo. <see cref="Logica"/> lo lega al filtro precedente: «and» (default) oppure «or»; sul primo filtro
/// non conta. Come in SQL, l'AND si valuta prima dell'OR: A AND B OR C è (A AND B) OR C.
/// </summary>
public sealed record FiltroReport(string Istanza, string Campo, string Op, System.Text.Json.JsonElement? Valore, string? Logica = null);
/// <summary>Ordine su un campo raggruppato, oppure, se <see cref="Misura"/> è valorizzato, sulla misura con quell'indice.</summary>
public sealed record OrdineReport(string? Istanza, string? Campo, bool Desc, int? Misura = null);
/// <summary>Condizione su una misura di un report aggregato (HAVING): <see cref="Misura"/> è l'indice in <c>Misure</c>, per esempio «Conteggio &gt; 1».</summary>
public sealed record CondizioneMisuraReport(int Misura, string Op, System.Text.Json.JsonElement? Valore);
public sealed record DefinizioneReport
{
    public NodoReport Radice { get; init; } = new("azienda", null);
    public List<JoinReport> Join { get; init; } = [];
    public List<CampoReport> Colonne { get; init; } = [];
    public List<FiltroReport> Filtri { get; init; } = [];
    public List<OrdineReport> Ordinamento { get; init; } = [];
    /// <summary>Campi per cui raggruppare (come GROUP BY). Con raggruppamenti o misure le colonne sono questi campi e le misure.</summary>
    public List<CampoReport> Raggruppamento { get; init; } = [];
    /// <summary>Ordine visualizzato dei campi raggruppati e delle misure; le definizioni precedenti usano l'ordine predefinito.</summary>
    public List<CampoReport> OrdineRisultato { get; init; } = [];
    /// <summary>Misure aggregate: COUNT, SUM, AVG, MIN, MAX. Senza raggruppamento danno un solo totale.</summary>
    public List<MisuraReport> Misure { get; init; } = [];
    /// <summary>Condizioni sulle misure (HAVING), in AND: tengono solo i gruppi che le soddisfano. Solo con raggruppamento o misure.</summary>
    public List<CondizioneMisuraReport> Condizioni { get; init; } = [];
}
/// <summary>Misura di un report aggregato: funzione e, tranne per il conteggio di righe, il campo.</summary>
public sealed record MisuraReport(string Funzione, string? Istanza = null, string? Campo = null);
/// <summary>Ancora: «Azienda» per la Ragione sociale di un'Azienda, «Contatto» per il Nome di un Contatto; la UI ne fa un link al record.</summary>
public sealed record ColonnaReport(string Istanza, string Campo, string Etichetta, string Tipo, string? Ancora = null,
    /// <summary>Chiave in IdRighe dell'id a cui punta il link; se manca è l'istanza della colonna.</summary>
    string? ChiaveAncora = null,
    /// <summary>Oggetto custom dell'istanza della colonna (null per Azienda e Contatto).</summary>
    int? OggettoId = null);
/// <summary>Righe e, per ogni riga, l'id dei record Azienda e Contatto presenti (chiave: id dell'istanza).</summary>
public sealed record RisultatoReport(long Total, IReadOnlyList<ColonnaReport> Colonne, IReadOnlyList<object?[]> Righe,
    IReadOnlyList<IReadOnlyDictionary<string, long>>? IdRighe = null);

internal sealed record IstanzaReport(string Id, NodoReport Tipo, string Alias, string? QualificaAlias, Catalogo Catalogo);
internal sealed record CampoSql(IstanzaReport Istanza, Colonna Colonna, string Sql)
{
    /// <summary>Chiave del GROUP BY: i campi di testo si raggruppano senza distinguere maiuscole e minuscole.</summary>
    public string Chiave => Colonna.IsTesto ? $"({Sql}) COLLATE NOCASE" : Sql;

    /// <summary>Valore mostrato per il gruppo: per il testo una sola grafia fra quelle del gruppo, sempre la stessa.</summary>
    public string Valore => Colonna.IsTesto ? $"MIN({Sql})" : Sql;
}

public sealed class ReportService(AppDbContext db, AppSettings settings, IVisibilitaContext vis)
{
    private const int MaxColonne = 20;
    private const int MaxExport = 10_000;
    /// <summary>Misura speciale: numero totale dei Contatti dell'Azienda, non toccato dai filtri del report.</summary>
    public const string MisuraContattiAzienda = "contattiAzienda";

    public async Task<RisultatoReport> EseguiAsync(DefinizioneReport spec, int pagina, int? maxExport, CancellationToken ct, int perPagina = 50)
    {
        var plan = await CompilaAsync(spec, ct);
        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = settings.DbPath, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await conn.OpenAsync(ct);
        await SqlitePragmas.ApplicaAsync(conn, ct);
        using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
        time.CancelAfter(TimeSpan.FromSeconds(20));
        if (plan.Aggregato) return await NomiUtentiAsync(await AggregaAsync(plan, conn, time.Token, pagina, maxExport, perPagina,
            spec.OrdineRisultato ?? []), ct);
        await using var count = Command(conn, $"SELECT count(*) {plan.From} {plan.Where}", plan.Parametri);
        var total = Convert.ToInt64(await count.ExecuteScalarAsync(time.Token), CultureInfo.InvariantCulture);
        if (maxExport is { } cap && total > cap) throw new QueryException($"Il report ha {total} righe: limite per questo formato {cap}. Aggiungi un filtro");
        var size = maxExport ?? PageSize(perPagina);
        var offset = maxExport is null ? (Math.Clamp(pagina, 1, 100_000) - 1) * size : 0;
        var selezioni = plan.Campi.Select((c, i) => $"{c.Sql} AS \"f{i}\"")
            .Concat(plan.Ancore.Select((a, k) => $"{a.Sql} AS \"a{k}\""));
        var sql = $"SELECT {string.Join(", ", selezioni)} {plan.From} {plan.Where} {plan.Order} LIMIT {size} OFFSET {offset}";
        var righe = new List<object?[]>();
        var idRighe = new List<IReadOnlyDictionary<string, long>>();
        await using var cmd = Command(conn, sql, plan.Parametri);
        await using var reader = await cmd.ExecuteReaderAsync(time.Token);
        while (await reader.ReadAsync(time.Token))
        {
            var row = new object?[plan.Campi.Count];
            for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            righe.Add(row);
            var ids = new Dictionary<string, long>();
            for (var k = 0; k < plan.Ancore.Count; k++)
                if (!reader.IsDBNull(row.Length + k)) ids[plan.Ancore[k].Chiave] = reader.GetInt64(row.Length + k);
            idRighe.Add(ids);
        }
        return await NomiUtentiAsync(new RisultatoReport(total, plan.Campi.Select(c => new ColonnaReport(c.Istanza.Id, c.Colonna.Key,
            c.Colonna.Label, c.Colonna.Tipo.ToString(), Ancora(c) ?? (EPrincipale(c) ? "Contatto" : null),
            EPrincipale(c) ? ChiavePrincipale(c) : null, c.Istanza.Tipo.Tipo == "oggetto" ? c.Istanza.Tipo.OggettoId : null)).ToList(), righe, idRighe), ct);
    }

    /// <summary>
    /// Le colonne Utente (Inserito da, Aggiornato da) mostrano il nome, non la chiave: stessa regola dell'export delle liste
    /// (nome visualizzato, o l'email se manca). Un id non più presente resta com'è.
    /// </summary>
    private async Task<RisultatoReport> NomiUtentiAsync(RisultatoReport r, CancellationToken ct)
    {
        var indiciUtente = r.Colonne.Select((c, i) => (c, i)).Where(x => x.c.Tipo == TipoColonna.Utente.ToString()).Select(x => x.i).ToList();
        if (indiciUtente.Count == 0 || r.Righe.Count == 0) return r;
        var ids = r.Righe.SelectMany(row => indiciUtente.Select(i => row[i]))
            .Where(v => v is not null).Select(v => v!.ToString()!).Distinct().ToList();
        var utenti = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.NomeVisualizzato, u.Email }).ToListAsync(ct);
        var nomi = utenti.ToDictionary(u => u.Id, u => u.NomeVisualizzato == "" ? u.Email! : u.NomeVisualizzato);
        var righe = r.Righe.Select(row =>
        {
            var copia = (object?[])row.Clone();
            foreach (var i in indiciUtente)
                if (copia[i] is { } id) copia[i] = nomi.GetValueOrDefault(id.ToString()!, id.ToString());
            return copia;
        }).ToList();
        return r with { Righe = righe };
    }

    /// <summary>Report aggregato: GROUP BY sui campi raggruppati, una riga per gruppo; senza raggruppamento, un solo totale.</summary>
    private static async Task<RisultatoReport> AggregaAsync(Piano plan, SqliteConnection conn, CancellationToken ct, int pagina, int? maxExport, int perPagina,
        IReadOnlyList<CampoReport> ordineRisultato)
    {
        var gruppi = plan.Gruppi ?? [];
        var misure = plan.Misure ?? [];
        // Ragione sociale e Nome raggruppati restano link al record: per ogni istanza ancorata si legge un id del gruppo
        // (MIN dell'Id: i gruppi per ragione sociale e Partita IVA coincidono con un solo record).
        var ancore = gruppi.Where(g => Ancora(g) is not null).Select(g => (Chiave: g.Istanza.Id, Alias: g.Istanza.Alias)).Distinct().ToList();
        var selezione = string.Join(", ", gruppi.Select((g, i) => $"{g.Valore} AS \"g{i}\"").Concat(misure.Select((m, i) => $"{m.Sql} AS \"m{i}\""))
            .Concat(ancore.Select((a, k) => $"MIN({a.Alias}.Id) AS \"a{k}\"")));
        var baseSql = $"SELECT {selezione} {plan.From} {plan.Where}" + (gruppi.Count > 0 ? $" GROUP BY {string.Join(", ", gruppi.Select(g => g.Chiave))}" : "")
            + (plan.Having == "" ? "" : $" {plan.Having}");
        await using var count = Command(conn, $"SELECT count(*) FROM ({baseSql})", plan.Parametri);
        var total = Convert.ToInt64(await count.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        if (maxExport is { } cap && total > cap) throw new QueryException($"Il report ha {total} righe: limite per questo formato {cap}. Aggiungi un filtro");
        var size = maxExport ?? PageSize(perPagina);
        var offset = maxExport is null ? (Math.Clamp(pagina, 1, 100_000) - 1) * size : 0;
        await using var cmd = Command(conn, $"{baseSql} {plan.Order} LIMIT {size} OFFSET {offset}", plan.Parametri);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var righe = new List<object?[]>();
        var idRighe = new List<IReadOnlyDictionary<string, long>>();
        while (await reader.ReadAsync(ct))
        {
            var riga = new object?[gruppi.Count + misure.Count];
            for (var i = 0; i < riga.Length; i++) riga[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            righe.Add(riga);
            var ids = new Dictionary<string, long>();
            for (var k = 0; k < ancore.Count; k++)
                if (!reader.IsDBNull(riga.Length + k)) ids[ancore[k].Chiave] = reader.GetInt64(riga.Length + k);
            idRighe.Add(ids);
        }
        var colonne = gruppi.Select(g => new ColonnaReport(g.Istanza.Id, g.Colonna.Key, g.Colonna.Label, g.Colonna.Tipo.ToString(), Ancora(g)))
            .Concat(misure.Select((m, i) => new ColonnaReport("misura", $"m{i}", m.Etichetta, TipoColonna.Numero.ToString())))
            .ToList();
        var indici = new List<int>();
        foreach (var campo in ordineRisultato)
        {
            var indice = colonne.FindIndex(c => c.Istanza == campo.Istanza && c.Campo == campo.Campo);
            if (indice >= 0 && !indici.Contains(indice)) indici.Add(indice);
        }
        indici.AddRange(Enumerable.Range(0, colonne.Count).Where(i => !indici.Contains(i)));
        var colonneOrdinate = indici.Select(i => colonne[i]).ToList();
        var righeOrdinate = righe.Select(riga => indici.Select(i => riga[i]).ToArray()).ToList();
        return new RisultatoReport(total, colonneOrdinate, righeOrdinate, ancore.Count == 0 ? null : idRighe);
    }

    private static SqliteCommand Command(SqliteConnection conn, string sql, IReadOnlyList<(string Name, object Value)> parameters)
    {
        var cmd = conn.CreateCommand(); cmd.CommandText = sql; cmd.CommandTimeout = 20;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    private sealed record Piano(string From, string Where, string Order, List<CampoSql> Campi, List<(string Name, object Value)> Parametri,
        List<(string Chiave, string Sql)> Ancore, List<CampoSql>? Gruppi = null, List<MisuraSql>? Misure = null, string Having = "")
    {
        public bool Aggregato => Gruppi is { Count: > 0 } || Misure is { Count: > 0 };
    }

    private sealed record MisuraSql(string Sql, string Etichetta);

    /// <summary>Id dei record Azienda e Contatto presenti nel report, da leggere per ogni riga.</summary>
    private static List<(string Chiave, string Sql)> AncoreRecord(IEnumerable<IstanzaReport> istanze) =>
        istanze.Where(x => x.Tipo.Tipo is "azienda" or "contatto" or "oggetto").Select(x => (x.Id, $"{x.Alias}.Id")).ToList();

    /// <summary>
    /// La colonna «Contatto principale» di un'Azienda è un link alla scheda di quel Contatto: serve il suo id, che non
    /// è un'istanza del report (il principale non è un join) e si legge con una sottoquery per ogni riga.
    /// </summary>
    private static bool EPrincipale(CampoSql c) => c.Istanza.Tipo.Tipo == "azienda" && c.Colonna.Key == "contattoPrincipale";

    private static string ChiavePrincipale(CampoSql c) => $"{c.Istanza.Id}:contattoPrincipale";

    private static List<(string Chiave, string Sql)> AncorePrincipale(IEnumerable<CampoSql> campi) =>
        campi.Where(EPrincipale)
            .Select(c => (ChiavePrincipale(c), $"(SELECT cp.Id FROM Contatti cp WHERE cp.AziendaId = {c.Istanza.Alias}.Id AND cp.Principale = 1)"))
            .DistinctBy(x => x.Item1).ToList();

    /// <summary>Ragione sociale di un'Azienda e Nome di un Contatto sono link al record (vedi ColonnaReport.Ancora).</summary>
    private static string? Ancora(CampoSql c) =>
        c.Istanza.Tipo.Tipo == "azienda" && c.Colonna.Key == "ragioneSociale" ? "Azienda"
        : c.Istanza.Tipo.Tipo == "contatto" && c.Colonna.Key == "nomeCompleto" ? "Contatto"
        : null;

    /// <summary>Stessa regola di AppDbContext e SqlQuery: proprietario o condivisione (anche «tutti gli utenti»).</summary>
    private static string VisibilitaAlias(string tipo, string alias, string uid) => tipo switch
    {
        "azienda" => Visibile("azienda", alias, uid),
        "contatto" => $"EXISTS (SELECT 1 FROM Aziende va WHERE va.Id = {alias}.AziendaId AND {Visibile("azienda", "va", uid)})",
        _ => Visibile("oggetto", alias, uid),
    };

    private static string Visibile(string entita, string alias, string uid) =>
        $"({alias}.ProprietarioId = {uid} OR EXISTS (SELECT 1 FROM CondivisioneRecord cr WHERE cr.Entita = '{entita}' AND cr.RecordId = {alias}.Id AND cr.UtenteId IN ({uid}, '*')))";


    private async Task<Piano> CompilaAsync(DefinizioneReport spec, CancellationToken ct)
    {
        var raggruppamento = spec.Raggruppamento ?? [];
        var misureSpec = spec.Misure ?? [];
        var aggregato = raggruppamento.Count > 0 || misureSpec.Count > 0;
        if (spec.Radice is null || spec.Join is null || spec.Colonne is null || spec.Filtri is null || spec.Ordinamento is null ||
            spec.Join.Count > 2 || spec.Filtri.Count > 20 || spec.Ordinamento.Count > 4 || (!aggregato && spec.Colonne.Count is < 1 or > MaxColonne))
            throw new QueryException("Scegli 1–20 colonne, al massimo 2 relazioni, 20 filtri e 4 ordinamenti");
        if (aggregato && spec.Colonne.Count > 0)
            throw new QueryException("Con raggruppamenti o misure le colonne sono i campi raggruppati e le misure: svuota le colonne");
        if (raggruppamento.Count > 4 || misureSpec.Count > 6) throw new QueryException("Al massimo 4 campi di raggruppamento e 6 misure");
        var ps = new List<(string Name, object Value)>();
        string P(object value) { var key = $"$rp{ps.Count}"; ps.Add((key, value)); return key; }
        var today = DateLiteral.OggiLocale();
        string EstremoData(string raw, bool esclusivo)
        {
            if (DateLiteral.TryParse(raw, today, out var range))
                return $"date({P((esclusivo ? range.EndExclusive : range.Start).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))})";
            if (!DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _))
                throw new QueryException("Data o date literal non validi");
            return esclusivo ? $"date({P(raw)}, '+1 day')" : $"date({P(raw)})";
        }
        string CondizioneData(string expression, string op, System.Text.Json.JsonElement value, bool usaFusoLocale)
        {
            if (usaFusoLocale)
            {
                if (op == "between")
                {
                    if (value.ValueKind != System.Text.Json.JsonValueKind.Array || value.GetArrayLength() != 2
                        || value[0].ValueKind != System.Text.Json.JsonValueKind.String || value[1].ValueKind != System.Text.Json.JsonValueKind.String)
                        throw new QueryException("Servono due valori (da, a)");
                    if (DateLiteral.TryParseIntervallo(value[0].GetString(), today, out var from) &&
                        DateLiteral.TryParseIntervallo(value[1].GetString(), today, out var to))
                        return $"datetime({expression}) >= datetime({P(DateLiteral.TimestampSqlUtc(from.Start))}) AND " +
                            $"datetime({expression}) < datetime({P(DateLiteral.TimestampSqlUtc(to.EndExclusive))})";
                }
                else if (value.ValueKind == System.Text.Json.JsonValueKind.String &&
                    DateLiteral.TryParseIntervallo(value.GetString(), today, out var localRange))
                {
                    var start = P(DateLiteral.TimestampSqlUtc(localRange.Start));
                    var end = P(DateLiteral.TimestampSqlUtc(localRange.EndExclusive));
                    return op switch
                    {
                        "eq" => $"datetime({expression}) >= datetime({start}) AND datetime({expression}) < datetime({end})",
                        "neq" => $"datetime({expression}) < datetime({start}) OR datetime({expression}) >= datetime({end})",
                        "gt" => $"datetime({expression}) >= datetime({end})",
                        "gte" => $"datetime({expression}) >= datetime({start})",
                        "lt" => $"datetime({expression}) < datetime({start})",
                        "lte" => $"datetime({expression}) < datetime({end})",
                        _ => throw new QueryException("Operatore non valido per la data"),
                    };
                }
            }
            if (op == "between")
            {
                if (value.ValueKind != System.Text.Json.JsonValueKind.Array || value.GetArrayLength() != 2
                    || value[0].ValueKind != System.Text.Json.JsonValueKind.String || value[1].ValueKind != System.Text.Json.JsonValueKind.String)
                    throw new QueryException("Servono due valori (da, a)");
                return $"date({expression}) >= {EstremoData(value[0].GetString()!, false)} AND date({expression}) < {EstremoData(value[1].GetString()!, true)}";
            }
            if (value.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new QueryException("Data o date literal non validi");
            var raw = value.GetString()!;
            if (DateLiteral.TryParse(raw, today, out var range))
            {
                var start = P(range.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                var end = P(range.EndExclusive.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return op switch
                {
                    "eq" => $"date({expression}) >= date({start}) AND date({expression}) < date({end})",
                    "neq" => $"date({expression}) < date({start}) OR date({expression}) >= date({end})",
                    "gt" => $"date({expression}) >= date({end})",
                    "gte" => $"date({expression}) >= date({start})",
                    "lt" => $"date({expression}) < date({start})",
                    "lte" => $"date({expression}) < date({end})",
                    _ => throw new QueryException("Operatore non valido per la data"),
                };
            }
            var date = EstremoData(raw, false);
            var opData = op switch { "eq" => "=", "neq" => "<>", "gt" => ">", "gte" => ">=", "lt" => "<", "lte" => "<=", _ => throw new QueryException("Operatore non valido per la data") };
            return $"date({expression}) {opData} {date}";
        }
        // Ogni record che compare nel report (radice o collegato) deve essere visibile a chi lo genera.
        var uidVisibilita = vis.Filtra ? P(vis.UtenteId ?? "") : null;
        if (!await ValidNodeAsync(spec.Radice, ct)) throw new QueryException("Oggetto radice inesistente o inattivo");
        var instances = new Dictionary<string, IstanzaReport>(StringComparer.OrdinalIgnoreCase);
        async Task<IstanzaReport> Aggiungi(string key, NodoReport type)
        {
            if (!Regex.IsMatch(key, "^[a-z][a-z0-9_]{0,31}$") || instances.ContainsKey(key)) throw new QueryException("Alias di relazione duplicato o non valido");
            var n = instances.Count;
            var alias = type.Tipo switch { "azienda" => $"a{n}", "contatto" => $"c{n}", _ => $"r{n}" };
            var qa = type.Tipo == "azienda" ? $"q{n}" : null;
            var cat = type.Tipo switch
            {
                "azienda" => await CatalogoBuilder.BuildAsync(db, EntitaTipo.Azienda, vis, ct),
                "contatto" => await CatalogoBuilder.BuildAsync(db, EntitaTipo.Contatto, vis, ct),
                _ => await CatalogoBuilder.BuildCustomAsync(db, type.OggettoId!.Value, vis, ct: ct),
            };
            var instance = new IstanzaReport(key, type, alias, qa, cat);
            instances.Add(key, instance);
            return instance;
        }
        var root = await Aggiungi("radice", spec.Radice);
        var from = new StringBuilder(spec.Radice.Tipo switch
        {
            "azienda" => $"FROM Aziende {root.Alias} JOIN Qualifiche {root.QualificaAlias} ON {root.QualificaAlias}.Id = {root.Alias}.QualificaId",
            "contatto" => $"FROM Contatti {root.Alias}",
            _ => $"FROM RecordOggetto {root.Alias}",
        });
        var wheres = new List<string>();
        if (spec.Radice.Tipo == "oggetto") wheres.Add($"{root.Alias}.OggettoCustomId = {P(spec.Radice.OggettoId!.Value)}");
        if (uidVisibilita is not null) wheres.Add(VisibilitaAlias(spec.Radice.Tipo, root.Alias, uidVisibilita));
        var expanded = 0;
        foreach (var join in spec.Join)
        {
            if (join is null || !instances.TryGetValue(join.Da, out var parent)) throw new QueryException("Percorso relazione non valido");
            var joinType = join.Opzionale ? "LEFT JOIN" : "JOIN";
            NodoReport target;
            var next = instances.Count;
            var alias = $"l{next}";
            if (join.Core is not null)
            {
                if (join.RelazioneId is not null || join.Core is not ("azienda" or "contatti") ||
                    join.Core == "azienda" && (parent.Tipo.Tipo != "contatto" || join.Inversa) ||
                    join.Core == "contatti" && (parent.Tipo.Tipo != "azienda" || !join.Inversa))
                    throw new QueryException("Relazione core inesistente");
                target = join.Core == "azienda" ? new("azienda", null) : new("contatto", null);
                if (join.Inversa) expanded++;
            }
            else
            {
                if (join.RelazioneId is not { } rid) throw new QueryException("Scegli un campo relazione");
                var d = await db.DefinizioniRelazione.FirstOrDefaultAsync(x => x.Id == rid && x.Attiva, ct)
                    ?? throw new QueryException("La relazione non è più attiva");
                var type = join.Inversa ? d.DestinazioneTipo : d.SorgenteTipo;
                var typeId = join.Inversa ? d.DestinazioneOggettoId : d.SorgenteOggettoId;
                if (type != parent.Tipo.Tipo || typeId != parent.Tipo.OggettoId) throw new QueryException("La relazione non appartiene al percorso selezionato");
                target = join.Inversa ? new(d.SorgenteTipo, d.SorgenteOggettoId) : new(d.DestinazioneTipo, d.DestinazioneOggettoId);
                if (join.Inversa) expanded++;
                var parentFk = Fk(parent.Tipo.Tipo, join.Inversa ? "Destinazione" : "Sorgente");
                from.Append($" {joinType} RelazioniOggetto {alias} ON {alias}.DefinizioneRelazioneId = {P(d.Id)} AND {alias}.{parentFk} = {parent.Alias}.Id");
            }
            if (expanded > 1) throw new QueryException("Un report di dettaglio può espandere una sola relazione 1:N");
            if (!await ValidNodeAsync(target, ct)) throw new QueryException("L'oggetto collegato non è più disponibile");
            var child = await Aggiungi(join.Id, target);
            var on = join.Core is not null
                ? join.Inversa ? $"{child.Alias}.AziendaId = {parent.Alias}.Id" : $"{child.Alias}.Id = {parent.Alias}.AziendaId"
                : $"{child.Alias}.Id = {alias}.{Fk(target.Tipo, join.Inversa ? "Sorgente" : "Destinazione")}";
            if (target.Tipo == "oggetto") on += $" AND {child.Alias}.OggettoCustomId = {P(target.OggettoId!.Value)}";
            // Un collegato non visibile non produce nulla: nella ON, così la riga della radice resta.
            if (uidVisibilita is not null) on += $" AND {VisibilitaAlias(target.Tipo, child.Alias, uidVisibilita)}";
            from.Append($" {joinType} {Table(target.Tipo)} {child.Alias} ON {on}");
            if (target.Tipo == "azienda")
                from.Append($" {joinType} Qualifiche {child.QualificaAlias} ON {child.QualificaAlias}.Id = {child.Alias}.QualificaId");
        }
        CampoSql Field(string name, string key)
        {
            if (!instances.TryGetValue(name, out var instance)) throw new QueryException($"Istanza sconosciuta: {name}");
            var col = instance.Catalogo.Trova(key) ?? throw new QueryException($"Campo non disponibile: {name}.{key}");
            var isLocal = instance.Tipo.Tipo switch
            {
                "azienda" => col.Gruppo is "Azienda" or "Contatti" or "Campi custom" or "Chiavi esterne" or "Audit" or "Privacy" or "Campi calcolati" && !key.StartsWith("azienda."),
                "contatto" => col.Gruppo is "Contatto" or "Campi custom" or "Verifiche" or "Audit" or "Privacy" or "Campi calcolati" && !key.StartsWith("azienda."),
                _ => col.Gruppo is "Record" or "Campi custom" or "Audit" or "Campi calcolati",
            };
            if (!isLocal) throw new QueryException($"Campo non locale al percorso: {name}.{key}; aggiungi la relazione al report");
            if (col.Calcolata && instance.Tipo.Tipo == "oggetto")
            {
                // Le formule che leggono un lookup sono disponibili solo se quel lookup consuma un arco del piano.
                var relations = Regex.Matches(col.Sql, @"\bDefinizioneRelazioneId\s*=\s*(\d+)")
                    .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct();
                if (relations.Any(rid => !spec.Join.Any(j => j.Da == name && !j.Inversa && j.RelazioneId == rid)))
                    throw new QueryException($"La formula {key} richiede una relazione N:1 esplicita nel report");
            }
            var sql = instance.Tipo.Tipo switch
            {
                "azienda" => Regex.Replace(Regex.Replace(col.Sql, @"\ba\.", instance.Alias + "."), @"\bq\.", instance.QualificaAlias + "."),
                "contatto" => Regex.Replace(col.Sql, @"\bc\.", instance.Alias + "."),
                _ => Regex.Replace(col.Sql, @"\br\.", instance.Alias + "."),
            };
            if (col.Calcolata && instance.Tipo.Tipo == "contatto" && Regex.IsMatch(sql, @"\ba\."))
            {
                var toCompany = spec.Join.FirstOrDefault(j => j.Da == name && j.Core == "azienda" && !j.Inversa);
                if (toCompany is null || !instances.TryGetValue(toCompany.Id, out var company))
                    throw new QueryException($"La formula {key} richiede l'Azienda come istanza del report");
                sql = Regex.Replace(Regex.Replace(sql, @"\ba\.", company.Alias + "."), @"\bq\.", company.QualificaAlias + ".");
            }
            return new CampoSql(instance, col, sql);
        }
        MisuraSql Misura(MisuraReport m)
        {
            // Non è una funzione di aggregazione sul campo: conta TUTTI i Contatti dell'Azienda del gruppo, senza filtri né condizioni.
            if (string.Equals(m.Funzione, MisuraContattiAzienda, StringComparison.OrdinalIgnoreCase))
            {
                var azienda = instances.Values.FirstOrDefault(x => x.Tipo.Tipo == "azienda");
                var contatto = instances.Values.FirstOrDefault(x => x.Tipo.Tipo == "contatto");
                var riferimento = azienda is not null ? $"{azienda.Alias}.Id"
                    : contatto is not null ? $"{contatto.Alias}.AziendaId"
                    : throw new QueryException("I contatti totali dell'azienda richiedono un'Azienda o un Contatto nel report");
                return new MisuraSql($"MAX((SELECT COUNT(*) FROM Contatti ctot WHERE ctot.AziendaId = {riferimento}))", "Contatti totali azienda");
            }
            if (!Enum.TryParse<FunzioneAggregazione>(m.Funzione, ignoreCase: true, out var fn) || !Enum.IsDefined(fn))
                throw new QueryException($"Funzione non valida: {m.Funzione}");
            if (m.Campo is null)
            {
                if (fn != FunzioneAggregazione.Count) throw new QueryException($"{fn.ToString().ToUpperInvariant()} richiede una colonna");
                return new MisuraSql("COUNT(*)", "Conteggio");
            }
            var f = Field(m.Istanza ?? "", m.Campo);
            if (fn != FunzioneAggregazione.Count && f.Colonna.Tipo != TipoColonna.Numero)
                throw new QueryException($"{fn.ToString().ToUpperInvariant()} richiede una colonna numerica: «{f.Colonna.Label}» non lo è");
            var nome = fn.ToString().ToUpperInvariant();
            return new MisuraSql($"{nome}({f.Sql})", $"{nome} {f.Colonna.Label}");
        }

        var fields = spec.Colonne.Select(x => Field(x.Istanza, x.Campo)).ToList();
        // Le condizioni dei filtri si combinano fra loro con E/O; quelle di sistema (visibilità, tipo di oggetto) restano in AND.
        var gruppiFiltri = new List<List<string>>();
        var condizioniFiltri = new List<string>();
        void ChiudiGruppo() { if (condizioniFiltri.Count > 0) gruppiFiltri.Add(condizioniFiltri); condizioniFiltri = []; }
        for (var i = 0; i < spec.Filtri.Count; i++)
        {
            var filter = spec.Filtri[i];
            var logica = (filter.Logica ?? "and").Trim().ToLowerInvariant();
            if (logica is not ("and" or "or")) throw new QueryException($"Logica del filtro non valida: {filter.Logica} (usa and oppure or)");
            if (i > 0 && logica == "or") ChiudiGruppo();
            var f = Field(filter.Istanza, filter.Campo);
            if (!Operatori.Per(f.Colonna.Tipo).Contains(filter.Op)) throw new QueryException($"Operatore non valido: {filter.Op}");
            var expression = f.Sql;
            if (filter.Op is "isEmpty" or "isNotEmpty")
            {
                var empty = f.Colonna.IsTesto ? $"({expression} IS NULL OR {expression} = '')" : $"{expression} IS NULL";
                condizioniFiltri.Add(filter.Op == "isEmpty" ? empty : $"NOT {empty}");
                continue;
            }
            if (filter.Valore is not { } value) throw new QueryException("Valore del filtro mancante");
            if (f.Colonna.Tipo is TipoColonna.Data or TipoColonna.DataOra)
            {
                condizioniFiltri.Add(CondizioneData(expression, filter.Op, value,
                    f.Colonna.UsaFusoLocalePerData || f.Colonna.Tipo == TipoColonna.DataOra));
                continue;
            }
            object val = f.Colonna.Tipo switch
            {
                TipoColonna.Numero => value.ValueKind == System.Text.Json.JsonValueKind.Number ? value.GetDouble()
                    : double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : throw new QueryException("Numero non valido"),
                TipoColonna.Booleano => value.ToString().ToLowerInvariant() switch
                {
                    "true" or "1" => 1,
                    "false" or "0" => 0,
                    _ => throw new QueryException("Booleano non valido: usa true o false"),
                },
                _ => value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString()! : value.ToString(),
            };
            if (filter.Op is "contains" or "notContains" or "startsWith")
            {
                var escaped = Convert.ToString(val, CultureInfo.InvariantCulture)!.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                var text = filter.Op == "startsWith" ? escaped + "%" : "%" + escaped + "%";
                condizioniFiltri.Add($"{expression} {(filter.Op == "notContains" ? "NOT LIKE" : "LIKE")} {P(text)} ESCAPE '\\'");
            }
            else
            {
                var op = filter.Op switch { "eq" => "=", "neq" => "<>", "gt" => ">", "gte" => ">=", "lt" => "<", "lte" => "<=", _ => throw new QueryException("Operatore non ancora supportato nei report") };
                condizioniFiltri.Add(f.Colonna.IsTesto && filter.Op is "eq" or "neq"
                    ? $"lower({expression}) {op} lower({P(val)})" : $"{expression} {op} {P(val)}");
            }
        }
        ChiudiGruppo();
        if (gruppiFiltri.Count == 1) wheres.AddRange(gruppiFiltri[0]);
        else if (gruppiFiltri.Count > 1)
            wheres.Add(string.Join(" OR ", gruppiFiltri.Select(g => "(" + string.Join(" AND ", g.Select(x => $"({x})")) + ")")));
        var whereSql = wheres.Count == 0 ? "" : "WHERE " + string.Join(" AND ", wheres.Select(x => $"({x})"));
        var gruppi = raggruppamento.Select(x =>
        {
            var f = Field(x.Istanza, x.Campo);
            if (!x.SoloData) return f;
            if (f.Colonna.Tipo is not (TipoColonna.Data or TipoColonna.DataOra))
                throw new QueryException($"«Solo data» vale per i campi data: {f.Colonna.Label}");
            // Gli istanti UTC si portano al giorno del fuso locale; le date semplici si usano come sono.
            var sqlGiorno = f.Colonna.UsaFusoLocalePerData || f.Colonna.Tipo == TipoColonna.DataOra
                ? DateLiteral.SqlGiornoLocale(f.Sql)
                : $"date({f.Sql})";
            return new CampoSql(f.Istanza, f.Colonna with { Tipo = TipoColonna.Data }, sqlGiorno);
        }).ToList();
        var misure = misureSpec.Select(Misura).ToList();
        var condizioni = spec.Condizioni ?? [];
        if (condizioni.Count > 0 && !aggregato) throw new QueryException("Le condizioni sulle misure servono solo con raggruppamenti o misure");
        if (condizioni.Count > 6) throw new QueryException("Al massimo 6 condizioni sulle misure");
        var havings = condizioni.Select(x =>
        {
            if (x.Misura < 0 || x.Misura >= misure.Count) throw new QueryException("La condizione punta a una misura che non esiste");
            var op = x.Op switch { "eq" => "=", "neq" => "<>", "gt" => ">", "gte" => ">=", "lt" => "<", "lte" => "<=", _ => throw new QueryException("Operatore non supportato nelle condizioni sulle misure") };
            var numero = x.Valore is { ValueKind: System.Text.Json.JsonValueKind.Number } n ? n.GetDouble()
                : x.Valore is { ValueKind: System.Text.Json.JsonValueKind.String } s && double.TryParse(s.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
                : throw new QueryException("Il valore di una condizione sulle misure deve essere un numero");
            return $"{misure[x.Misura].Sql} {op} {P(numero)}";
        }).ToList();
        var having = havings.Count == 0 ? "" : "HAVING " + string.Join(" AND ", havings.Select(h => $"({h})"));
        if (aggregato)
        {
            // Con il raggruppamento si ordina per i campi raggruppati o per una misura; senza, ordine di default sui gruppi.
            var ordiniAgg = spec.Ordinamento.Select(x =>
            {
                if (x.Misura is { } mi)
                {
                    if (mi < 0 || mi >= misure.Count) throw new QueryException("L'ordinamento punta a una misura che non esiste");
                    return $"{misure[mi].Sql} {(x.Desc ? "DESC" : "ASC")} NULLS LAST";
                }
                var idx = raggruppamento.FindIndex(g => g.Istanza == x.Istanza && g.Campo == x.Campo);
                if (idx < 0) throw new QueryException("Con il raggruppamento si può ordinare solo per i campi raggruppati");
                return $"{gruppi[idx].Chiave} {(x.Desc ? "DESC" : "ASC")} NULLS LAST";
            }).ToList();
            if (ordiniAgg.Count == 0) ordiniAgg = gruppi.Select(g => $"{g.Chiave} ASC NULLS LAST").ToList();
            return new Piano(from.ToString(), whereSql, ordiniAgg.Count == 0 ? "" : "ORDER BY " + string.Join(", ", ordiniAgg),
                [], ps, [], gruppi, misure, having);
        }
        var order = spec.Ordinamento.Select(x =>
        {
            if (x.Misura is not null || x.Istanza is null || x.Campo is null)
                throw new QueryException("Senza raggruppamento o misure si ordina solo per campi");
            var f = Field(x.Istanza, x.Campo);
            return $"{f.Sql} {(x.Desc ? "DESC" : "ASC")} NULLS LAST";
        }).ToList();
        order.AddRange(instances.Values.Select(x => $"{x.Alias}.Id ASC"));
        return new Piano(from.ToString(), whereSql,
            "ORDER BY " + string.Join(", ", order), fields, ps,
            AncoreRecord(instances.Values).Concat(AncorePrincipale(fields)).ToList());
    }

    private static int PageSize(int perPagina) => perPagina switch
    {
        25 or 50 or 100 or 200 => perPagina,
        _ => throw new QueryException("La pagina del report deve contenere 25, 50, 100 o 200 righe"),
    };

    private async Task<bool> ValidNodeAsync(NodoReport node, CancellationToken ct) => node.Tipo switch
    {
        "azienda" or "contatto" => node.OggettoId is null,
        "oggetto" => node.OggettoId is { } id && await db.OggettiCustom.AnyAsync(x => x.Id == id && x.Attivo, ct),
        _ => false,
    };
    private static string Table(string type) => type switch
    {
        "azienda" => "Aziende",
        "contatto" => "Contatti",
        "oggetto" => "RecordOggetto",
        _ => throw new QueryException("Tipo inesistente"),
    };
    private static string Fk(string type, string side) => side + (type switch
    {
        "azienda" => "AziendaId",
        "contatto" => "ContattoId",
        "oggetto" => "RecordId",
        _ => throw new QueryException("Tipo inesistente"),
    });
}
