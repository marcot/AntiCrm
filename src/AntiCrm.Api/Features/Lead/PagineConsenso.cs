using System.Net;
using Microsoft.AspNetCore.Http;

namespace AntiCrm.Api.Features.Lead;

/// <summary>
/// Pagine HTML minime per i link delle email di consenso e per il form delle richieste dell'interessato.
/// Il GET mostra la pagina senza modificare nulla: l'azione avviene solo sul POST del form, così gli scanner dei link
/// non confermano né revocano.
/// </summary>
internal static class PagineConsenso
{
    private const string Csp = "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";

    /// <summary>Pagina di esito con, eventualmente, un solo bottone che invia il form verso <paramref name="azione"/>.</summary>
    public static IResult Pagina(HttpContext http, int stato, string titolo, string messaggio, string? azione = null, string? bottone = null)
    {
        var form = azione is null || bottone is null
            ? ""
            : $"<form method=post action=\"{WebUtility.HtmlEncode(azione)}\"><button type=submit>{WebUtility.HtmlEncode(bottone)}</button></form>";
        return Documento(http, stato, titolo, $"<p>{WebUtility.HtmlEncode(messaggio)}</p>{form}");
    }

    /// <summary>Documento completo con un corpo HTML già composto e codificato dal chiamante.</summary>
    public static IResult Documento(HttpContext http, int stato, string titolo, string corpoHtml)
    {
        var titoloCodificato = WebUtility.HtmlEncode(titolo);
        var html = "<!doctype html><html lang=it><head><meta charset=utf-8><meta name=viewport content=\"width=device-width, initial-scale=1\">"
            + "<meta name=robots content=\"noindex,nofollow\"><title>" + titoloCodificato + "</title>"
            + "<style>body{font-family:system-ui,sans-serif;max-width:32rem;margin:4rem auto;padding:0 1rem;color:#111;line-height:1.5}"
            + "label{display:block;margin:1rem 0 .3rem;font-weight:600}input,select,textarea{font:inherit;width:100%;box-sizing:border-box;padding:.5rem}"
            + "button{font:inherit;margin-top:1.25rem;padding:.6rem 1rem;border:0;border-radius:6px;background:#176b72;color:#fff;cursor:pointer}</style>"
            + "</head><body><main><h1>" + titoloCodificato + "</h1>" + corpoHtml + "</main></body></html>";
        http.Response.Headers.ContentSecurityPolicy = Csp;
        return Results.Content(html, "text/html; charset=utf-8", statusCode: stato);
    }
}
