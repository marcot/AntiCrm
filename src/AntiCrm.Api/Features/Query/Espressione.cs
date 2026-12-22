using System.Globalization;
using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Features.Query;

public sealed class EspressioneException(string messaggio) : Exception(messaggio);

/// <summary>
/// Compila un sottoinsieme di sintassi Excel in un'espressione SQLite di sola lettura.
/// L'espressione dell'utente non finisce mai nel SQL: viene analizzata in un albero, i riferimenti ai campi
/// si risolvono solo nel catalogo (che è già una whitelist) e i letterali diventano costanti SQL.
/// </summary>
public static partial class Espressione
{
    public const int LunghezzaMassima = 2000;
    public const int ProfonditaMassimaNodi = 200;
    /// <summary>Quanti campi calcolati possono incatenarsi prima di dichiarare un ciclo.</summary>
    public const int LivelliMassimi = 3;

    [GeneratedRegex(@"\[([^\[\]]{1,80})\]")] public static partial Regex RegexRiferimento();

    /// <summary>Funzioni supportate, per la guida dell'editor e per i messaggi di errore.</summary>
    public static readonly (string Nome, string Firma, string Descrizione)[] Funzioni =
    [
        ("IF", "IF(condizione; se vero; se falso)", "Sceglie fra due valori"),
        ("IFS", "IFS(cond1; val1; cond2; val2; …; altrimenti)", "Sceglie il primo valore con condizione vera"),
        ("IFERROR", "IFERROR(valore; se vuoto)", "Usa il secondo valore quando il primo è vuoto (es. divisione per zero)"),
        ("AND", "AND(a; b; …)", "Vero se tutte le condizioni sono vere"),
        ("OR", "OR(a; b; …)", "Vero se almeno una condizione è vera"),
        ("NOT", "NOT(a)", "Inverte una condizione"),
        ("ISBLANK", "ISBLANK(valore)", "Vero se il campo è vuoto"),
        ("TRIM", "TRIM(testo)", "Toglie gli spazi all'inizio e alla fine"),
        ("SLUG", "SLUG(testo)", "Minuscolo senza accenti, spazi, apostrofi, trattini, punti e underscore (per confrontare nomi ed email)"),
        ("UPPER", "UPPER(testo)", "Maiuscolo"),
        ("LOWER", "LOWER(testo)", "Minuscolo"),
        ("LEN", "LEN(testo)", "Numero di caratteri"),
        ("LEFT", "LEFT(testo; n)", "Primi n caratteri"),
        ("RIGHT", "RIGHT(testo; n)", "Ultimi n caratteri"),
        ("MID", "MID(testo; da; quanti)", "Sottostringa a partire dalla posizione indicata (1 = primo)"),
        ("SUBSTITUTE", "SUBSTITUTE(testo; cerca; sostituisci)", "Sostituisce tutte le occorrenze"),
        ("FIND", "FIND(cerca; testo)", "Posizione della prima occorrenza (0 se non c'è)"),
        ("CONCAT", "CONCAT(a; b; …)", "Concatena; come l'operatore &"),
        ("TEXT", "TEXT(numero; \"0.00\")", "Numero in testo (formati: 0, 0.0, 0.00, 0.000, 0%)"),
        ("VALUE", "VALUE(testo)", "Testo in numero (accetta la virgola decimale italiana)"),
        ("ROUND", "ROUND(numero; decimali)", "Arrotonda"),
        ("ABS", "ABS(numero)", "Valore assoluto"),
        ("INT", "INT(numero)", "Parte intera (verso il basso, come Excel)"),
        ("CEILING", "CEILING(numero; passo)", "Arrotonda per eccesso al passo indicato"),
        ("FLOOR", "FLOOR(numero; passo)", "Arrotonda per difetto al passo indicato"),
        ("MAX", "MAX(a; b; …)", "Il maggiore fra i valori indicati"),
        ("MIN", "MIN(a; b; …)", "Il minore fra i valori indicati"),
        ("TODAY", "TODAY()", "Data di oggi (ora italiana)"),
        ("DATE", "DATE(valore)", "Data da un valore data/ISO"),
        ("YEAR", "YEAR(data)", "Anno"),
        ("MONTH", "MONTH(data)", "Mese"),
        ("DAY", "DAY(data)", "Giorno"),
    ];

