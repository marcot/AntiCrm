using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AntiCrm.Api.Data;
using AntiCrm.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AntiCrm.Api.Features.Query;

public sealed record Filtro(string Field, string Op, JsonElement? Value, string? Logic = null);

public sealed record Ordinamento(string Field, bool Desc);

/// <summary>Descrizione completa di un elenco (CONTEXT.md: Query). Stessa forma per lista, Vista ed Esportazione.</summary>
public sealed record EntityQuery
{
    public string? Q { get; init; }
    public List<Filtro> Filters { get; init; } = [];
    public List<Ordinamento> Sort { get; init; } = [];
    public List<string> Columns { get; init; } = [];
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    /// <summary>Limita a questi id (es. selezione esplicita).</summary>
    public List<int>? Ids { get; init; }
    /// <summary>Vista di sistema: restringe ai record aperti di recente dall'utente.</summary>
    public bool Recenti { get; init; }
}

public sealed record QueryResult(long Total, List<Dictionary<string, object?>> Rows, IReadOnlyList<string> Columns);

public sealed class QueryException(string message) : Exception(message);

/// <summary>Funzioni di aggregazione ammesse nelle Dashboard (enum fisso: non arriva mai SQL dall'utente).</summary>
public enum FunzioneAggregazione { Count, Sum, Avg, Min, Max }

/// <summary>Esito di un'aggregazione: etichette dei raggruppamenti e delle misure, righe {d0..d2, m0..m2}.</summary>
public sealed record AggregazioneResult(IReadOnlyList<string> DimensioniLabel, IReadOnlyList<TipoColonna> DimensioniTipo,
    IReadOnlyList<string> MisureLabel, List<Dictionary<string, object?>> Righe);

public static class Operatori
{
    public static readonly string[] Testo = ["contains", "notContains", "eq", "neq", "startsWith", "isEmpty", "isNotEmpty", "in", "notIn"];
    public static readonly string[] Numero = ["eq", "neq", "gt", "gte", "lt", "lte", "between", "isEmpty", "isNotEmpty"];
    public static readonly string[] Data = ["eq", "gt", "gte", "lt", "lte", "between", "isEmpty", "isNotEmpty"];
    public static readonly string[] Lista = ["in", "notIn", "eq", "neq", "isEmpty", "isNotEmpty"];
    public static readonly string[] Booleano = ["eq", "isEmpty", "isNotEmpty"];

    public static string[] Per(TipoColonna t) => t switch
    {
        TipoColonna.Numero or TipoColonna.Valuta or TipoColonna.Percentuale => Numero,
        TipoColonna.Data or TipoColonna.DataOra or TipoColonna.Ora => Data,
        TipoColonna.Lista or TipoColonna.ListaMultipla or TipoColonna.Utente => Lista,
        TipoColonna.Booleano => Booleano,
        _ => Testo,
    };
}

/// <summary>Traduce una EntityQuery in SQL parametrizzato su SQLite.</summary>
public sealed class SqlQuery
{
    private readonly Catalogo _catalogo;
    private readonly EntitaTipo _entita;
    private readonly int? _oggettoCustomId;
    /// <summary>Tabella diretta (Lead, Opportunità): nessun join e nessuna visibilità per record.</summary>
    private readonly (string From, string Alias)? _fonte;
    private readonly List<(string Name, object Value)> _params = [];
    private readonly StringBuilder _where = new();
    private readonly IReadOnlyList<int>? _ordineRecenti;
    private readonly IVisibilitaContext _vis;
    public EntitaTipo Entita => _entita;

    // La visibilità è obbligatoria: senza di essa una query vedrebbe tutti i record (piano permessi per record).
    public SqlQuery(Catalogo catalogo, EntitaTipo entita, EntityQuery q, IVisibilitaContext vis, IReadOnlyList<int>? ordineRecenti = null)
    {
        _catalogo = catalogo;
        _entita = entita;
        _vis = vis;
        _ordineRecenti = ordineRecenti;
        Query = q;
        BuildWhere();
    }

    public SqlQuery(Catalogo catalogo, int oggettoCustomId, EntityQuery q, IVisibilitaContext vis, IReadOnlyList<int>? ordineRecenti = null)
    {
        _catalogo = catalogo;
        _oggettoCustomId = oggettoCustomId;
        _vis = vis;
        _ordineRecenti = ordineRecenti;
        Query = q;
        BuildWhere();
    }

    public EntityQuery Query { get; }
    public IReadOnlyList<(string Name, object Value)> Parameters => _params;

    /// <summary>Query su una tabella diretta (es. Lead, Opportunità) con il suo alias. Non applica la visibilità per record.</summary>
    public SqlQuery(Catalogo catalogo, (string From, string Alias) fonte, EntityQuery q, IVisibilitaContext vis)
    {
        _catalogo = catalogo;
        _entita = EntitaTipo.Azienda;
        _vis = vis;
        _fonte = fonte;
        Query = q;
        BuildWhere();
    }

    public int ColumnOffset => _entita == EntitaTipo.Contatto ? 3 : 2;

