using System.Xml.Linq;
using AntiCrm.Api.Features.Odoo;

namespace AntiCrm.Api.Tests;

/// <summary>Serializzazione XML-RPC usata per parlare con Odoo.</summary>
public class XmlRpcTests
{
    [Fact]
    public void Richiesta_RoundTrip_RileggeIValoriOriginali()
    {
        var parametri = new object[]
        {
            "prod", 7, true, 2.5, new object[] { "vat", "ilike", "07207120010" },
            new Dictionary<string, object?> { ["limit"] = 20 },
        };

        var xml = XDocument.Parse(XmlRpc.Richiesta("execute_kw", parametri));
        var letti = xml.Root!.Element("params")!.Elements("param")
            .Select(p => XmlRpc.LeggiValore(p.Element("value")!)).ToList();

        Assert.Equal("execute_kw", xml.Root.Element("methodName")!.Value);
        Assert.Equal("prod", letti[0]);
        Assert.Equal(7, letti[1]);
        Assert.Equal(true, letti[2]);
        Assert.Equal(2.5, letti[3]);
        Assert.Equal(new List<object?> { "vat", "ilike", "07207120010" }, letti[4]);
        Assert.Equal(20, ((Dictionary<string, object?>)letti[5]!)["limit"]);
    }

    [Fact]
    public void Leggi_RispostaFalse_RestituisceFalse()
    {
        const string xml = "<methodResponse><params><param><value><boolean>0</boolean></value></param></params></methodResponse>";

        Assert.Equal(false, XmlRpc.Leggi(xml));
    }

    [Fact]
    public void Leggi_Fault_LanciaOdooFaultConCodiceEMessaggio()
    {
        const string xml = "<methodResponse><fault><value><struct>" +
            "<member><name>faultCode</name><value><int>3</int></value></member>" +
            "<member><name>faultString</name><value><string>AccessError: nessun diritto</string></value></member>" +
            "</struct></value></fault></methodResponse>";

        var ex = Assert.Throws<OdooFaultException>(() => XmlRpc.Leggi(xml));

        Assert.Equal(3, ex.Codice);
        Assert.Equal("AccessError: nessun diritto", ex.Message);
    }

    [Fact]
    public void Valore_RifiutaNull()
    {
        Assert.Throws<ArgumentException>(() => XmlRpc.Valore(null));
    }

    [Fact]
    public void LeggiValore_SenzaTipoEsplicitoEStringa()
    {
        Assert.Equal("testo libero", XmlRpc.LeggiValore(new XElement("value", "testo libero")));
    }
}
