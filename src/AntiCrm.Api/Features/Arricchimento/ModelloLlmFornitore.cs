using AntiCrm.Api.Features.Admin;
using AntiCrm.Enrichment.Company;

namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Il modello linguistico configurato <em>adesso</em>: legge le impostazioni (Setup › Impostazioni (Modello AI, Ricerca web, Email), con
/// ripiego sulle variabili d'ambiente) e costruisce il provider al primo uso, tenendolo in cache finché la
/// configurazione non cambia — così cambiare la chiave dalla UI ha effetto senza riavviare.
/// </summary>
public sealed class ModelloLlmFornitore(IServiceScopeFactory scopes, IHttpClientFactory http)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _impronta;
    private IModelloLlm? _modello;

    public async Task<IModelloLlm?> ModelloAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var config = await scope.ServiceProvider.GetRequiredService<ImpostazioniApplicazione>().ConfigLlmAsync(ct);
        var impronta = ImpostazioniApplicazione.Impronta(config);
        await _lock.WaitAsync(ct);
        try
        {
            if (_impronta != impronta)
            {
                _modello = ModelloLlmScelta.Crea(config, () => http.CreateClient("modello-llm"));
                _impronta = impronta;
            }
            return _modello;
        }
        finally { _lock.Release(); }
    }

    /// <summary>Svuota la cache (dopo un salvataggio delle impostazioni).</summary>
    public async Task RinnovaAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            _impronta = null;
            _modello = null;
        }
        finally { _lock.Release(); }
    }
}
