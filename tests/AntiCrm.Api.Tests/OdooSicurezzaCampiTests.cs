using AntiCrm.Api.Domain;

namespace AntiCrm.Api.Tests;

/// <summary>
/// Odoo e sicurezza di campo (fase 7, punto 3): un campo nascosto per il ruolo non entra nel confronto né nella
/// scrittura, così non manda a Odoo un valore vuoto al posto di quello vero.
/// </summary>
public partial class OdooTests
{
    [Fact]
    public async Task Confronto_CampoNascostoPerIlRuoloNonCompare()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["telefono"] = "02 111", ["sito"] = "acme.it" });
        PartnerAzienda(piva, telefono: "02 999", sito: "acme.it", id: 530);

        var prima = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
        Assert.Contains(prima.GetProperty("righe").EnumerateArray(), r => r.GetProperty("destinazione").GetString() == "phone");

        await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
            new[] { new { chiave = "telefono", ruolo = Ruoli.Admin, livello = LivelloCampo.Nascosto } });
        try
        {
            var dopo = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
            Assert.DoesNotContain(dopo.GetProperty("righe").EnumerateArray(), r => r.GetProperty("destinazione").GetString() == "phone");
            Assert.Contains(dopo.GetProperty("righe").EnumerateArray(), r => r.GetProperty("destinazione").GetString() == "website");
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/azienda/permessi-campo",
                new[] { new { chiave = "telefono", ruolo = Ruoli.Admin, livello = LivelloCampo.Modifica } });
        }
    }

    [Fact]
    public async Task ContattoPrincipale_CampiNascostiPerIlRuolo_NonEsconoNelConfrontoNeVersoOdoo()
    {
        var admin = await AdminScritturaAsync();
        await AbilitaScritturaAsync(admin);
        var piva = PivaUnica();
        var id = await AziendaConCampiAsync(admin, piva, new() { ["ragioneSociale"] = "Riservata Srl" });
        await admin.CreaContattoAsync(id, "Sara Riservata",
            new() { ["email"] = "sara.riservata@esempio.it", ["telefono"] = "333 999", ["ruolo"] = "CEO" });

        var nascosti = new[] { "email", "telefono", "ruolo" };
        await admin.PutAsync("/api/admin/object-manager/oggetti/contatto/permessi-campo",
            nascosti.Select(k => new { chiave = k, ruolo = Ruoli.Admin, livello = LivelloCampo.Nascosto }).ToArray());
        try
        {
            var confronto = await PrendiAsync(admin, $"/api/aziende/{id}/odoo/confronto");
            var principale = confronto.GetProperty("contattoPrincipale");
            Assert.Equal("Sara Riservata", principale.GetProperty("nome").GetString());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, principale.GetProperty("email").ValueKind);
            Assert.Equal(System.Text.Json.JsonValueKind.Null, principale.GetProperty("telefono").ValueKind);
            Assert.Equal(System.Text.Json.JsonValueKind.Null, principale.GetProperty("ruolo").ValueKind);

            await PostJsonAsync(admin, $"/api/aziende/{id}/odoo/aggiorna",
                new { campi = new[] { "name" }, creaContattoPrincipale = true });

            var persona = Odoo.Partner.Single(p => p.GetValueOrDefault("name") as string == "Sara Riservata");
            Assert.False(persona.ContainsKey("email"));
            Assert.False(persona.ContainsKey("phone"));
            Assert.False(persona.ContainsKey("function"));
        }
        finally
        {
            await admin.PutAsync("/api/admin/object-manager/oggetti/contatto/permessi-campo",
                nascosti.Select(k => new { chiave = k, ruolo = Ruoli.Admin, livello = LivelloCampo.Modifica }).ToArray());
        }
    }
}
