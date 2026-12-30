namespace AntiCrm.Api.Domain;

/// <summary>
/// Entità che hanno già catalogo, campi core, default e permessi completi. Le altre sono in arrivo: finché non lo sono,
/// ogni percorso che le riceverebbe fallisce con un errore esplicito invece di usare silenziosamente i dati di Contatto.
/// Un'entità passa in <see cref="Completi"/> solo quando il suo percorso è completo, con i relativi test.
/// </summary>
public static class EntitaTipoSupporto
{
    public static readonly IReadOnlySet<EntitaTipo> Completi = new HashSet<EntitaTipo> { EntitaTipo.Azienda, EntitaTipo.Contatto };

    public static bool Supportata(EntitaTipo entita) => Completi.Contains(entita);

    public static void Verifica(EntitaTipo entita, string dove)
    {
        if (!Supportata(entita)) throw new NotSupportedException($"{dove}: «{entita}» non è ancora supportata");
    }
}