    private string Alias => _fonte?.Alias ?? (_oggettoCustomId is not null ? "r" : _entita == EntitaTipo.Azienda ? "a" : "c");

    private string From => _fonte is { } f ? $"FROM {f.From} {f.Alias}" : _oggettoCustomId is not null ? "FROM RecordOggetto r" : _entita == EntitaTipo.Azienda
        ? "FROM Aziende a JOIN Qualifiche q ON q.Id = a.QualificaId"
        : "FROM Contatti c JOIN Aziende a ON a.Id = c.AziendaId JOIN Qualifiche q ON q.Id = a.QualificaId";

    private string P(object value)
    {
        var name = $"$p{_params.Count}";
        _params.Add((name, value));
        return name;
    }

    private void BuildWhere()
    {
        var parts = new List<string>();
        if (_oggettoCustomId is { } objectId) parts.Add($"r.OggettoCustomId = {P(objectId)}");
        if (!string.IsNullOrWhiteSpace(Query.Q) && _fonte is null)
        {
            var match = FtsQuery(Query.Q);
            if (match is not null)
            {
                if (_oggettoCustomId is not null)
                    parts.Add($"r.Titolo LIKE {P("%" + Like(Query.Q.Trim()) + "%")} ESCAPE '\\'");
                else if (_catalogo.CampiNascosti)
                    // Fase 7: l'indice FTS è unico per tutti i ruoli; chi non vede tutti i campi cerca solo tra quelli visibili.
                    parts.Add(RicercaVisibile(Query.Q));
                else
                {
                    var table = _entita == EntitaTipo.Azienda ? "azienda_fts" : "contatto_fts";
                    parts.Add($"{Alias}.Id IN (SELECT rowid FROM {table} WHERE {table} MATCH {P(match)})");
                }
            }
        }
        if (_vis.Filtra && _fonte is null) parts.Add(Visibilita());
        if (Query.Ids is { } ids)
            parts.Add(ids.Count == 0 ? "0" : $"{Alias}.Id IN (SELECT value FROM json_each({P(JsonSerializer.Serialize(ids))}))");
        if (Query.Filters.Count > 0)
        {
            var gruppiFiltri = new List<List<string>>();
            foreach (var filtro in Query.Filters)
            {
                var logica = filtro.Logic?.Trim().ToLowerInvariant();
                if (logica is not null and not "and" and not "or")
                    throw new QueryException($"Logica filtro non valida: {filtro.Logic}");
                if (gruppiFiltri.Count == 0 || logica == "or") gruppiFiltri.Add([]);
                gruppiFiltri[^1].Add(Condizione(filtro));
            }
            parts.Add("(" + string.Join(" OR ", gruppiFiltri.Select(gruppo =>
                "(" + string.Join(" AND ", gruppo.Select(condizione => $"({condizione})")) + ")")) + ")");
        }
        _where.Append(parts.Count == 0 ? "" : "WHERE " + string.Join(" AND ", parts.Select(p => $"({p})")));
    }

    /// <summary>
    /// Stessa regola del filtro EF di AppDbContext: proprietario o condivisione (anche con «tutti gli utenti»).
    /// Il contatto passa dalla sua Azienda, già presente in FROM come alias a.
    /// </summary>
    private string Visibilita()
    {
        var uid = P(_vis.UtenteId ?? "");
        return _oggettoCustomId is not null
            ? $"(r.ProprietarioId = {uid} OR EXISTS (SELECT 1 FROM CondivisioneRecord cr WHERE cr.Entita = 'oggetto' AND cr.RecordId = r.Id AND cr.UtenteId IN ({uid}, '*')))"
            : $"(a.ProprietarioId = {uid} OR EXISTS (SELECT 1 FROM CondivisioneRecord cr WHERE cr.Entita = 'azienda' AND cr.RecordId = a.Id AND cr.UtenteId IN ({uid}, '*')))";
    }

