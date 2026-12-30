using System.Net;
using System.Text;
using System.Xml.Linq;
using AntiCrm.Api.Features.Odoo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Odoo simulato su XML-RPC (/xmlrpc/2/common e /xmlrpc/2/object): login e chiavi in <see cref="Utenti"/>, partner in
/// <see cref="Partner"/>. Con <see cref="Guasto"/> ogni chiamata fallisce come una rete caduta.
/// </summary>
public sealed class OdooFinto : HttpMessageHandler
{
    public const int UidUtente = 7;

    /// <summary>login → chiave API riconosciuta.</summary>
    public Dictionary<string, string> Utenti { get; } = [];
    /// <summary>Partner di res.partner, con i nomi di campo di Odoo.</summary>
    public List<Dictionary<string, object?>> Partner { get; } = [];
    public List<Dictionary<string, object?>> AccountTypes { get; } = [];
    public List<Dictionary<string, object?>> Categories { get; } = [];
    public bool Guasto { get; set; }

    public void Azzera()
    {
        Utenti.Clear();
        Partner.Clear();
        AccountTypes.Clear();
        Categories.Clear();
        AccountTypes.Add(new() { ["id"] = 1, ["name"] = "Partner" });
        Categories.Add(new() { ["id"] = 2, ["name"] = "OiERRE" });
        Guasto = false;
        WriteDateAttuale = "2026-10-13 10:00:00";
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (Guasto) throw new HttpRequestException("Odoo non raggiungibile (simulato)");
        var xml = XDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
        var metodo = xml.Root!.Element("methodName")!.Value;
        var parametri = xml.Root.Element("params")!.Elements("param")
            .Select(p => XmlRpc.LeggiValore(p.Element("value")!)).ToList();

        try
        {
            object? risultato = metodo switch
            {
                "authenticate" => Autentica(parametri),
                "execute_kw" => EseguiKw(parametri),
                _ => throw new OdooFaultException(1, $"Metodo non simulato: {metodo}"),
            };
            return Risposta(new XElement("methodResponse",
                new XElement("params", new XElement("param", XmlRpc.Valore(risultato)))));
        }
        catch (OdooFaultException ex)
        {
            return Risposta(new XElement("methodResponse",
                new XElement("fault", XmlRpc.Valore(new Dictionary<string, object?> { ["faultCode"] = ex.Codice, ["faultString"] = ex.Message }))));
        }
    }

    private object Autentica(List<object?> p)
    {
        var login = (string)p[1]!;
        var chiave = (string)p[2]!;
        return Utenti.TryGetValue(login, out var attesa) && attesa == chiave ? UidUtente : false;
    }

    private object EseguiKw(List<object?> p)
    {
        var uid = p[1] is int u ? u : 0;
        var chiave = (string)p[2]!;
        if (uid != UidUtente || !Utenti.Values.Contains(chiave))
            throw new OdooFaultException(2, "AccessError: credenziali non valide per la chiamata");
        var modello = (string)p[3]!;
        var metodo = (string)p[4]!;
        var argomenti = (List<object?>)p[5]!;
        return metodo switch
        {
            "search_read" => Cerca(modello, argomenti),
            "write" => Scrivi(argomenti),
            "create" => Crea(modello, argomenti),
            "fields_get" => CampiPartner(),
            _ => throw new OdooFaultException(3, $"Metodo non simulato: {metodo}"),
        };
    }

    /// <summary>Data di ultima modifica simulata: ogni scrittura la aggiorna, come Odoo.</summary>
    public string WriteDateAttuale { get; set; } = "2026-10-13 10:00:00";

    private object Cerca(string modello, List<object?> argomenti)
    {
        var archivio = modello switch
        {
            "res.partner" => Partner,
            "res.partner.account.type" => AccountTypes,
            "res.partner.category" => Categories,
            _ => throw new OdooFaultException(3, $"Modello non simulato: {modello}"),
        };
        // Dominio: lista di condizioni [campo, operatore, valore], in AND. Operatori simulati: ilike, =ilike e =.
        var condizioni = ((List<object?>)argomenti[0]!).Cast<List<object?>>();
        return archivio
            .Where(d => condizioni.All(c => Soddisfa(d, c)))
            .Cast<object?>()
            .ToList();
    }

