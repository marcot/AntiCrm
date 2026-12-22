using System.Text.Json;

namespace AntiCrm.Api.Features.Admin;

/// <summary>Controllo comune ai campi Lista (custom core e oggetti custom): le opzioni in uso non si tolgono.</summary>
public static class OpzioniInUso
{
    /// <summary>Messaggio di blocco con i conteggi per opzione, o null se nessuna opzione tolta è usata.</summary>
    public static async Task<string?> MessaggioAsync(string? attuali, string[]? nuove, Func<string, Task<int>> conta)
    {
        var prima = attuali is null ? [] : JsonSerializer.Deserialize<string[]>(attuali) ?? [];
        var dopo = (nuove ?? []).ToHashSet(StringComparer.Ordinal);
        var usate = new List<string>();
        foreach (var opzione in prima.Where(o => !dopo.Contains(o)))
            if (await conta(opzione) is var n and > 0)
                usate.Add($"«{opzione}» usata da {n} record");
        return usate.Count == 0 ? null
            : $"Non puoi togliere opzioni ancora in uso: {string.Join(", ", usate)}. Cambia prima il valore su quei record";
    }
}