    /// <summary>Ogni parola diventa un termine a prefisso; le virgolette proteggono la sintassi FTS5.</summary>
    public static string? FtsQuery(string q)
    {
        var terms = q.Split((char[])[' ', '\t', '\n', ',', ';', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Replace("\"", ""))
            .Where(t => t.Length > 0)
            .Select(t => $"\"{t}\"*")
            .ToList();
        return terms.Count == 0 ? null : string.Join(" ", terms);
    }

    private string Condizione(Filtro f)
    {
        var col = _catalogo.Trova(f.Field) ?? throw new QueryException($"Campo non filtrabile: {f.Field}");
        if (col.Virtuale) throw new QueryException($"Campo non filtrabile: {col.Label}");
        if (!Operatori.Per(col.Tipo).Contains(f.Op)) throw new QueryException($"Operatore \"{f.Op}\" non valido per {col.Label}");
        var e = col.Sql;
        switch (f.Op)
        {
            case "isEmpty": return col.IsTesto ? $"{e} IS NULL OR {e} = ''" : $"{e} IS NULL";
            case "isNotEmpty": return col.IsTesto ? $"{e} IS NOT NULL AND {e} <> ''" : $"{e} IS NOT NULL";
        }
        var v = f.Value ?? throw new QueryException($"Valore mancante per {col.Label}");

        if (col.Tipo == TipoColonna.Booleano)
            return $"{e} = {(Bool(v) ? 1 : 0)}";

        if (col.Tipo is TipoColonna.Numero or TipoColonna.Valuta or TipoColonna.Percentuale)
            return f.Op switch
            {
                "between" => $"{e} BETWEEN {P(Num(v, 0))} AND {P(Num(v, 1))}",
                _ => $"{e} {Cmp(f.Op)} {P(Num(v))}",
            };

        if (col.Tipo is TipoColonna.Data or TipoColonna.DataOra or TipoColonna.Ora)
            return CondizioneData(e, f.Op, v, col.UsaFusoLocalePerData || col.Tipo == TipoColonna.DataOra);

        return f.Op switch
        {
            "contains" => $"{e} LIKE {P("%" + Like(Str(v)) + "%")} ESCAPE '\\'",
            "notContains" => $"({e} IS NULL OR {e} NOT LIKE {P("%" + Like(Str(v)) + "%")} ESCAPE '\\')",
            "startsWith" => $"{e} LIKE {P(Like(Str(v)) + "%")} ESCAPE '\\'",
            "eq" => $"lower({e}) = lower({P(Str(v))})",
            "neq" => $"({e} IS NULL OR lower({e}) <> lower({P(Str(v))}))",
            "in" => $"{e} IN (SELECT value FROM json_each({P(JsonSerializer.Serialize(Lista(v)))}))",
            "notIn" => $"({e} IS NULL OR {e} NOT IN (SELECT value FROM json_each({P(JsonSerializer.Serialize(Lista(v)))})))",
            _ => throw new QueryException($"Operatore \"{f.Op}\" non valido"),
        };
    }

    private static string Cmp(string op) => op switch
    {
        "eq" => "=",
        "neq" => "<>",
        "gt" => ">",
        "gte" => ">=",
        "lt" => "<",
        "lte" => "<=",
        _ => throw new QueryException($"Operatore \"{op}\" non valido"),
    };

    private string CondizioneData(string expression, string op, JsonElement value, bool usaFusoLocale)
    {
        var today = DateLiteral.OggiLocale();
        if (usaFusoLocale)
        {
            if (op == "between")
            {
                var fromRaw = Str(value, 0);
                var toRaw = Str(value, 1);
                if (DateLiteral.TryParseIntervallo(fromRaw, today, out var from) &&
                    DateLiteral.TryParseIntervallo(toRaw, today, out var to))
                    return $"datetime({expression}) >= datetime({P(DateLiteral.TimestampSqlUtc(from.Start))}) AND " +
                        $"datetime({expression}) < datetime({P(DateLiteral.TimestampSqlUtc(to.EndExclusive))})";
            }
            else if (DateLiteral.TryParseIntervallo(Str(value), today, out var intervalloLocale))
            {
                var start = P(DateLiteral.TimestampSqlUtc(intervalloLocale.Start));
                var end = P(DateLiteral.TimestampSqlUtc(intervalloLocale.EndExclusive));
                return op switch
                {
                    "eq" => $"datetime({expression}) >= datetime({start}) AND datetime({expression}) < datetime({end})",
                    "neq" => $"datetime({expression}) < datetime({start}) OR datetime({expression}) >= datetime({end})",
                    "gt" => $"datetime({expression}) >= datetime({end})",
                    "gte" => $"datetime({expression}) >= datetime({start})",
                    "lt" => $"datetime({expression}) < datetime({start})",
                    "lte" => $"datetime({expression}) < datetime({end})",
                    _ => throw new QueryException($"Operatore \"{op}\" non valido per la data"),
                };
            }
        }
        if (op == "between")
        {
            var from = EstremoData(Str(value, 0), false, today);
            var to = EstremoData(Str(value, 1), true, today);
            return $"{expression} >= {from} AND {expression} < {to}";
        }

        var raw = Str(value);
        if (DateLiteral.TryParse(raw, today, out var range))
        {
            var start = P(range.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            var end = P(range.EndExclusive.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            return op switch
            {
                "eq" => $"date({expression}) >= date({start}) AND date({expression}) < date({end})",
                "gt" => $"{expression} >= date({end})",
                "gte" => $"{expression} >= date({start})",
                "lt" => $"{expression} < date({start})",
                "lte" => $"{expression} < date({end})",
                _ => throw new QueryException($"Operatore \"{op}\" non valido"),
            };
        }

        VerificaData(raw);
        return op switch
        {
            "eq" => $"date({expression}) = date({P(raw)})",
            "gt" => $"{expression} >= date({P(raw)}, '+1 day')",
            "gte" => $"{expression} >= date({P(raw)})",
            "lt" => $"{expression} < date({P(raw)})",
            "lte" => $"{expression} < date({P(raw)}, '+1 day')",
            _ => throw new QueryException($"Operatore \"{op}\" non valido"),
        };
    }

    private string EstremoData(string raw, bool esclusivo, DateOnly today)
    {
        if (DateLiteral.TryParse(raw, today, out var range))
            return $"date({P((esclusivo ? range.EndExclusive : range.Start).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))})";
        VerificaData(raw);
        return esclusivo ? $"date({P(raw)}, '+1 day')" : $"date({P(raw)})";
    }

    private static void VerificaData(string raw)
    {
        if (!DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _))
            throw new QueryException("Data o date literal non validi");
    }

    private static string Like(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static JsonElement At(JsonElement v, int? i) =>
        i is null ? v
        : v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > i ? v[i.Value]
        : throw new QueryException("Servono due valori (da, a)");

    private static string Str(JsonElement v, int? i = null)
    {
        var x = At(v, i);
        return x.ValueKind switch
        {
            JsonValueKind.String => x.GetString()!,
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => x.GetRawText(),
            _ => throw new QueryException("Valore non valido"),
        };
    }

    private static double Num(JsonElement v, int? i = null)
    {
        var x = At(v, i);
        if (x.ValueKind == JsonValueKind.Number) return x.GetDouble();
        if (x.ValueKind == JsonValueKind.String && NumeriItaliani.Parse(x.GetString()) is { } d) return (double)d;
        throw new QueryException("Valore numerico non valido");
    }

    private static bool Bool(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => v.GetString() is "true" or "1" or "sì" or "si",
        _ => throw new QueryException("Valore booleano non valido"),
    };

    private static List<string> Lista(JsonElement v) => v.ValueKind == JsonValueKind.Array
        ? v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()).ToList()
        : [Str(v)];

    public IReadOnlyList<Colonna> ColonneSelezionate()
    {
        var keys = Query.Columns.Count > 0 ? Query.Columns : _catalogo.Colonne.Where(c => c.DefaultVisibile).Select(c => c.Key).ToList();
        return keys.Select(k => _catalogo.Trova(k)).OfType<Colonna>().ToList();
    }

    private string? TermineRicercaRilevante()
    {
        if (_entita != EntitaTipo.Azienda || _fonte is not null || _oggettoCustomId is not null || string.IsNullOrWhiteSpace(Query.Q)) return null;
        return Query.Q.Split((char[])[' ', '\t', '\n', ',', ';', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Replace("\"", ""))
            .Where(t => t.Length >= 2)
            .OrderByDescending(t => t.Length)
            .FirstOrDefault();
    }

    /// <summary>
    /// Ogni parola deve comparire in una delle colonne testuali visibili (LIKE, senza ordinamento per pertinenza).
    /// Usata solo quando il ruolo non vede tutti i campi: l'indice FTS conterrebbe anche i valori nascosti.
    /// </summary>
    private string RicercaVisibile(string q)
    {
        var colonne = _catalogo.Colonne.Where(c => c.IsTesto && !c.Calcolata && !c.Virtuale && c.Sql != "NULL").ToList();
        if (colonne.Count == 0) return "0";
        var termini = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var clausole = termini.Select(t =>
        {
            var pattern = P("%" + Like(t) + "%");
            return "(" + string.Join(" OR ", colonne.Select(c => $"CAST(COALESCE({c.Sql}, '') AS TEXT) LIKE {pattern} ESCAPE '\\'")) + ")";
        });
        return string.Join(" AND ", clausole);
    }

    private string? RankFts()
    {
        if (_fonte is not null || _oggettoCustomId is not null || string.IsNullOrWhiteSpace(Query.Q) || _catalogo.CampiNascosti) return null;
        var match = FtsQuery(Query.Q);
        if (match is null) return null;
        var table = _entita == EntitaTipo.Azienda ? "azienda_fts" : "contatto_fts";
        var parametro = P(match);
        return $"(SELECT bm25({table}) FROM {table} WHERE {table}.rowid = {Alias}.Id AND {table} MATCH {parametro})";
    }

    private string OrderBy()
    {
        var parts = new List<string>();
        // L'ordine dei recenti vale solo senza un ordinamento scelto dall'utente: altrimenti coprirebbe la colonna cliccata.
        if (_ordineRecenti is { Count: > 0 } && Query.Sort.Count == 0)
        {
            var casi = string.Join(" ", _ordineRecenti.Select((id, i) => $"WHEN {Alias}.Id = {P(id)} THEN {i}"));
            parts.Add($"CASE {casi} ELSE {_ordineRecenti.Count} END ASC");
        }
        foreach (var s in Query.Sort)
        {
            var col = _catalogo.Trova(s.Field) ?? throw new QueryException($"Campo non ordinabile: {s.Field}");
            if (col.Virtuale) throw new QueryException($"Campo non ordinabile: {col.Label}");
            var collate = col.IsTesto ? " COLLATE NOCASE" : "";
            parts.Add($"{col.Sql}{collate} {(s.Desc ? "DESC" : "ASC")} NULLS LAST");
        }
        if (Query.Sort.Count == 0)
        {
            if (TermineRicercaRilevante() is { } termine)
            {
                var pattern = P($"%{Like(termine)}%");
                parts.Add($"CASE WHEN {Alias}.RagioneSociale LIKE {pattern} COLLATE NOCASE ESCAPE '\\' THEN 0 ELSE 1 END ASC");
            }
            if (RankFts() is { } rank)
                parts.Add($"{rank} ASC NULLS LAST");
        }
        parts.Add($"{Alias}.Id {(Query.Sort.Count == 0 ? "DESC" : "ASC")}");
        return "ORDER BY " + string.Join(", ", parts);
    }

    /// <summary>
    /// SQL di aggregazione per un componente di Dashboard: da 0 a 3 raggruppamenti (GROUP BY) e da 1 a 3 misure.
    /// Riusa FROM, filtri e parametri della query; funzione e colonne vengono da whitelist (enum fisso e catalogo),
    /// mai da testo dell'utente. Senza raggruppamenti torna una sola riga di KPI.
    /// </summary>
    /// <param name="ordine">
    /// Facoltativo: ordina per il raggruppamento di indice <c>Indice</c> (crescente o decrescente), poi per la prima misura.
    /// Senza, l'ordine è la prima misura decrescente.
    /// </param>
    public string AggregateSql(IReadOnlyList<Colonna> dimensioni, IReadOnlyList<(Colonna? Colonna, FunzioneAggregazione Funzione)> misure, int limite,
        (int Indice, bool Decrescente)? ordine = null)
    {
        var select = new List<string>();
        // I campi di testo si raggruppano senza distinguere maiuscole e minuscole («Milano» e «MILANO» sono un gruppo);
        // il gruppo mostra una sola grafia, sempre la stessa (MIN).
        for (var i = 0; i < dimensioni.Count; i++)
            select.Add($"{(dimensioni[i].IsTesto ? $"MIN({dimensioni[i].Sql})" : dimensioni[i].Sql)} AS \"d{i}\"");
        for (var i = 0; i < misure.Count; i++)
        {
            var (col, fn) = misure[i];
            var espressione = fn switch
            {
                FunzioneAggregazione.Count => col is null ? "count(*)" : $"count({col.Sql})",
                FunzioneAggregazione.Sum => $"sum({col!.Sql})",
                FunzioneAggregazione.Avg => $"avg({col!.Sql})",
                FunzioneAggregazione.Min => $"min({col!.Sql})",
                FunzioneAggregazione.Max => $"max({col!.Sql})",
                _ => throw new QueryException("Funzione di aggregazione non valida"),
            };
            select.Add($"{espressione} AS \"m{i}\"");
        }
        var sql = $"SELECT {string.Join(", ", select)} {From} {_where}";
        if (dimensioni.Count == 0) return sql;
        // Predefinito: prima misura decrescente (i gruppi più rilevanti in testa), poi i raggruppamenti per un ordine stabile.
        // Con un ordinamento scelto, quel raggruppamento va per primo (i gruppi vuoti sempre in fondo), poi lo stesso criterio.
        var gruppi = string.Join(", ", dimensioni.Select(d => d.IsTesto ? $"({d.Sql}) COLLATE NOCASE" : d.Sql));
        string Chiave(int i) => $"\"d{i}\"{(dimensioni[i].IsTesto ? " COLLATE NOCASE" : "")}";
        var criteri = new List<string>();
        if (ordine is { } o)
        {
            if (o.Indice < 0 || o.Indice >= dimensioni.Count) throw new QueryException("Ordinamento su un campo che non è tra i raggruppamenti");
            criteri.Add($"{Chiave(o.Indice)} {(o.Decrescente ? "DESC" : "ASC")} NULLS LAST");
        }
        criteri.Add("\"m0\" DESC NULLS LAST");
        criteri.AddRange(Enumerable.Range(0, dimensioni.Count).Where(i => i != ordine?.Indice).Select(i => $"{Chiave(i)} ASC"));
        return $"{sql} GROUP BY {gruppi} ORDER BY {string.Join(", ", criteri)} LIMIT {Math.Clamp(limite, 1, 500)}";
    }

    public string CountSql() => $"SELECT count(*) {From} {_where}";

    public string IdsSql() => $"SELECT {Alias}.Id {From} {_where} {OrderBy()}";

    /// <summary>Id e valori di ciascuna espressione SQL (colonne v0, v1…) per i record del filtro, con la visibilità.</summary>
    public string ValoriSql(IReadOnlyList<string> espressioni)
    {
        var select = new List<string> { $"{Alias}.Id AS \"id\"" };
        for (var i = 0; i < espressioni.Count; i++) select.Add($"({espressioni[i]}) AS \"v{i}\"");
        return $"SELECT {string.Join(", ", select)} {From} {_where}";
    }

    public string SelectSql(IReadOnlyList<Colonna> cols, bool paged)
    {
        var select = new List<string> { $"{Alias}.Id AS \"id\"", $"{Alias}.Version AS \"version\"" };
        if (_oggettoCustomId is null && _entita == EntitaTipo.Contatto) select.Add("c.AziendaId AS \"aziendaId\"");
        for (var i = 0; i < cols.Count; i++) select.Add($"{cols[i].Sql} AS \"c{i}\"");
        var sql = $"SELECT {string.Join(", ", select)} {From} {_where} {OrderBy()}";
        if (paged)
        {
            var size = Math.Clamp(Query.PageSize, 1, 500);
            var page = Math.Max(1, Query.Page);
            sql += $" LIMIT {size} OFFSET {(page - 1) * size}";
        }
        return sql;
    }
}

public sealed class QueryService(AppDbContext db, IVisibilitaContext vis, ChiaveBlackList hasher)
{
    /// <summary>Visibilità dell'utente di questa richiesta: serve a chi costruisce altre query (export, SharePoint).</summary>
    public IVisibilitaContext Visibilita => vis;

    /// <summary>
    /// Degli id scelti a mano, solo quelli di aziende o contatti visibili all'utente: un id non visibile non deve
    /// finire in una selezione, né contarsi, né far partire un lavoro su un record altrui.
    /// </summary>
    public async Task<List<int>> IdsVisibiliAsync(EntitaTipo e, IEnumerable<int> ids, CancellationToken ct)
    {
        VerificaContestoVisibilita();
        var richiesti = ids.Distinct().ToList();
        return e == EntitaTipo.Azienda
            ? await db.Aziende.AsNoTracking().Where(a => richiesti.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct)
            : await db.Contatti.AsNoTracking().Where(c => richiesti.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
    }

    /// <summary>
    /// I filtri globali di AppDbContext nascondono i record altrui a ogni query di un utente non Admin. Senza un utente
    /// identificato la selezione non deve procedere: si rifiuta invece di contare id non verificati.
    /// </summary>
    private void VerificaContestoVisibilita()
    {
        if (vis.Filtra && string.IsNullOrEmpty(vis.UtenteId))
            throw new UnauthorizedAccessException("Selezione rifiutata: utente non identificato");
    }

    /// <summary>Come <see cref="IdsVisibiliAsync"/>, per i record di un oggetto custom.</summary>
    public async Task<List<int>> IdsOggettoVisibiliAsync(int oggettoId, IEnumerable<int> ids, CancellationToken ct)
    {
        VerificaContestoVisibilita();
        var richiesti = ids.Distinct().ToList();
        return await db.RecordOggetto.AsNoTracking()
            .Where(r => r.OggettoCustomId == oggettoId && richiesti.Contains(r.Id))
            .Select(r => r.Id).ToListAsync(ct);
    }

    /// <summary>Catalogo di chi sta operando: i campi nascosti al suo ruolo non ci sono (fase 7, sicurezza di campo).</summary>
    public async Task<Catalogo> CatalogoAsync(EntitaTipo entita, CancellationToken ct) =>
        await CatalogoBuilder.BuildAsync(db, entita, vis, ct);

    /// <summary>Catalogo di configurazione, senza restrizioni di ruolo: per l'editor dei campi calcolati.</summary>
    public async Task<Catalogo> CatalogoSistemaAsync(EntitaTipo entita, CancellationToken ct) =>
        await CatalogoBuilder.BuildAsync(db, entita, ct);

    public async Task<QueryResult> EseguiAsync(EntitaTipo entita, EntityQuery q, CancellationToken ct) =>
        await EseguiAsync(await CatalogoAsync(entita, ct), entita, q, null, ct);

    public async Task<QueryResult> EseguiAsync(EntitaTipo entita, EntityQuery q, IReadOnlyList<int>? ordineRecenti, CancellationToken ct) =>
        await EseguiAsync(await CatalogoAsync(entita, ct), entita, q, ordineRecenti, ct);

    /// <summary>Come sopra, ma con un catalogo già costruito: serve alle anteprime dei campi calcolati.</summary>
    public async Task<QueryResult> EseguiAsync(Catalogo catalogo, EntitaTipo entita, EntityQuery q, CancellationToken ct) =>
        await EseguiAsync(catalogo, entita, q, null, ct);

    public async Task<QueryResult> EseguiAsync(Catalogo catalogo, EntitaTipo entita, EntityQuery q,
        IReadOnlyList<int>? ordineRecenti, CancellationToken ct) =>
        await EseguiAsync(new SqlQuery(catalogo, entita, q, vis, ordineRecenti), ct);

    public async Task<QueryResult> EseguiCustomAsync(int oggettoId, EntityQuery q, CancellationToken ct) =>
        await EseguiAsync(new SqlQuery(await CatalogoBuilder.BuildCustomAsync(db, oggettoId, vis, ct: ct), oggettoId, q, vis), ct);

    public async Task<QueryResult> EseguiCustomAsync(int oggettoId, EntityQuery q, IReadOnlyList<int>? ordineRecenti, CancellationToken ct) =>
        await EseguiAsync(new SqlQuery(await CatalogoBuilder.BuildCustomAsync(db, oggettoId, vis, ct: ct), oggettoId, q, vis, ordineRecenti), ct);

    public async Task<QueryResult> EseguiCustomAsync(Catalogo cat, int oggettoId, EntityQuery q, CancellationToken ct) =>
        await EseguiAsync(new SqlQuery(cat, oggettoId, q, vis), ct);

    private async Task<QueryResult> EseguiAsync(SqlQuery sql, CancellationToken ct)
    {
        var cols = sql.ColonneSelezionate();
        var total = Convert.ToInt64(await ScalarAsync(sql.CountSql(), sql.Parameters, ct), CultureInfo.InvariantCulture);
        var rows = new List<Dictionary<string, object?>>();
        await foreach (var r in LeggiAsync(sql, cols, paged: true, ct)) rows.Add(r);
        if (cols.Any(c => c.Virtuale)) await RiempiVirtualiAsync(sql.Entita, rows, ct);
        return new QueryResult(total, rows, cols.Select(c => c.Key).ToList());
    }

    /// <summary>Colonne che non stanno nel database: la contattabilità si calcola sulle righe della pagina, in batch.</summary>
    private async Task RiempiVirtualiAsync(EntitaTipo entita, List<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        var ids = rows.Select(r => (int)r["id"]!).ToArray();
        var servizio = new AntiCrm.Api.Features.BlackList.ContattabilitaService(db, hasher);
        if (entita == EntitaTipo.Contatto)
        {
            var esiti = await servizio.ValutaContattiAsync(ids, ct);
            foreach (var r in rows) r["contattabilita"] = esiti.TryGetValue((int)r["id"]!, out var e) ? AntiCrm.Api.Features.BlackList.ContattabilitaService.Riepilogo(e) : null;
        }
        else if (entita == EntitaTipo.Azienda)
        {
            var esiti = await servizio.ValutaAziendeAsync(ids, ct);
            foreach (var r in rows) r["contattabilita"] = esiti.TryGetValue((int)r["id"]!, out var e) ? AntiCrm.Api.Features.BlackList.ContattabilitaService.Riepilogo(e) : null;
        }
    }

    public const int MaxMisure = 3;
    public const int MaxDimensioni = 3;
    public const int MaxGruppi = 200;

    /// <summary>
    /// Aggrega le righe filtrate di Azienda/Contatto (o di un oggetto custom): da 0 a 3 raggruppamenti e 1–3 misure
    /// (funzione + colonna). SUM/AVG/MIN/MAX richiedono una colonna numerica; COUNT conta le righe o i valori non nulli.
    /// </summary>
    public async Task<AggregazioneResult> AggregaAsync(Catalogo catalogo, EntitaTipo entita, int? oggettoId, EntityQuery filtro,
        IReadOnlyList<string> dimensioni, IReadOnlyList<(string? Colonna, string Funzione)> misure, CancellationToken ct,
        (int Indice, bool Decrescente)? ordine = null)
    {
        var (dims, ms) = Valida(catalogo, dimensioni, misure);
        var sql = oggettoId is { } id ? new SqlQuery(catalogo, id, filtro, vis) : new SqlQuery(catalogo, entita, filtro, vis);
        await using var cmd = await CommandAsync(sql.AggregateSql(dims, ms, MaxGruppi, ordine), sql.Parameters, ct);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var righe = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync(ct))
        {
            var riga = new Dictionary<string, object?>();
            for (var i = 0; i < dims.Count; i++)
                riga[$"d{i}"] = reader.IsDBNull(i) ? null : Converti(dims[i], reader.GetValue(i));
            for (var i = 0; i < ms.Count; i++)
                riga[$"m{i}"] = reader.IsDBNull(dims.Count + i) ? null : Convert.ToDouble(reader.GetValue(dims.Count + i), CultureInfo.InvariantCulture);
            righe.Add(riga);
        }
        var etichette = ms.Select(m => $"{m.Funzione.ToString().ToUpperInvariant()}{(m.Colonna is null ? "" : $" {m.Colonna.Label}")}").ToList();
        return new AggregazioneResult(dims.Select(d => d.Label).ToList(), dims.Select(d => d.Tipo).ToList(), etichette, righe);
    }

    private static (List<Colonna> Dimensioni, List<(Colonna? Colonna, FunzioneAggregazione Funzione)> Misure) Valida(
        Catalogo catalogo, IReadOnlyList<string> dimensioni, IReadOnlyList<(string? Colonna, string Funzione)> misure)
    {
        if (misure.Count is < 1 or > MaxMisure) throw new QueryException($"Servono da 1 a {MaxMisure} misure");
        if (dimensioni.Count > MaxDimensioni) throw new QueryException($"Al massimo {MaxDimensioni} campi di raggruppamento");
        var dims = new List<Colonna>();
        foreach (var d in dimensioni)
        {
            var col = catalogo.Trova(d) ?? throw new QueryException($"Campo non raggruppabile: {d}");
            if (col.Virtuale) throw new QueryException($"Campo non raggruppabile: {col.Label}");
            if (dims.Any(x => x.Key == col.Key)) throw new QueryException($"Campo di raggruppamento ripetuto: {col.Label}");
            dims.Add(col);
        }
        var ms = new List<(Colonna?, FunzioneAggregazione)>();
        foreach (var (colonna, funzione) in misure)
        {
            if (!Enum.TryParse<FunzioneAggregazione>(funzione, ignoreCase: true, out var fn) || !Enum.IsDefined(fn))
                throw new QueryException($"Funzione non valida: {funzione}");
            Colonna? col = null;
            if (!string.IsNullOrWhiteSpace(colonna))
            {
                col = catalogo.Trova(colonna) ?? throw new QueryException($"Campo non aggregabile: {colonna}");
                if (col.Virtuale) throw new QueryException($"Campo non aggregabile: {col.Label}");
            }
            if (fn != FunzioneAggregazione.Count)
            {
                if (col is null) throw new QueryException($"{fn.ToString().ToUpperInvariant()} richiede una colonna");
                if (col.Tipo != TipoColonna.Numero)
                    throw new QueryException($"{fn.ToString().ToUpperInvariant()} richiede una colonna numerica: «{col.Label}» non lo è");
            }
            ms.Add((col, fn));
        }
        return (dims, ms);
    }

    public async Task<List<int>> IdsAsync(EntitaTipo entita, EntityQuery q, CancellationToken ct)
    {
        var sql = new SqlQuery(await CatalogoAsync(entita, ct), entita, q, vis);
        var ids = new List<int>();
        await using var cmd = await CommandAsync(sql.IdsSql(), sql.Parameters, ct);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) ids.Add(reader.GetInt32(0));
        return ids;
    }

    /// <summary>Id dei record di un oggetto custom che rispondono al filtro, con la visibilità dell'utente.</summary>
    public async Task<List<int>> IdsOggettoAsync(int oggettoId, EntityQuery q, CancellationToken ct)
    {
        var sql = new SqlQuery(await CatalogoBuilder.BuildCustomAsync(db, oggettoId, vis, null, ct), oggettoId, q, vis);
        var ids = new List<int>();
        await using var cmd = await CommandAsync(sql.IdsSql(), sql.Parameters, ct);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) ids.Add(reader.GetInt32(0));
        return ids;
    }

    public async Task<Catalogo> CatalogoOggettoAsync(int oggettoId, CancellationToken ct) =>
        await CatalogoBuilder.BuildCustomAsync(db, oggettoId, vis, null, ct);

    /// <summary>Valuta le espressioni (da <see cref="Espressione.Compila"/>) per i record del filtro: id → valori testuali, nell'ordine ricevuto.</summary>
    public async Task<Dictionary<int, string?[]>> ValoriAsync(SqlQuery sql, IReadOnlyList<string> espressioni, CancellationToken ct)
    {
        var valori = new Dictionary<int, string?[]>();
        await using var cmd = await CommandAsync(sql.ValoriSql(espressioni), sql.Parameters, ct);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var riga = new string?[espressioni.Count];
            for (var i = 0; i < riga.Length; i++)
                riga[i] = reader.IsDBNull(i + 1) ? null : Convert.ToString(reader.GetValue(i + 1), CultureInfo.InvariantCulture);
            valori[reader.GetInt32(0)] = riga;
        }
        return valori;
    }

