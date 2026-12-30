using System.Text.Json;
using AntiCrm.Enrichment.Email;

namespace AntiCrm.Enrichment.Tests;

/// <summary>Parità con verify_email.py / enrich.py sui golden di tools/parity/dump_golden_email.py.</summary>
public class EmailParitaTests
{
    private static readonly JsonElement G = Golden.Load("email.json");

    [Fact]
    public void NormalizeName()
    {
        foreach (var p in G.GetProperty("normalize_name").EnumerateObject())
        {
            var parts = p.Name.Split('|');
            Assert.Equal(p.Value.GetString(), EmailRules.NormalizeName(parts[0] + parts[1]));
        }
    }

    [Fact]
    public void VariantiVerifyEmail()
    {
        foreach (var c in G.GetProperty("variants").EnumerateArray())
        {
            var patterns = c.GetProperty("patterns").ValueKind == JsonValueKind.Null ? null : c.GetProperty("patterns").Strs();
            var atteso = c.GetProperty("result").Strs();
            var reale = EmailRules.GenerateVariants(c.GetProperty("fn").GetString()!, c.GetProperty("ln").GetString()!, c.GetProperty("domain").GetString()!, patterns);
            Assert.Equal(atteso, reale);
        }
    }

    [Fact]
    public void VariantiEnrich()
    {
        foreach (var c in G.GetProperty("candidates").EnumerateArray())
            Assert.Equal(c.GetProperty("result").Strs(), EmailRules.GenerateCandidates(c.GetProperty("fn").GetString()!, c.GetProperty("ln").GetString()!, "acme.it"));
    }

    [Fact]
    public void PatternPerDominio()
    {
        foreach (var p in G.GetProperty("domain_patterns").EnumerateObject())
            Assert.Equal(p.Value.Strs(), EmailRules.DomainGuessPatterns(p.Name));
    }

    [Fact]
    public void AccountDiRuolo()
    {
        foreach (var p in G.GetProperty("role").EnumerateObject())
        {
            var (isRole, label) = EmailRules.IsRoleAccount(p.Name);
            Assert.Equal(p.Value[0].GetBoolean(), isRole);
            Assert.Equal(p.Value[1].GetString(), label);
        }
    }

    [Fact]
    public void ClassificazioneRisposteSmtp()
    {
        foreach (var p in G.GetProperty("classify").EnumerateObject())
            Assert.True(p.Value.GetString() == EmailRules.ClassifySmtpResponse(p.Name), $"\"{p.Name}\": atteso {p.Value}, ottenuto {EmailRules.ClassifySmtpResponse(p.Name)}");
    }

    [Fact]
    public void EstensioniEhlo()
    {
        foreach (var p in G.GetProperty("helo").EnumerateObject())
        {
            var h = EmailRules.ParseHeloExtensions(p.Name);
            var a = p.Value;
            Assert.Equal(a.GetProperty("has_dsn").GetBoolean(), h.HasDsn);
            Assert.Equal(a.GetProperty("has_auth").GetBoolean(), h.HasAuth);
            Assert.Equal(a.GetProperty("has_size").GetBoolean(), h.HasSize);
            Assert.Equal(a.GetProperty("has_bdat").GetBoolean(), h.HasBdat);
            Assert.Equal(a.GetProperty("extensions_count").GetInt32(), h.ExtensionsCount);
            Assert.Equal(a.GetProperty("banner").GetString(), h.Banner);
        }
    }

    [Fact]
    public void NomiDaDisplayEdaEmail()
    {
        foreach (var p in G.GetProperty("names_display").EnumerateObject())
            Assert.Equal((p.Value[0].GetString(), p.Value[1].GetString()), EmailRules.ExtractNamesFromDisplay(p.Name));
        foreach (var p in G.GetProperty("names_email").EnumerateObject())
            Assert.Equal((p.Value[0].GetString(), p.Value[1].GetString()), EmailRules.ExtractNamesFromEmail(p.Name));
    }

    [Fact]
    public void DominiUsaEGetta()
    {
        Assert.Equal(G.GetProperty("disposable_count").GetInt32(), DisposableDomains.Count);
        foreach (var p in G.GetProperty("disposable").EnumerateObject())
            Assert.True(p.Value.GetBoolean() == DisposableDomains.IsDisposable(p.Name), p.Name);
    }

    [Fact]
    public void ConfidenzaEWarning()
    {
        TlsCertInfo?[] tls = [null, new() { Cn = "*.mx.it", IsWildcard = true }, new() { Cn = "mx", IsSelfSigned = true }];
        HeloAnalysis?[] helo = [null, new() { HasDsn = true }, new() { HasAuth = true }, new() { HasBdat = true, HasDsn = true }];
        var n = 0;
        foreach (var c in G.GetProperty("confidence").EnumerateArray())
        {
            var cls = c.GetProperty("cls").GetString()!;
            var role = c.GetProperty("role").GetBoolean();
            var r = new EmailResult
            {
                Email = "x@acme.it", Display = "x@acme.it",
                ValidFormat = c.GetProperty("vf").GetBoolean(), DomainValid = c.GetProperty("dv").GetBoolean(),
                MxRecords = c.GetProperty("mx").GetBoolean() ? ["mx.acme.it"] : [],
                SmtpCheck = cls == "accepted", SmtpClassName = cls,
                TlsInfo = tls[c.GetProperty("tls").GetInt32()], HeloInfo = helo[c.GetProperty("helo").GetInt32()],
                IsDisposable = c.GetProperty("disp").GetBoolean(), IsFree = c.GetProperty("free").GetBoolean(),
                IsRole = role, RoleLabel = role ? "info" : "", IsCatchall = c.GetProperty("ca").GetBoolean(),
                GuessedEmail = c.GetProperty("guessed").GetBoolean() ? "g@acme.it" : null,
            };
            Assert.Equal(c.GetProperty("confidence").GetInt32(), EmailRules.ComputeConfidence(r));
            Assert.Equal(c.GetProperty("warnings").Strs(), EmailRules.BuildWarnings(r));
            n++;
        }
        Assert.True(n > 10000);
    }

    [Fact]
    public void CapCatchAll() =>
        Assert.Equal(G.GetProperty("catchall_confidence_cap").GetInt32(), new EmailVerifierOptions().CatchAllConfidenceCap);
}
