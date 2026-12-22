using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AntiCrm.Api.Features.Admin;

namespace AntiCrm.Api.Infrastructure;

/// <summary>Transazionale: conferme, accessi, risposte alle richieste privacy (sempre inviata). Commerciale: soggetta alla lista di esclusione e ai consensi.</summary>
public enum CategoriaEmail { Transazionale, Commerciale }

public sealed record MailMessage(string To, string Subject, string Html, string Text, CategoriaEmail Categoria = CategoriaEmail.Transazionale);

public interface IMailSender
{
    Task SendAsync(MailMessage message, CancellationToken ct = default);
}

/// <summary>
/// Invio tramite Resend con chiave e mittente letti dalle impostazioni a ogni invio: si impostano da
/// Setup › Impostazioni › Email oppure da RESEND_API_KEY / MAIL_FROM. Senza chiave l'email finisce nel log.
/// </summary>
public sealed class PostinoDinamico(IServiceScopeFactory scopes, IHttpClientFactory http, ILogger<PostinoDinamico> logger) : IMailSender
{
    public async Task SendAsync(MailMessage message, CancellationToken ct = default)
    {
        string? chiave;
        string mittente;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var imp = scope.ServiceProvider.GetRequiredService<ImpostazioniApplicazione>();
            chiave = await imp.ResendChiaveAsync(ct);
            mittente = await imp.MittenteAsync(ct);
        }
        if (chiave is null)
        {
            // Il testo può contenere token di reimpostazione password: non deve finire nei log.
            logger.LogWarning("Nessuna chiave Resend (Setup › Impostazioni › Email o RESEND_API_KEY): email non inviata. A: {To} — {Oggetto}",
                message.To, message.Subject);
            return;
        }
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chiave);
        req.Content = JsonContent.Create(new { from = mittente, to = new[] { message.To }, subject = message.Subject, html = message.Html, text = message.Text });
        using var res = await http.CreateClient("postino").SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var corpo = await res.Content.ReadAsStringAsync(ct);
            logger.LogError("Invio email non riuscito: HTTP {Stato} {Corpo}", (int)res.StatusCode, corpo);
            throw new InvalidOperationException($"Invio email non riuscito (HTTP {(int)res.StatusCode})");
        }
        logger.LogInformation("Email \"{Oggetto}\" inviata a {Destinatario}", message.Subject, message.To);
    }
}

/// <summary>Usato senza RESEND_API_KEY e nei test: scrive sul log e tiene i messaggi in memoria.</summary>
public sealed class FakeMailSender(ILogger<FakeMailSender> logger) : IMailSender
{
    public ConcurrentQueue<MailMessage> Sent { get; } = new();

    public Task SendAsync(MailMessage message, CancellationToken ct = default)
    {
        Sent.Enqueue(message);
        logger.LogWarning("Postino finto: email non inviata. A: {To} — {Subject}",
            message.To, message.Subject);
        return Task.CompletedTask;
    }
}

public static class MailTemplates
{
    public static MailMessage ConfermaConsenso(string to, string linkConferma, string linkRevoca)
    {
        const string subject = "Conferma la tua preferenza privacy";
        var html = $"<div style=\"font-family:system-ui,sans-serif;max-width:520px;margin:auto;color:#111\"><h1 style=\"font-size:20px\">Conferma la tua preferenza</h1><p>Per attivare il consenso richiesto, conferma la tua email:</p><p><a href=\"{WebUtility.HtmlEncode(linkConferma)}\">Conferma il consenso</a></p><p style=\"font-size:13px;color:#555\">Potrai revocarlo in qualsiasi momento da questo link: <a href=\"{WebUtility.HtmlEncode(linkRevoca)}\">revoca consenso</a>. Il link di conferma scade in 48 ore.</p></div>";
        var text = $"Conferma la tua preferenza privacy\n\nConferma: {linkConferma}\nRevoca: {linkRevoca}\n\nIl link di conferma scade in 48 ore.";
        return new MailMessage(to, subject, html, text);
    }

    public static MailMessage ImpostaPassword(string to, string nome, string link, bool invito)
    {
        var titolo = invito ? "Benvenuto in anticrm" : "Reimposta la password di anticrm";
        var intro = invito
            ? "è stato creato un account per te su anticrm. Per iniziare imposta la tua password:"
            : "abbiamo ricevuto una richiesta di reimpostazione della password. Se sei stato tu, usa questo link:";
        Func<string?, string?> e = WebUtility.HtmlEncode;
        var html = $"""
            <div style="font-family:system-ui,sans-serif;max-width:520px;margin:auto;color:#111">
              <h1 style="font-size:20px">{e(titolo)}</h1>
              <p>Ciao {e(nome)},</p>
              <p>{e(intro)}</p>
              <p><a href="{e(link)}" style="display:inline-block;background:#111;color:#fff;padding:10px 16px;border-radius:6px;text-decoration:none">Imposta la password</a></p>
              <p style="font-size:13px;color:#555">Il link è valido per un'ora. Se non hai chiesto nulla, ignora questa email.</p>
            </div>
            """;
        var text = $"{titolo}\n\nCiao {nome},\n{intro}\n{link}\n\nIl link è valido per un'ora. Se non hai chiesto nulla, ignora questa email.";
        return new MailMessage(to, titolo, html, text);
    }
}