    /// <summary>Funzioni di Excel riconosciute ma non supportate: messaggio mirato invece di "sconosciuta".</summary>
    public static readonly string[] FunzioniEscluse =
    [
        "VLOOKUP", "HLOOKUP", "XLOOKUP", "LOOKUP", "MATCH", "INDEX", "SUMIF", "SUMIFS", "COUNTIF", "COUNTIFS",
        "AVERAGEIF", "AVERAGEIFS", "SUM", "SUMPRODUCT", "INDIRECT", "OFFSET", "FILTER", "SORT", "UNIQUE", "TEXTJOIN",
    ];

    /// <summary>Le chiavi di campo usate dall'espressione (dentro le parentesi quadre).</summary>
    public static IReadOnlyList<string> Riferimenti(string espressione) =>
        RegexRiferimento().Matches(espressione ?? "").Select(m => m.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    [GeneratedRegex(@"([A-Za-z_][A-Za-z0-9_.]*)\s*\(")] private static partial Regex RegexNomeFunzione();

    /// <summary>Le funzioni di Excel non supportate si riconoscono prima dell'analisi: il messaggio è più utile.</summary>
    private static void RifiutaFunzioniEscluse(string espressione)
    {
        foreach (Match m in RegexNomeFunzione().Matches(espressione))
        {
            var nome = m.Groups[1].Value;
            if (FunzioniEscluse.Contains(nome, StringComparer.OrdinalIgnoreCase))
                throw new EspressioneException($"La funzione {nome.ToUpperInvariant()} non è supportata in questa versione: usa IF, IFERROR, AND, OR, NOT e le altre funzioni dell'elenco");
        }
    }

    /// <summary>Espressione SQL (senza SELECT) per il tipo di risultato indicato.</summary>
    public static string Compila(string espressione, Catalogo catalogo, TipoCampoCalcolato tipo)
    {
        if (string.IsNullOrWhiteSpace(espressione)) throw new EspressioneException("Espressione vuota");
        if (espressione.Length > LunghezzaMassima) throw new EspressioneException($"Espressione troppo lunga (massimo {LunghezzaMassima} caratteri)");
        RifiutaFunzioniEscluse(espressione);
        var nodo = new Parser(Tokenizza(espressione), catalogo).Leggi();
        return tipo switch
        {
            TipoCampoCalcolato.Numero => SqlNumero(nodo),
            TipoCampoCalcolato.Data => $"date({SqlTesto(nodo)})",
            TipoCampoCalcolato.Booleano => $"(CASE WHEN {SqlBooleano(nodo)} THEN 1 ELSE 0 END)",
            _ => SqlTesto(nodo),
        };
    }

    /// <summary>Il messaggio leggibile di un errore di espressione, altrimenti null.</summary>
    public static string? Messaggio(Exception ex) => ex is EspressioneException ? ex.Message : null;

    // ---- tipi statici

    private enum TipoNodo { Testo, Numero, Data, Booleano }

    private static TipoNodo TipoDi(Colonna c) => c.Tipo switch
    {
        TipoColonna.Numero => TipoNodo.Numero,
        TipoColonna.Data => TipoNodo.Data,
        TipoColonna.Booleano => TipoNodo.Booleano,
        _ => TipoNodo.Testo,
    };

    // ---- albero

    private abstract record Nodo(TipoNodo Tipo);
    private sealed record NodoNumero(double Valore) : Nodo(TipoNodo.Numero);
    private sealed record NodoTesto(string Valore) : Nodo(TipoNodo.Testo);
    private sealed record NodoBooleano(bool Valore) : Nodo(TipoNodo.Booleano);
    private sealed record NodoCampo(Colonna Colonna) : Nodo(TipoDi(Colonna));
    private sealed record NodoOperazione(string Op, Nodo A, Nodo B) : Nodo(
        Op switch
        {
            "&" => TipoNodo.Testo,
            "=" or "<>" or "<" or "<=" or ">" or ">=" => TipoNodo.Booleano,
            _ => TipoNodo.Numero,
        });
    private sealed record NodoNegazione(Nodo A) : Nodo(TipoNodo.Numero);
    private sealed record NodoFunzione(string Nome, IReadOnlyList<Nodo> Args, TipoNodo Tipo) : Nodo(Tipo);

    // ---- SQL

    private static string NumeroSql(double v) =>
        double.IsFinite(v) ? v.ToString("R", CultureInfo.InvariantCulture) : throw new EspressioneException("Numero non valido");

    private static string TestoSql(string v) => "'" + v.Replace("'", "''") + "'";

    /// <summary>Valore come testo: i numeri perdono gli zeri inutili, i booleani diventano Sì/No.</summary>
    private static string SqlTesto(Nodo n) => n switch
    {
        NodoTesto t => TestoSql(t.Valore),
        NodoNumero x => NumeroSql(x.Valore),
        NodoBooleano b => b.Valore ? "1" : "0",
        _ when n.Tipo == TipoNodo.Numero => $"rtrim(rtrim(printf('%.10f', {Sql(n)}), '0'), '.')",
        _ when n.Tipo == TipoNodo.Booleano => $"(CASE WHEN {Sql(n)} THEN 'Sì' ELSE 'No' END)",
        _ => $"coalesce(CAST({Sql(n)} AS TEXT), '')",
    };

    private static string SqlNumero(Nodo n) => n switch
    {
        NodoNumero x => NumeroSql(x.Valore),
        NodoBooleano b => b.Valore ? "1" : "0",
        _ when n.Tipo is TipoNodo.Numero or TipoNodo.Booleano => $"CAST({Sql(n)} AS REAL)",
        _ => $"CAST(NULLIF(trim(CAST({Sql(n)} AS TEXT)), '') AS REAL)",
    };

    private static string SqlIntero(Nodo n) => $"CAST(round({SqlNumero(n)}) AS INTEGER)";

    private static string SqlBooleano(Nodo n) => n switch
    {
        NodoBooleano b => b.Valore ? "1" : "0",
        _ when n.Tipo == TipoNodo.Booleano => Sql(n),
        _ when n.Tipo is TipoNodo.Numero or TipoNodo.Data => $"({SqlNumero(n)} <> 0)",
        _ => $"trim(coalesce(CAST({Sql(n)} AS TEXT), '')) NOT IN ('', '0', 'no', 'false', 'FALSO')",
    };

    private static string Sql(Nodo n) => n switch
    {
        NodoNumero x => NumeroSql(x.Valore),
        NodoTesto t => TestoSql(t.Valore),
        NodoBooleano b => b.Valore ? "1" : "0",
        NodoCampo c => c.Colonna.Sql,
        NodoNegazione u => $"(-{SqlNumero(u.A)})",
        NodoOperazione o => SqlOperazione(o),
        NodoFunzione f => SqlFunzione(f),
        _ => throw new EspressioneException("Espressione non valida"),
    };

    private static string SqlOperazione(NodoOperazione o)
    {
        switch (o.Op)
        {
            case "&":
                return $"({SqlTesto(o.A)} || {SqlTesto(o.B)})";
            case "-" when o.A.Tipo == TipoNodo.Data && o.B.Tipo == TipoNodo.Data:
                // Come Excel: la differenza fra due date è in giorni.
                return $"(julianday({SqlTesto(o.A)}) - julianday({SqlTesto(o.B)}))";
            case "=":
            case "<>":
            case "<":
            case "<=":
            case ">":
            case ">=":
                // Excel confronta il testo senza distinguere maiuscole e minuscole; i numeri restano numeri.
                var numerico = o.A.Tipo == TipoNodo.Numero || o.B.Tipo == TipoNodo.Numero
                    || (o.A.Tipo == TipoNodo.Booleano && o.B.Tipo == TipoNodo.Booleano);
                var a = numerico ? SqlNumero(o.A) : SqlTesto(o.A);
                var b = numerico ? SqlNumero(o.B) : SqlTesto(o.B);
                return $"({a} {o.Op} {b} COLLATE NOCASE)";
            case "/":
                return $"({SqlNumero(o.A)} / NULLIF({SqlNumero(o.B)}, 0))";
            case "^":
                return $"power({SqlNumero(o.A)}, {SqlNumero(o.B)})";
            default:
                return $"({SqlNumero(o.A)} {o.Op} {SqlNumero(o.B)})";
        }
    }

    private static string SqlFunzione(NodoFunzione f)
    {
        var a = f.Args;
        Arity(f.Nome, a.Count);
        string A(int i) => Sql(a[i]);
        string T(int i) => SqlTesto(a[i]);
        string N(int i) => SqlNumero(a[i]);
        switch (f.Nome)
        {
            case "IF": return $"CASE WHEN {SqlBooleano(a[0])} THEN {A(1)} ELSE {A(2)} END";
            case "IFS":
            {
                var pezzi = new List<string>();
                var fine = a.Count % 2 == 1 ? a.Count - 1 : a.Count;
                for (var i = 0; i < fine; i += 2) pezzi.Add($"WHEN {SqlBooleano(a[i])} THEN {A(i + 1)}");
                var altrimenti = a.Count % 2 == 1 ? A(a.Count - 1) : "NULL";
                return $"CASE {string.Join(" ", pezzi)} ELSE {altrimenti} END";
            }
            case "IFERROR": return $"coalesce({A(0)}, {A(1)})";
            case "AND": return $"({string.Join(" AND ", a.Select(SqlBooleano))})";
            case "OR": return $"({string.Join(" OR ", a.Select(SqlBooleano))})";
            case "NOT": return $"(NOT {SqlBooleano(a[0])})";
            case "ISBLANK": return $"({A(0)} IS NULL OR (typeof({A(0)}) = 'text' AND trim({A(0)}) = ''))";
            case "TRIM": return $"trim({T(0)})";
            case "SLUG": return SqlSlug(T(0));
            case "UPPER": return $"upper({T(0)})";
            case "LOWER": return $"lower({T(0)})";
            case "LEN": return $"length({T(0)})";
            case "LEFT": return $"substr({T(0)}, 1, max(0, {SqlIntero(a[1])}))";
            case "RIGHT": return $"substr({T(0)}, -max(0, {SqlIntero(a[1])}))";
            case "MID": return $"substr({T(0)}, max(1, {SqlIntero(a[1])}), max(0, {SqlIntero(a[2])}))";
            case "SUBSTITUTE": return $"replace({T(0)}, {T(1)}, {T(2)})";
            case "FIND": return $"instr({T(1)}, {T(0)})";
            case "CONCAT": return "(" + string.Join(" || ", a.Select(SqlTesto)) + ")";
            case "TEXT":
            {
                if (a.Count == 1) return SqlTesto(a[0]);
                var formato = a[1] is NodoTesto t ? t.Valore : throw new EspressioneException("TEXT richiede un formato fra virgolette (es. \"0.00\")");
                return Formato(formato, N(0));
            }
            case "VALUE":
            {
                // Accetta "1.234,56" e "1234.56".
                var x = T(0);
                return $"CAST(CASE WHEN instr({x}, ',') > 0 THEN replace(replace({x}, '.', ''), ',', '.') ELSE {x} END AS REAL)";
            }
            case "ROUND": return a.Count > 1 ? $"round({N(0)}, {SqlIntero(a[1])})" : $"round({N(0)})";
            case "ABS": return $"abs({N(0)})";
            case "INT": return $"floor({N(0)})";
            case "CEILING": return a.Count > 1 ? $"(ceil({N(0)} / NULLIF({N(1)}, 0)) * {N(1)})" : $"ceil({N(0)})";
            case "FLOOR": return a.Count > 1 ? $"(floor({N(0)} / NULLIF({N(1)}, 0)) * {N(1)})" : $"floor({N(0)})";
            case "MAX": return $"max({string.Join(", ", Enumerable.Range(0, a.Count).Select(N))})";
            case "MIN": return $"min({string.Join(", ", Enumerable.Range(0, a.Count).Select(N))})";
            case "TODAY": return $"date('now', {TestoSql(OffsetLocale())})";
            case "DATE": return $"date({T(0)})";
            case "YEAR": return $"CAST(strftime('%Y', {T(0)}) AS INTEGER)";
            case "MONTH": return $"CAST(strftime('%m', {T(0)}) AS INTEGER)";
            case "DAY": return $"CAST(strftime('%d', {T(0)}) AS INTEGER)";
            default: throw new EspressioneException($"Funzione non supportata: {f.Nome}");
        }
    }

    private static readonly (string Da, string A)[] SostituzioniSlug =
    [
        ("àáâäãå", "a"), ("ÀÁÂÄÃÅ", "a"), ("èéêë", "e"), ("ÈÉÊË", "e"), ("ìíîï", "i"), ("ÌÍÎÏ", "i"),
        ("òóôöõ", "o"), ("ÒÓÔÖÕ", "o"), ("ùúûü", "u"), ("ÙÚÛÜ", "u"), ("çÇ", "c"), ("ñÑ", "n"),
        (" ", ""), ("'", ""), ("’", ""), ("-", ""), (".", ""), ("_", ""),
    ];

    /// <summary>
    /// Forma confrontabile di un testo: tolti accenti e separatori, poi minuscolo (il lower di SQLite non tocca le maiuscole accentate,
    /// per questo le sostituzioni coprono entrambe le forme).
    /// </summary>
    private static string SqlSlug(string testo)
    {
        var sql = testo;
        foreach (var (da, a) in SostituzioniSlug)
            foreach (var carattere in da)
                sql = $"replace({sql}, {TestoSql(carattere.ToString())}, {TestoSql(a)})";
        return $"lower({sql})";
    }

    /// <summary>Numero di argomenti ammesso per ogni funzione: un errore chiaro vale più di un IndexOutOfRange.</summary>
    private static void Arity(string nome, int dati)
    {
        var (min, max) = nome switch
        {
            "IF" => (3, 3),
            "IFS" => (3, (int?)null),
            "IFERROR" => (2, 2),
            "AND" or "OR" or "MAX" or "MIN" => (2, (int?)null),
            "CONCAT" => (1, (int?)null),
            "NOT" or "ISBLANK" or "TRIM" or "SLUG" or "UPPER" or "LOWER" or "LEN" or "VALUE" or "ABS" or "INT"
                or "DATE" or "YEAR" or "MONTH" or "DAY" => (1, 1),
            "ROUND" or "CEILING" or "FLOOR" or "TEXT" => (1, 2),
            "LEFT" or "RIGHT" or "FIND" => (2, 2),
            "MID" or "SUBSTITUTE" => (3, 3),
            "TODAY" => (0, 0),
            _ => (0, (int?)null),
        };
        if (dati < min || (max is { } m && dati > m))
        {
            var quanti = min == max ? $"{min}" : max is null ? $"almeno {min}" : $"da {min} a {max}";
            throw new EspressioneException($"{nome} richiede {quanti} argomenti (ne ha {dati})");
        }
    }

    private static string Formato(string formato, string x) => formato switch
    {
        "0" => $"printf('%.0f', {x})",
        "0.0" => $"printf('%.1f', {x})",
        "0.00" => $"printf('%.2f', {x})",
        "0.000" => $"printf('%.3f', {x})",
        "0%" => $"printf('%.0f%%', {x} * 100)",
        "0.0%" => $"printf('%.1f%%', {x} * 100)",
        "0.00%" => $"printf('%.2f%%', {x} * 100)",
        _ => throw new EspressioneException($"Formato non supportato: \"{formato}\". Usa 0, 0.0, 0.00, 0.000, 0%, 0.0% o 0.00%"),
    };

    /// <summary>Le date si mostrano in ora italiana come nel resto dell'app (l'offset cambia con l'ora legale).</summary>
    private static string OffsetLocale()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
            var minuti = (int)tz.GetUtcOffset(DateTime.UtcNow).TotalMinutes;
            return minuti == 0 ? "+0 minutes" : $"{(minuti > 0 ? "+" : "-")}{Math.Abs(minuti)} minutes";
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return "+0 minutes";
        }
    }

    // ---- analisi

    private enum TT { Numero, Testo, Nome, Riferimento, Operatore, Apri, Chiudi, Virgola, Fine }

    private sealed record Token(TT Tipo, string Testo, int Posizione);

    private static List<Token> Tokenizza(string s)
    {
        var t = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
            {
                var inizio = i;
                while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++;
                t.Add(new Token(TT.Numero, s[inizio..i], inizio));
                continue;
            }
            if (c == '"')
            {
                var inizio = i;
                var sb = new System.Text.StringBuilder();
                i++;
                while (true)
                {
                    if (i >= s.Length) throw new EspressioneException($"Virgolette non chiuse (posizione {inizio + 1})");
                    if (s[i] == '"')
                    {
                        if (i + 1 < s.Length && s[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(s[i]);
                    i++;
                }
                t.Add(new Token(TT.Testo, sb.ToString(), inizio));
                continue;
            }
            if (c == '[')
            {
                var fine = s.IndexOf(']', i + 1);
                if (fine < 0) throw new EspressioneException($"Parentesi quadra non chiusa (posizione {i + 1})");
                t.Add(new Token(TT.Riferimento, s[(i + 1)..fine].Trim(), i));
                i = fine + 1;
                continue;
            }
            if (char.IsAsciiLetter(c) || c == '_')
            {
                var inizio = i;
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '.')) i++;
                t.Add(new Token(TT.Nome, s[inizio..i], inizio));
                continue;
            }
            switch (c)
            {
                case '<':
                    if (i + 1 < s.Length && s[i + 1] == '>') { t.Add(new Token(TT.Operatore, "<>", i)); i += 2; continue; }
                    if (i + 1 < s.Length && s[i + 1] == '=') { t.Add(new Token(TT.Operatore, "<=", i)); i += 2; continue; }
                    t.Add(new Token(TT.Operatore, "<", i)); i++; continue;
                case '>':
                    if (i + 1 < s.Length && s[i + 1] == '=') { t.Add(new Token(TT.Operatore, ">=", i)); i += 2; continue; }
                    t.Add(new Token(TT.Operatore, ">", i)); i++; continue;
                case '+': case '-': case '*': case '/': case '^': case '&': case '=':
                    t.Add(new Token(TT.Operatore, c.ToString(), i)); i++; continue;
                case '(': t.Add(new Token(TT.Apri, "(", i)); i++; continue;
                case ')': t.Add(new Token(TT.Chiudi, ")", i)); i++; continue;
                case ',': case ';':
                    t.Add(new Token(TT.Virgola, c.ToString(), i)); i++; continue;
                default:
                    throw new EspressioneException($"Carattere non ammesso: \"{c}\" (posizione {i + 1})");
            }
        }
        t.Add(new Token(TT.Fine, "", s.Length));
        return t;
    }

    private sealed class Parser(List<Token> token, Catalogo catalogo)
    {
        private int _i;
        private int _nodi;

        private Token Corrente => token[_i];
        private bool Operatore(string op) => Corrente.Tipo == TT.Operatore && Corrente.Testo == op;
        private bool Nome(string nome) => Corrente.Tipo == TT.Nome && string.Equals(Corrente.Testo, nome, StringComparison.OrdinalIgnoreCase);

        private Token Prendi()
        {
            if (++_nodi > ProfonditaMassimaNodi) throw new EspressioneException("Espressione troppo complessa");
            return token[_i++];
        }

        public Nodo Leggi()
        {
            var n = Or();
            if (Corrente.Tipo != TT.Fine) throw new EspressioneException(Atteso($"Fine dell'espressione"));
            return n;
        }

        private string Atteso(string cosa) => Corrente.Tipo == TT.Virgola && Corrente.Testo == ","
            ? $"Virgola non attesa (posizione {Corrente.Posizione + 1}): separa gli argomenti delle funzioni con ; oppure , e usa il punto per i decimali"
            : $"Atteso {cosa} (posizione {Corrente.Posizione + 1})";

        private Nodo Or()
        {
            var n = And();
            while (Nome("OR")) { Prendi(); n = new NodoFunzione("OR", [n, And()], TipoNodo.Booleano); }
            return n;
        }

        private Nodo And()
        {
            var n = Not();
            while (Nome("AND")) { Prendi(); n = new NodoFunzione("AND", [n, Not()], TipoNodo.Booleano); }
            return n;
        }

        private Nodo Not() => Nome("NOT")
            ? new NodoFunzione("NOT", [BloccaE(Not)], TipoNodo.Booleano)
            : Confronto();

        private Nodo BloccaE(Func<Nodo> f) { Prendi(); return f(); }

        private Nodo Confronto()
        {
            var n = Concatenazione();
            while (Corrente.Tipo == TT.Operatore && Corrente.Testo is "=" or "<>" or "<" or "<=" or ">" or ">=")
            {
                var op = Prendi().Testo;
                n = new NodoOperazione(op, n, Concatenazione());
            }
            return n;
        }

        private Nodo Concatenazione()
        {
            var n = Addizione();
            while (Operatore("&")) { Prendi(); n = new NodoOperazione("&", n, Addizione()); }
            return n;
        }

        private Nodo Addizione()
        {
            var n = Moltiplicazione();
            while (Operatore("+") || Operatore("-")) { var op = Prendi().Testo; n = new NodoOperazione(op, n, Moltiplicazione()); }
            return n;
        }

        private Nodo Moltiplicazione()
        {
            var n = Potenza();
            while (Operatore("*") || Operatore("/")) { var op = Prendi().Testo; n = new NodoOperazione(op, n, Potenza()); }
            return n;
        }

        private Nodo Potenza()
        {
            var n = Unario();
            while (Operatore("^")) { Prendi(); n = new NodoOperazione("^", n, Unario()); }
            return n;
        }

        private Nodo Unario()
        {
            if (Operatore("-")) { Prendi(); return new NodoNegazione(Unario()); }
            if (Operatore("+")) { Prendi(); return Unario(); }
            return Primario();
        }

        private Nodo Primario()
        {
            switch (Corrente.Tipo)
            {
                case TT.Numero:
                {
                    var t = Prendi().Testo;
                    if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                        throw new EspressioneException($"Numero non valido: {t}");
                    return new NodoNumero(d);
                }
                case TT.Testo:
                    return new NodoTesto(Prendi().Testo);
                case TT.Riferimento:
                {
                    var chiave = Prendi().Testo;
                    var col = catalogo.Trova(chiave) ?? throw new EspressioneException($"Campo sconosciuto: [{chiave}]");
                    return new NodoCampo(col);
                }
                case TT.Apri:
                {
                    Prendi();
                    var n = Or();
                    if (Corrente.Tipo != TT.Chiudi) throw new EspressioneException($"Parentesi non chiusa (posizione {Corrente.Posizione + 1})");
                    Prendi();
                    return n;
                }
                case TT.Nome:
                    return NomeOFunzione();
                default:
                    throw new EspressioneException(Corrente.Tipo == TT.Fine
                        ? "Espressione incompleta"
                        : $"Atteso un valore (posizione {Corrente.Posizione + 1})");
            }
        }

        private Nodo NomeOFunzione()
        {
            var nome = Corrente.Testo;
            if (string.Equals(nome, "TRUE", StringComparison.OrdinalIgnoreCase)) { Prendi(); return new NodoBooleano(true); }
            if (string.Equals(nome, "FALSE", StringComparison.OrdinalIgnoreCase)) { Prendi(); return new NodoBooleano(false); }
            if (FunzioniEscluse.Contains(nome, StringComparer.OrdinalIgnoreCase))
                throw new EspressioneException($"La funzione {nome.ToUpperInvariant()} non è supportata in questa versione: usa IF, IFERROR, AND, OR, NOT e le altre funzioni dell'elenco");
            if (!Funzioni.Any(f => string.Equals(f.Nome, nome, StringComparison.OrdinalIgnoreCase)))
                throw new EspressioneException($"Funzione sconosciuta: {nome}. Scrivi [chiave] fra parentesi quadre per riferirti a un campo");
            Prendi();
            if (Corrente.Tipo != TT.Apri) throw new EspressioneException($"Attese le parentesi dopo {nome.ToUpperInvariant()} (posizione {Corrente.Posizione + 1})");
            Prendi();
            var args = new List<Nodo>();
            if (Corrente.Tipo != TT.Chiudi)
            {
                while (true)
                {
                    args.Add(Or());
                    if (Corrente.Tipo == TT.Virgola) { Prendi(); continue; }
                    break;
                }
            }
            if (Corrente.Tipo != TT.Chiudi) throw new EspressioneException($"Parentesi non chiusa nella funzione {nome.ToUpperInvariant()}");
            Prendi();
            return new NodoFunzione(nome.ToUpperInvariant(), args, TipoFunzione(nome, args));
        }

        private static TipoNodo TipoFunzione(string nome, List<Nodo> args) => nome.ToUpperInvariant() switch
        {
            "IF" or "IFS" or "IFERROR" => args.Count > 0 ? args[^1].Tipo : TipoNodo.Numero,
            "AND" or "OR" or "NOT" or "ISBLANK" => TipoNodo.Booleano,
            "TRIM" or "SLUG" or "UPPER" or "LOWER" or "LEFT" or "RIGHT" or "MID" or "SUBSTITUTE" or "CONCAT" or "TEXT" => TipoNodo.Testo,
            "TODAY" or "DATE" => TipoNodo.Data,
            _ => TipoNodo.Numero,
        };
    }
}
