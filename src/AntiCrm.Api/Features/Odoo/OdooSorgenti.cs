using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Features.Odoo;

/// <summary>
/// Campi AntiCRM che la mappatura può scrivere verso Odoo. Sono solo campi del record, testuali:
/// la lettura avviene dalle colonne, così la scrittura non dipende dalla visibilità delle colonne personalizzate.
/// </summary>
public static class SorgentiOdoo
{
    public const string Azienda = "azienda";
    public const string Contatto = "contatto";

    private static readonly (string Chiave, string Etichetta)[] SorgentiAzienda =
    [
        ("ragioneSociale", "Ragione sociale"),
        ("sito", "Sito"),
        ("telefono", "Telefono"),
        ("citta", "Città"),
        ("provincia", "Provincia"),
        ("regione", "Regione"),
        ("nazione", "Nazione"),
        ("paese", "Paese"),
        ("linkedInAzienda", "LinkedIn aziendale"),
        ("note", "Note"),
    ];

    private static readonly (string Chiave, string Etichetta)[] SorgentiContatto =
    [
        ("nome", "Nome"),
        ("cognome", "Cognome"),
        ("nomeCompleto", "Nome completo"),
        ("telefono", "Telefono"),
        ("ruolo", "Ruolo"),
        ("linkedIn", "LinkedIn"),
    ];

    public static IReadOnlyList<(string Chiave, string Etichetta)> Per(string entita) =>
        entita == Azienda ? SorgentiAzienda : SorgentiContatto;

    public static bool Esiste(string entita, string chiave) => Per(entita).Any(s => s.Chiave == chiave);

    public static string? Etichetta(string entita, string chiave) => Per(entita).FirstOrDefault(s => s.Chiave == chiave).Etichetta;

    public static string? Valore(Azienda a, string chiave) => chiave switch
    {
        "ragioneSociale" => a.RagioneSociale,
        "sito" => a.Sito,
        "telefono" => a.Telefono,
        "citta" => a.Citta,
        "provincia" => a.Provincia,
        "regione" => a.Regione,
        "nazione" => a.Nazione,
        "paese" => a.Paese,
        "linkedInAzienda" => a.LinkedInAzienda,
        "note" => a.Note,
        _ => null,
    };

    /// <summary>Email del contatto non compare tra le sorgenti: è la chiave con cui la persona si trova in Odoo.</summary>
    public static string? Valore(Contatto c, string chiave) => chiave switch
    {
        "nome" => c.Nome,
        "cognome" => c.Cognome,
        "nomeCompleto" => string.Join(' ', new[] { c.Nome, c.Cognome }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim(),
        "telefono" => c.Telefono,
        "ruolo" => c.Ruolo,
        "linkedIn" => c.LinkedIn,
        _ => null,
    };

    /// <summary>Il valore da scrivere: spazi tolti, vuoto diventa null (che in Odoo cancella il campo).</summary>
    public static string? Pulito(string? valore) => string.IsNullOrWhiteSpace(valore) ? null : valore.Trim();
}
