using ClosedXML.Excel;

namespace AntiCrm.Api.Features.Import;

/// <summary>
/// Foglio Excel di partenza per l'import: le intestazioni sono esattamente le etichette dei campi di destinazione,
/// così il passo «Associa le colonne» le riconosce da solo. Il primo foglio ha solo le intestazioni (nessuna riga
/// d'esempio, che verrebbe importata per sbaglio); il secondo spiega ogni colonna.
/// </summary>
public static class TemplateImport
{
    public const string NomeFoglioDati = "Import";

    private static readonly Dictionary<string, (string Cosa, string Esempio)> Indicazioni = new()
    {
        ["azienda.crmKey"] = ("Identificativo AntiCrm dell'azienda: serve solo per aggiornare record già esportati da AntiCrm. Lascia vuoto per i nuovi.", "AZ-000123"),
        ["azienda.partitaIva"] = ("11 cifre, anche con prefisso IT. È la chiave migliore per riconoscere un'azienda già presente.", "01234567890"),
        ["azienda.ragioneSociale"] = ("Obbligatoria per creare una nuova azienda (non per aggiornarne una esistente).", "Rossi Impianti S.r.l."),
        ["azienda.qualifica"] = ("Qualifica commerciale, come nell'elenco di AntiCrm.", "Cliente"),
        ["azienda.fatturato"] = ("Numero in euro; accetta il formato italiano (1.250.000,00).", "1250000"),
        ["azienda.sito"] = ("Indirizzo del sito, con o senza https://.", "www.rossiimpianti.it"),
        ["azienda.telefono"] = ("Telefono della sede.", "+39 02 1234567"),
        ["azienda.citta"] = ("Città della sede.", "Milano"),
        ["azienda.provincia"] = ("Sigla di due lettere.", "MI"),
        ["azienda.regione"] = ("Regione.", "Lombardia"),
        ["azienda.nazione"] = ("Nazione della sede.", "Italia"),
        ["azienda.paese"] = ("Paese, se diverso dalla nazione di registrazione.", "Italia"),
        ["azienda.settore"] = ("Settore di attività.", "Impiantistica"),
        ["azienda.linkedInAzienda"] = ("URL della pagina LinkedIn dell'azienda.", "https://www.linkedin.com/company/rossi-impianti"),
        ["azienda.confidenza"] = ("Livello di confidenza dei dati.", "Alta"),
        ["azienda.fontePrincipale"] = ("Da dove arriva il dato.", "Registro imprese"),
        ["azienda.note"] = ("Testo libero.", ""),
        ["contatto.crmKey"] = ("Identificativo AntiCrm del contatto: solo per aggiornare contatti già esportati. Lascia vuoto per i nuovi.", "CT-000456"),
        ["contatto.nomeCompleto"] = ("Alternativa a Nome + Cognome: usane una sola delle due.", "Mario Rossi"),
        ["contatto.nome"] = ("Usa Nome e Cognome insieme, oppure solo «Nome e cognome».", "Mario"),
        ["contatto.cognome"] = ("Vedi Nome.", "Rossi"),
        ["contatto.ruolo"] = ("Ruolo in azienda.", "Amministratore delegato"),
        ["contatto.email"] = ("Una sola email per riga.", "mario.rossi@rossiimpianti.it"),
        ["contatto.tipoEmail"] = ("Personale o generica, se lo sai.", "Personale"),
        ["contatto.telefono"] = ("Telefono diretto.", "+39 333 1234567"),
        ["contatto.linkedIn"] = ("URL del profilo LinkedIn.", "https://www.linkedin.com/in/mariorossi"),
        ["contatto.esitoVerificaEmail"] = ("Esito di una verifica già fatta altrove.", "Valida"),
        ["contatto.note"] = ("Testo libero.", ""),
    };

    public static byte[] Genera(IReadOnlyList<ImportEndpoints.TargetDto> target)
    {
        using var wb = new XLWorkbook();

        var dati = wb.AddWorksheet(NomeFoglioDati);
        var guida = wb.AddWorksheet("Istruzioni");

        for (var i = 0; i < target.Count; i++)
        {
            var c = dati.Cell(1, i + 1);
            c.Value = target[i].Label;
            c.Style.Font.Bold = true;
            c.Style.Fill.BackgroundColor = target[i].Gruppo == "Azienda" ? XLColor.FromHtml("#DBEAFE")
                : target[i].Gruppo == "Contatto" ? XLColor.FromHtml("#DCFCE7") : XLColor.FromHtml("#F3F4F6");
            dati.Column(i + 1).Width = Math.Max(16, target[i].Label.Length + 4);
        }
        dati.SheetView.FreezeRows(1);

        string[] titoli = ["Colonna", "Gruppo", "A cosa serve", "Esempio"];
        for (var i = 0; i < titoli.Length; i++) guida.Cell(1, i + 1).Value = titoli[i];
        guida.Row(1).Style.Font.Bold = true;
        guida.SheetView.FreezeRows(1);
        for (var i = 0; i < target.Count; i++)
        {
            var t = target[i];
            var (cosa, esempio) = Indicazioni.GetValueOrDefault(t.Key, t.Gruppo switch
            {
                "Chiavi esterne" => ("Identificativo dell'azienda in un sistema esterno: serve a riconoscerla senza Partita IVA.", ""),
                _ => ("Campo personalizzato di AntiCrm.", ""),
            });
            guida.Cell(i + 2, 1).Value = t.Label;
            guida.Cell(i + 2, 2).Value = t.Gruppo;
            guida.Cell(i + 2, 3).Value = cosa;
            guida.Cell(i + 2, 4).Value = esempio;
        }

        var riga = target.Count + 4;
        string[] regole =
        [
            "Come usarlo",
            "• Compila il foglio «Import» a partire dalla riga 2 (una riga per contatto; le colonne Azienda si ripetono).",
            "• Elimina le colonne che non ti servono: l'import non richiede che ci siano tutte. Non cambiare i titoli: sono quelli che AntiCrm riconosce da solo.",
            "• Per creare una nuova azienda serve la Ragione sociale; la Partita IVA ti permette di riconoscere quelle già presenti. Un contatto viene importato se ha almeno il nome o l'email.",
            "• Dopo il caricamento controlli comunque la mappatura e l'anteprima prima di applicare.",
        ];
        for (var i = 0; i < regole.Length; i++) guida.Cell(riga + i, 1).Value = regole[i];
        guida.Cell(riga, 1).Style.Font.Bold = true;

        guida.Column(1).Width = 34;
        guida.Column(2).Width = 22;
        guida.Column(3).Width = 90;
        guida.Column(4).Width = 44;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
