using System.Text.RegularExpressions;
using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>Testi dell'azienda su cui si basa la classificazione (tutti facoltativi).</summary>
public sealed record TestiClassificazione(
    string? RagioneSociale, string? Descrizione, string? Competenze, string? Partnership, string? Note, string? Settore);

/// <summary>Tipo ricavato, con il punteggio e le evidenze (campo e parole trovate) per spiegare la scelta.</summary>
public sealed record RisultatoClassificazione(TipoAzienda Tipo, double Punteggio, string Evidenze);

/// <summary>
/// Classificatore locale del Tipo azienda: parole chiave pesate sui campi dell'azienda, nessuna rete né modello. Ogni parola
/// chiave vale il suo peso per il peso del campo in cui compare (una volta per campo); vince il tipo col punteggio più alto se
/// supera una soglia minima e distacca il secondo di un margine, altrimenti nessun tipo. «Cliente» e «Altro» non si assegnano mai.
/// </summary>
public static class ClassificatoreTipoAzienda
{
    /// <summary>Punteggio minimo perché un tipo possa essere assegnato.</summary>
    public const double PunteggioMinimo = 4;
    /// <summary>Distacco minimo dal secondo tipo: con scrittura diretta, nel dubbio non si scrive.</summary>
    public const double MargineMinimo = 2;

    private const RegexOptions Opzioni = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private sealed record Regola(Regex Regex, double Peso);

    private static Regola R(string pattern, double peso) => new(new Regex(pattern, Opzioni, TimeSpan.FromMilliseconds(50)), peso);

    // Parole chiave valide in qualunque campo di testo.
    private static readonly (TipoAzienda Tipo, Regola[] Regole)[] Tabella =
    [
        (TipoAzienda.Rivenditore,
        [
            R(@"\brivendit\w*", 3), R(@"\bresellers?\b", 3), R(@"value\s+added\s+reseller", 3),
            R(@"\bdistribut\w+", 2), R(@"\bcommercializz\w+", 2),
            R(@"vendita\s+di\s+(?:software|hardware|licenze|prodotti)", 2),
            R(@"partner\s+(?:ufficiale|certificato|autorizzato|commerciale)", 2),
        ]),
        (TipoAzienda.SoftwareHouse,
        [
            R(@"software\s+house", 4), R(@"produttor\w+\s+di\s+software", 4),
            R(@"(?:sviluppo|sviluppa\w*|realizz\w+|progettazione)\s+(?:di\s+)?(?:software|applicazion\w+|piattaform\w+|app\b)", 3),
            R(@"software\s+(?:verticali|proprietari\w*|su\s+misura|personalizzat\w+)", 2),
            R(@"\bSaaS\b", 2), R(@"prodott\w+\s+software", 2), R(@"app\s+mobile", 1),
        ]),
        (TipoAzienda.SystemIntegrator,
        [
            R(@"system\s+integrat\w+", 4), R(@"integrazione\s+di\s+sistemi", 4),
            R(@"infrastruttur\w+", 2), R(@"\bnetworking\b|reti\s+(?:aziendali|lan)\b", 2),
            R(@"sicurezza\s+informatica|cyber\s?security", 2), R(@"servizi\s+IT\b|\bIT\s+services?\b", 2),
            R(@"managed\s+services?|servizi\s+gestiti", 2), R(@"data\s?cent(?:er|re)", 2),
            R(@"assistenza\s+sistemistica|\bsistemist\w+", 2), R(@"virtualizzazion\w+", 2), R(@"\bcloud\b", 1),
        ]),
        (TipoAzienda.Consulenza,
        [
            R(@"\bconsulen\w+", 2), R(@"\bconsult\w+", 2), R(@"\badvisory\b", 2),
        ]),
        (TipoAzienda.Agenzia,
        [
            R(@"\bagenzia\b(?!\s+(?:immobiliar|assicurativ|di\s+viaggi|per\s+il\s+lavoro|interinal))", 3),
            R(@"\bagency\b", 3), R(@"web\s+agency|digital\s+agency", 3),
            R(@"\bcomunicazione\b", 2), R(@"\bpubblicit\w+", 2), R(@"social\s+media", 2), R(@"\bbranding\b|\bgrafica\b", 1),
        ]),
    ];

    // Indizi che valgono solo nella ragione sociale («Rossi Software Srl», «Alfa Sistemi»).
    private static readonly (TipoAzienda Tipo, Regola[] Regole)[] SoloRagioneSociale =
    [
        (TipoAzienda.SoftwareHouse, [R(@"\bsoftware\b|\bsoft\b|\bapps?\b", 2)]),
        (TipoAzienda.SystemIntegrator, [R(@"\binformatic\w*|\bsistemi\b|\bsystems?\b|\bnetworks?\b|\bIT\b", 2)]),
        (TipoAzienda.Rivenditore, [R(@"\btrading\b|\bdistribuzione\b", 2)]),
    ];

    private static readonly (string Nome, double Peso, Func<TestiClassificazione, string?> Valore)[] Campi =
    [
        ("descrizione servizi", 3, t => t.Descrizione),
        ("competenze", 2, t => t.Competenze),
        ("partnership tecnologiche", 1, t => t.Partnership),
        ("ragione sociale", 2, t => t.RagioneSociale),
        ("settore", 2, t => t.Settore),
        ("note", 1, t => t.Note),
    ];

    /// <summary>Tipo più probabile, oppure null se i testi mancano, non danno segnali o danno segnali ambigui.</summary>
    public static RisultatoClassificazione? Classifica(TestiClassificazione testi)
    {
        var punteggi = new Dictionary<TipoAzienda, double>();
        var evidenze = new Dictionary<TipoAzienda, List<string>>();

        void Valuta(TipoAzienda tipo, Regola regola, string nomeCampo, double pesoCampo, string testo)
        {
            Match m;
            try { m = regola.Regex.Match(testo); }
            catch (RegexMatchTimeoutException) { return; }
            if (!m.Success) return;
            punteggi[tipo] = punteggi.GetValueOrDefault(tipo) + regola.Peso * pesoCampo;
            if (!evidenze.TryGetValue(tipo, out var lista)) evidenze[tipo] = lista = [];
            if (lista.Count < 4) lista.Add($"«{m.Value.Trim()}» ({nomeCampo})");
        }

        foreach (var (nome, peso, valore) in Campi)
        {
            if (valore(testi) is not { } testo || string.IsNullOrWhiteSpace(testo)) continue;
            // Testi molto lunghi (note importate): le prime migliaia di caratteri bastano e tengono il costo prevedibile.
            if (testo.Length > 4000) testo = testo[..4000];
            foreach (var (tipo, regole) in Tabella)
                foreach (var regola in regole) Valuta(tipo, regola, nome, peso, testo);
            if (nome == "ragione sociale")
                foreach (var (tipo, regole) in SoloRagioneSociale)
                    foreach (var regola in regole) Valuta(tipo, regola, nome, peso, testo);
        }

        var ordinati = punteggi.OrderByDescending(x => x.Value).ThenBy(x => (int)x.Key).ToList();
        if (ordinati.Count == 0 || ordinati[0].Value < PunteggioMinimo) return null;
        var secondo = ordinati.Count > 1 ? ordinati[1].Value : 0;
        if (ordinati[0].Value - secondo < MargineMinimo) return null;
        var vincitore = ordinati[0].Key;
        return new RisultatoClassificazione(vincitore, ordinati[0].Value, string.Join(", ", evidenze[vincitore]));
    }
}
