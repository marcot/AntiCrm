using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Entita;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// azienda.classifica-tipo: ricava il Tipo azienda dai campi dell'Azienda con il classificatore locale e lo scrive
/// direttamente. Senza segnali chiari non scrive nulla: il Tipo resta vuoto e verrà rivalutato al prossimo salvataggio.
/// </summary>
public sealed class ClassificaTipoAzienda : IArricchimento
{
    public const string TipoJob = OrigineJob.TipoClassificaTipoAzienda;

    public string Tipo => TipoJob;
    public EntitaTipo Entita => EntitaTipo.Azienda;
    public string Nome => "Classifica tipo azienda";
    public string Descrizione => "Ricava il Tipo azienda (System Integrator, Software House, Consulenza, Agenzia, Rivenditore) dai campi dell'azienda. Non scrive se i dati non bastano.";
    public string Risorsa => Risorse.Locale;
    public double SecondiStimati => 0.05;
    public Task<string?> NonDisponibileAsync(IServiceProvider sp, CancellationToken ct) => Task.FromResult<string?>(null);

    public async Task<EsitoArricchimento> EseguiAsync(ContestoItem ctx, CancellationToken ct)
    {
        var a = await ctx.Db.Aziende.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ctx.EntitaId, ct)
            ?? throw new ArricchimentoException(TipoErrore.NonTrovato, "Azienda inesistente");
        // Anche dal job automatico: nel frattempo il Tipo può essere arrivato da un utente o da un altro job.
        if (a.TipoAzienda is not null)
            return EsitoArricchimento.Saltato($"Il tipo azienda è già impostato ({a.TipoAzienda})", EsitiItem.GiaAggiornato);

        var risultato = ClassificatoreTipoAzienda.Classifica(new TestiClassificazione(
            a.RagioneSociale, Custom(a.CustomFields, "descrizione_servizi"), Custom(a.CustomFields, "competenze_data_database"),
            Custom(a.CustomFields, "partnership_tecnologiche"), a.Note, a.Settore));
        if (risultato is null)
            return EsitoArricchimento.Saltato("Dati insufficienti o ambigui per classificare il tipo azienda", EsitiItem.PrerequisitoMancante);

        var tipo = risultato.Tipo.ToString();
        return new EsitoArricchimento
        {
            Codice = EsitiItem.Elaborato,
            Riepilogo = $"Tipo azienda: {tipo} · {risultato.Evidenze}",
            Grezzo = new { Tipo = tipo, risultato.Punteggio, risultato.Evidenze },
            AggiornamentiDiretti = (db, rif) =>
            {
                var t = db.Aziende.First(x => x.Id == a.Id);
                // Un utente può averlo impostato mentre il job era in esecuzione: non si sovrascrive mai un valore esistente.
                if (t.TipoAzienda is null) EntityWriter.ImpostaAzienda(t, "tipoAzienda", tipo, rif, new ErroriValidazione());
            },
        };
    }

    private static string? Custom(string json, string chiave)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(chiave, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
