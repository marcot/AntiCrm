using System.Text.RegularExpressions;

namespace AntiCrm.Api.Domain;

/// <summary>Sigle delle province italiane, per normalizzare valori come "Treviso (TV)" o "Milano".</summary>
public static partial class Province
{
    private static readonly Dictionary<string, string> PerNome = new()
    {
        ["agrigento"] = "AG", ["alessandria"] = "AL", ["ancona"] = "AN", ["aosta"] = "AO", ["valle d aosta"] = "AO", ["arezzo"] = "AR",
        ["ascoli piceno"] = "AP", ["asti"] = "AT", ["avellino"] = "AV", ["bari"] = "BA", ["barletta andria trani"] = "BT",
        ["belluno"] = "BL", ["benevento"] = "BN", ["bergamo"] = "BG", ["biella"] = "BI", ["bologna"] = "BO", ["bolzano"] = "BZ",
        ["bozen"] = "BZ", ["brescia"] = "BS", ["brindisi"] = "BR", ["cagliari"] = "CA", ["caltanissetta"] = "CL", ["campobasso"] = "CB",
        ["caserta"] = "CE", ["catania"] = "CT", ["catanzaro"] = "CZ", ["chieti"] = "CH", ["como"] = "CO", ["cosenza"] = "CS",
        ["cremona"] = "CR", ["crotone"] = "KR", ["cuneo"] = "CN", ["enna"] = "EN", ["fermo"] = "FM", ["ferrara"] = "FE",
        ["firenze"] = "FI", ["foggia"] = "FG", ["forli cesena"] = "FC", ["forli"] = "FC", ["frosinone"] = "FR", ["genova"] = "GE",
        ["gorizia"] = "GO", ["grosseto"] = "GR", ["imperia"] = "IM", ["isernia"] = "IS", ["la spezia"] = "SP", ["l aquila"] = "AQ",
        ["latina"] = "LT", ["lecce"] = "LE", ["lecco"] = "LC", ["livorno"] = "LI", ["lodi"] = "LO", ["lucca"] = "LU",
        ["macerata"] = "MC", ["mantova"] = "MN", ["massa carrara"] = "MS", ["massa"] = "MS", ["matera"] = "MT", ["messina"] = "ME",
        ["milano"] = "MI", ["modena"] = "MO", ["monza e brianza"] = "MB", ["monza"] = "MB", ["napoli"] = "NA", ["novara"] = "NO",
        ["nuoro"] = "NU", ["oristano"] = "OR", ["padova"] = "PD", ["palermo"] = "PA", ["parma"] = "PR", ["pavia"] = "PV",
        ["perugia"] = "PG", ["pesaro e urbino"] = "PU", ["pesaro"] = "PU", ["pescara"] = "PE", ["piacenza"] = "PC", ["pisa"] = "PI",
        ["pistoia"] = "PT", ["pordenone"] = "PN", ["potenza"] = "PZ", ["prato"] = "PO", ["ragusa"] = "RG", ["ravenna"] = "RA",
        ["reggio calabria"] = "RC", ["reggio di calabria"] = "RC", ["reggio emilia"] = "RE", ["reggio nell emilia"] = "RE",
        ["rieti"] = "RI", ["rimini"] = "RN", ["roma"] = "RM", ["rovigo"] = "RO", ["salerno"] = "SA", ["sassari"] = "SS",
        ["savona"] = "SV", ["siena"] = "SI", ["siracusa"] = "SR", ["sondrio"] = "SO", ["sud sardegna"] = "SU", ["taranto"] = "TA",
        ["teramo"] = "TE", ["terni"] = "TR", ["torino"] = "TO", ["trapani"] = "TP", ["trento"] = "TN", ["treviso"] = "TV",
        ["trieste"] = "TS", ["udine"] = "UD", ["varese"] = "VA", ["venezia"] = "VE", ["verbano cusio ossola"] = "VB",
        ["verbania"] = "VB", ["vercelli"] = "VC", ["verona"] = "VR", ["vibo valentia"] = "VV", ["vicenza"] = "VI", ["viterbo"] = "VT",
    };

    private static readonly HashSet<string> Sigle = [.. PerNome.Values];

