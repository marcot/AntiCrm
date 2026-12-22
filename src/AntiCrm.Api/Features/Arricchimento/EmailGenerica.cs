namespace AntiCrm.Api.Features.Arricchimento;

/// <summary>
/// Riconosce le email non nominali (info@, contatti@…). Usa la stessa lista del campo calcolato «Email Generica»
/// e della colonna «Email contatto principale generica» (<see cref="Data.Seeder.PartiLocaliGeneriche"/>), così
/// l'arricchimento e i filtri dell'elenco concordano sempre su cosa è generico.
/// </summary>
public static class EmailGenerica
{
    private static readonly HashSet<string> Parti = new(
        Data.Seeder.PartiLocaliGeneriche.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    public static bool Is(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var e = email.Trim();
        var at = e.IndexOf('@');
        return at > 0 && Parti.Contains(e[..at]);
    }
}