    public async IAsyncEnumerable<Dictionary<string, object?>> LeggiAsync(SqlQuery sql, IReadOnlyList<Colonna> cols, bool paged,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await using var cmd = await CommandAsync(sql.SelectSql(cols, paged), sql.Parameters, ct);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var offset = sql.ColumnOffset;
        while (await reader.ReadAsync(ct))
        {
            var row = new Dictionary<string, object?>(cols.Count + 3)
            {
                ["id"] = reader.GetInt32(0),
                ["version"] = reader.GetInt32(1),
            };
            if (offset == 3) row["aziendaId"] = reader.GetInt32(2);
            for (var i = 0; i < cols.Count; i++)
            {
                var v = reader.IsDBNull(offset + i) ? null : reader.GetValue(offset + i);
                row[cols[i].Key] = Converti(cols[i], v);
            }
            yield return row;
        }
    }

    private static object? Converti(Colonna c, object? v) => v switch
    {
        null => null,
        _ when c.Tipo == TipoColonna.Booleano => Convert.ToInt64(v, CultureInfo.InvariantCulture) != 0,
        // Una data senza ora (campo Data) resta «yyyy-MM-dd»: come istante UTC si sposterebbe col fuso orario.
        _ when c.Tipo == TipoColonna.Data && v is string { Length: 10 } giorno && DateOnly.TryParseExact(giorno, "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _) => giorno,
        _ when c.Tipo == TipoColonna.Data && v is string s && DateTime.TryParse(s, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) => DateTime.SpecifyKind(d, DateTimeKind.Utc),
        _ when c.Tipo is TipoColonna.Numero or TipoColonna.Valuta or TipoColonna.Percentuale => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        _ => v,
    };

    private async Task<object?> ScalarAsync(string sql, IReadOnlyList<(string, object)> ps, CancellationToken ct)
    {
        await using var cmd = await CommandAsync(sql, ps, ct);
        return await cmd.ExecuteScalarAsync(ct);
    }

    private async Task<DbCommand> CommandAsync(string sql, IReadOnlyList<(string Name, object Value)> ps, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        foreach (var (name, value) in ps)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value;
            cmd.Parameters.Add(p);
        }
        return cmd;
    }
}
