using AntiCrm.Enrichment.LinkedIn;

namespace AntiCrm.Enrichment.Tests;

/// <summary>L'ordine delle categorie è la priorità con cui «Trova referenti» propone i contatti.</summary>
public class RuoliOrdineTests
{
    private static PersonEntry Persona(string nome, string ruolo) => new()
    {
        Name = nome,
        Role = ruolo,
        LinkedInUrl = $"https://www.linkedin.com/in/{nome.Replace(' ', '-').ToLowerInvariant()}/",
    };

    /// <summary>Ordine di categorie con la direzione tecnica (ultima) portata in cima.</summary>
    private static int[] TecnicaPerPrima()
    {
        var ultima = People.CategorieRuoliDescrizioni.Length - 1;
        return [ultima, .. Enumerable.Range(0, ultima)];
    }

    [Fact]
    public void OrdinePredefinito_VenditePrimaDiTecnica()
    {
        var vendite = People.MatchTargetRole("Sales Director");
        var tecnica = People.MatchTargetRole("CTO");
        Assert.NotNull(vendite);
        Assert.NotNull(tecnica);
        Assert.True(vendite < tecnica, $"vendite ({vendite}) dovrebbe venire prima di CTO ({tecnica})");
    }

    [Fact]
    public void OrdinePersonalizzato_CambiaLaPriorita()
    {
        var patterns = People.PatternsInOrdine(TecnicaPerPrima());
        var tecnica = People.MatchTargetRole("CTO", patterns);
        var vendite = People.MatchTargetRole("Sales Director", patterns);
        Assert.NotNull(tecnica);
        Assert.NotNull(vendite);
        Assert.True(tecnica < vendite, $"CTO ({tecnica}) dovrebbe venire prima delle vendite ({vendite})");
        // Un ruolo fuori elenco resta senza priorità in qualunque ordine.
        Assert.Null(People.MatchTargetRole("Software Engineer", patterns));
    }

    [Fact]
    public void ConPriorita_OrdinaLePersoneSecondoLOrdineScelto()
    {
        var persone = new[]
        {
            Persona("Anna Vendite", "Sales Director"),
            Persona("Bruno Tecnico", "CTO"),
            Persona("Carla Sviluppo", "Software Engineer"),
        };

        var predefinite = People.ConPriorita(persone);
        Assert.Equal(["Anna Vendite", "Bruno Tecnico"], predefinite.Select(x => x.Persona.Name));
        Assert.True(predefinite[0].Priorita < predefinite[1].Priorita);

        var tecniche = People.ConPriorita(persone, TecnicaPerPrima());
        Assert.Equal(["Bruno Tecnico", "Anna Vendite"], tecniche.Select(x => x.Persona.Name));
        Assert.True(tecniche[0].Priorita < tecniche[1].Priorita);

        // Un ordine incompleto o con indici ignoti non rompe: le categorie mancanti restano in coda.
        var parziale = People.ConPriorita(persone, [People.CategorieRuoliDescrizioni.Length - 1]);
        Assert.Equal(["Bruno Tecnico", "Anna Vendite"], parziale.Select(x => x.Persona.Name));
        var ignoto = People.ConPriorita(persone, [999]);
        Assert.Equal(["Anna Vendite", "Bruno Tecnico"], ignoto.Select(x => x.Persona.Name));
    }

    [Theory]
    [InlineData("Head of Partnerships at Acme", true)]
    [InlineData("CEO & Founder", true)]
    [InlineData("Direttore Commerciale", true)]
    [InlineData("Software Engineer", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Categoria_del_ruolo_in_ordine_di_codice(string? ruolo, bool trovata)
    {
        var i = People.CategoriaDi(ruolo);
        Assert.Equal(trovata, i is not null);
        // La categoria coincide con la priorità nell'ordine di codice: la prima categoria che corrisponde.
        if (i is { } indice) Assert.Equal(indice, Enumerable.Range(0, People.RoleCategories.Length)
            .First(k => People.PatternsInOrdine([k]).Take(People.RoleCategories[k].Patterns.Length).Any(r => r.IsMatch(ruolo!))));
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Co-Owner at Acme")]
    [InlineData("Proprietario")]
    [InlineData("Proprietaria")]
    [InlineData("Titolare")]
    public void Proprietario_e_sinonimi_stanno_nella_categoria_del_vertice(string ruolo) =>
        Assert.Equal(People.CategoriaVertice, People.CategoriaDi(ruolo));

    [Fact]
    public void Impronta_delle_categorie_e_stabile()
    {
        Assert.Equal(16, People.ImprontaCategorie.Length);
        Assert.Equal(People.ImprontaCategorie, People.ImprontaCategorie);
    }
}
