using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace AntiCrm.Api.Features.Odoo;

/// <summary>Errore restituito da Odoo in una risposta &lt;fault&gt;.</summary>
public sealed class OdooFaultException(int codice, string messaggio) : Exception(messaggio)
{
    public int Codice { get; } = codice;
}

/// <summary>Serializzazione minima di XML-RPC (https://xmlrpc.com/spec.md) per le chiamate di Odoo. Non ammette null.</summary>
public static class XmlRpc
{
    public static string Richiesta(string metodo, IEnumerable<object> parametri)
    {
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement("methodCall",
                new XElement("methodName", metodo),
                new XElement("params", parametri.Select(p => new XElement("param", Valore(p))))));
        return doc.ToString(SaveOptions.DisableFormatting);
    }

    public static XElement Valore(object? valore) => new("value", valore switch
    {
        null => throw new ArgumentException("XML-RPC non ammette valori null"),
        string s => new XElement("string", s),
        bool b => new XElement("boolean", b ? "1" : "0"),
        int i => new XElement("int", i.ToString(CultureInfo.InvariantCulture)),
        double d => new XElement("double", d.ToString(CultureInfo.InvariantCulture)),
        IDictionary<string, object?> dict => new XElement("struct",
            dict.Select(kv => new XElement("member", new XElement("name", kv.Key), Valore(kv.Value)))),
        System.Collections.IEnumerable lista => new XElement("array",
            new XElement("data", lista.Cast<object?>().Select(Valore))),
        _ => throw new ArgumentException($"Tipo non supportato in XML-RPC: {valore.GetType().Name}"),
    });

    /// <summary>Legge una risposta. Lancia <see cref="OdooFaultException"/> se Odoo risponde con un fault.</summary>
    public static object? Leggi(string xml)
    {
        var root = XDocument.Parse(xml).Root ?? throw new XmlException("Risposta XML-RPC vuota");
        if (root.Name.LocalName != "methodResponse") throw new XmlException("Risposta XML-RPC non valida");
        if (root.Element("fault")?.Element("value") is { } fault)
        {
            var dati = LeggiValore(fault) as Dictionary<string, object?> ?? [];
            var codice = dati.TryGetValue("faultCode", out var c) && c is int ci ? ci : 0;
            var messaggio = dati.TryGetValue("faultString", out var m) && m is string ms ? ms : "Errore Odoo";
            throw new OdooFaultException(codice, messaggio);
        }
        var valore = root.Element("params")?.Element("param")?.Element("value")
            ?? throw new XmlException("Risposta XML-RPC senza valore");
        return LeggiValore(valore);
    }

    public static object? LeggiValore(XElement valore)
    {
        // Un <value> senza tipo esplicito è una stringa (regola della specifica).
        if (!valore.HasElements) return valore.Value;
        var tipo = valore.Elements().First();
        return tipo.Name.LocalName switch
        {
            "int" or "i4" or "i8" => int.Parse(tipo.Value, CultureInfo.InvariantCulture),
            "boolean" => tipo.Value == "1",
            "double" => double.Parse(tipo.Value, CultureInfo.InvariantCulture),
            "array" => (tipo.Element("data")?.Elements("value") ?? Enumerable.Empty<XElement>())
                .Select(LeggiValore).ToList(),
            "struct" => tipo.Elements("member").ToDictionary(
                m => m.Element("name")?.Value ?? "",
                m => LeggiValore(m.Element("value") ?? new XElement("value"))),
            "nil" => null,
            _ => tipo.Value,
        };
    }
}