    private static readonly Dictionary<string, string> RegioniPerSigla = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CH"] = "Abruzzo", ["AQ"] = "Abruzzo", ["PE"] = "Abruzzo", ["TE"] = "Abruzzo",
        ["MT"] = "Basilicata", ["PZ"] = "Basilicata",
        ["CS"] = "Calabria", ["CZ"] = "Calabria", ["KR"] = "Calabria", ["RC"] = "Calabria", ["VV"] = "Calabria",
        ["AV"] = "Campania", ["BN"] = "Campania", ["CE"] = "Campania", ["NA"] = "Campania", ["SA"] = "Campania",
        ["BO"] = "Emilia-Romagna", ["FC"] = "Emilia-Romagna", ["FE"] = "Emilia-Romagna", ["MO"] = "Emilia-Romagna",
        ["PR"] = "Emilia-Romagna", ["PC"] = "Emilia-Romagna", ["RA"] = "Emilia-Romagna", ["RE"] = "Emilia-Romagna", ["RN"] = "Emilia-Romagna",
        ["GO"] = "Friuli-Venezia Giulia", ["PN"] = "Friuli-Venezia Giulia", ["TS"] = "Friuli-Venezia Giulia", ["UD"] = "Friuli-Venezia Giulia",
        ["FR"] = "Lazio", ["LT"] = "Lazio", ["RI"] = "Lazio", ["RM"] = "Lazio", ["VT"] = "Lazio",
        ["GE"] = "Liguria", ["IM"] = "Liguria", ["SP"] = "Liguria", ["SV"] = "Liguria",
        ["BG"] = "Lombardia", ["BS"] = "Lombardia", ["CO"] = "Lombardia", ["CR"] = "Lombardia", ["LC"] = "Lombardia",
        ["LO"] = "Lombardia", ["MN"] = "Lombardia", ["MI"] = "Lombardia", ["MB"] = "Lombardia", ["PV"] = "Lombardia",
        ["SO"] = "Lombardia", ["VA"] = "Lombardia",
        ["AN"] = "Marche", ["AP"] = "Marche", ["FM"] = "Marche", ["MC"] = "Marche", ["PU"] = "Marche",
        ["CB"] = "Molise", ["IS"] = "Molise",
        ["AL"] = "Piemonte", ["AT"] = "Piemonte", ["BI"] = "Piemonte", ["CN"] = "Piemonte", ["NO"] = "Piemonte",
        ["TO"] = "Piemonte", ["VB"] = "Piemonte", ["VC"] = "Piemonte",
        ["BA"] = "Puglia", ["BT"] = "Puglia", ["BR"] = "Puglia", ["FG"] = "Puglia", ["LE"] = "Puglia", ["TA"] = "Puglia",
        ["CA"] = "Sardegna", ["NU"] = "Sardegna", ["OR"] = "Sardegna", ["SS"] = "Sardegna", ["SU"] = "Sardegna",
        ["AG"] = "Sicilia", ["CL"] = "Sicilia", ["CT"] = "Sicilia", ["EN"] = "Sicilia", ["ME"] = "Sicilia",
        ["PA"] = "Sicilia", ["RG"] = "Sicilia", ["SR"] = "Sicilia", ["TP"] = "Sicilia",
        ["AR"] = "Toscana", ["FI"] = "Toscana", ["GR"] = "Toscana", ["LI"] = "Toscana", ["LU"] = "Toscana",
        ["MS"] = "Toscana", ["PI"] = "Toscana", ["PT"] = "Toscana", ["PO"] = "Toscana", ["SI"] = "Toscana",
        ["BZ"] = "Trentino-Alto Adige", ["TN"] = "Trentino-Alto Adige",
        ["PG"] = "Umbria", ["TR"] = "Umbria",
        ["AO"] = "Valle d'Aosta",
        ["BL"] = "Veneto", ["PD"] = "Veneto", ["RO"] = "Veneto", ["TV"] = "Veneto", ["VE"] = "Veneto",
        ["VR"] = "Veneto", ["VI"] = "Veneto",
    };

    /// <summary>Restituisce la sigla, oppure null se il valore non è riconoscibile.</summary>
    public static string? Sigla(string? valore)
    {
        if (string.IsNullOrWhiteSpace(valore)) return null;
        var v = valore.Trim();
        if (v.Length == 2) return v.ToUpperInvariant();
        var m = SiglaTraParentesi().Match(v);
        if (m.Success) return m.Groups[1].Value.ToUpperInvariant();
        var nome = KeyNormalizer.Intestazione(v);
        return PerNome.GetValueOrDefault(nome);
    }

    public static bool IsSiglaNota(string sigla) => Sigle.Contains(sigla);

    /// <summary>Regione italiana corrispondente alla sigla provinciale, oppure null se non è italiana o nota.</summary>
    public static string? RegioneDaSigla(string? sigla) =>
        sigla is not null ? RegioniPerSigla.GetValueOrDefault(sigla) : null;

    [GeneratedRegex(@"\(([A-Za-z]{2})\)\s*$")] private static partial Regex SiglaTraParentesi();
}