    /// <summary>write: argomenti = [[id], valori]. Un valore false svuota il campo, come in Odoo.</summary>
    private object Scrivi(List<object?> argomenti)
    {
        var ids = ((List<object?>)argomenti[0]!).Cast<int>().ToHashSet();
        var valori = (Dictionary<string, object?>)argomenti[1]!;
        foreach (var partner in Partner.Where(d => ids.Contains((int)d["id"]!)))
        {
            foreach (var (campo, valore) in valori) partner[campo] = valore;
            partner["write_date"] = WriteDateAttuale;
        }
        return true;
    }

    /// <summary>create: argomenti = [valori]. Restituisce l'id del nuovo record.</summary>
    private object Crea(string modello, List<object?> argomenti)
    {
        var valori = (Dictionary<string, object?>)argomenti[0]!;
        var archivio = modello switch
        {
            "res.partner" => Partner,
            "res.partner.account.type" => AccountTypes,
            "res.partner.category" => Categories,
            _ => throw new OdooFaultException(3, $"Modello non simulato: {modello}"),
        };
        var id = archivio.Count == 0 ? 1000 : archivio.Max(d => (int)d["id"]!) + 1;
        var nuovo = new Dictionary<string, object?>(valori) { ["id"] = id };
        if (modello == "res.partner") nuovo["write_date"] = WriteDateAttuale;
        archivio.Add(nuovo);
        return id;
    }

    /// <summary>fields_get: i campi di res.partner usati dai test, con tipo e sola lettura.</summary>
    private static Dictionary<string, object?> CampiPartner() => new()
    {
        ["name"] = new Dictionary<string, object?> { ["type"] = "char", ["readonly"] = false },
        ["email"] = new Dictionary<string, object?> { ["type"] = "char", ["readonly"] = false },
        ["phone"] = new Dictionary<string, object?> { ["type"] = "char", ["readonly"] = false },
        ["function"] = new Dictionary<string, object?> { ["type"] = "char", ["readonly"] = false },
        ["website"] = new Dictionary<string, object?> { ["type"] = "char", ["readonly"] = false },
        ["comment"] = new Dictionary<string, object?> { ["type"] = "text", ["readonly"] = false },
        ["city"] = new Dictionary<string, object?> { ["type"] = "char", ["readonly"] = false },
        ["credit_limit"] = new Dictionary<string, object?> { ["type"] = "float", ["readonly"] = false },
        ["x_sola_lettura"] = new Dictionary<string, object?> { ["type"] = "char", ["readonly"] = true },
        ["x_studio_source"] = new Dictionary<string, object?>
        {
            ["type"] = "selection", ["readonly"] = false,
            ["selection"] = new object[] { new object[] { "Mass mailing", "Mass mailing" } },
        },
    };

    private static bool Soddisfa(Dictionary<string, object?> partner, List<object?> condizione)
    {
        var campo = (string)condizione[0]!;
        var operatore = (string)condizione[1]!;
        var atteso = condizione[2];
        var reale = partner.GetValueOrDefault(campo);
        return operatore switch
        {
            "ilike" => reale is string s && s.Contains((string)atteso!, StringComparison.OrdinalIgnoreCase),
            // Come in Odoo: «%» e «_» sono jolly anche con =ilike.
            "=ilike" => reale is string e && System.Text.RegularExpressions.Regex.IsMatch(e,
                "^" + System.Text.RegularExpressions.Regex.Escape((string)atteso!).Replace("%", ".*").Replace("_", ".") + "$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline),
            "=" => Equals(reale, atteso),
            _ => throw new OdooFaultException(3, $"Operatore non simulato: {operatore}"),
        };
    }

    private static HttpResponseMessage Risposta(XElement corpo) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(new XDocument(corpo).ToString(), Encoding.UTF8, "text/xml"),
    };
}

/// <summary>L'applicazione di prova con Odoo simulato al posto dell'istanza reale.</summary>
public sealed class OdooApp : TestApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<OdooFinto>();
            s.AddHttpClient("odoo").ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<OdooFinto>());
        });
    }
}
