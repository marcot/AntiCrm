namespace AntiCrm.Api.Infrastructure;

/// <summary>
/// Rotte del sito pubblico e dell'app: il sito statico occupa la radice, l'app vive sotto `/app`, l'API sotto `/api`.
/// Questo middleware gestisce ciò che i file statici da soli non sanno fare: portare i vecchi indirizzi dell'app (nati quando
/// l'app era alla radice, e presenti nei segnalibri e nelle email già inviate) sotto `/app`, aggiungere la barra finale alle
/// cartelle del sito e dire ai motori di ricerca di non indicizzare l'app.
/// </summary>
public sealed class SitoPubblicoMiddleware(RequestDelegate next, IWebHostEnvironment env)
{
    /// <summary>Primi segmenti delle pagine dell'app quando stava alla radice (le rotte in inglese in uso prima dello spostamento).</summary>
    public static readonly HashSet<string> SegmentiVecchiApp = new(StringComparer.OrdinalIgnoreCase)
    {
        "sign-in", "forgot-password", "reset-password", "companies", "contacts", "objects", "activities", "activityplanning", "suggestions",
        "report", "dashboard", "import", "setup", "settings", "admin", "guide", "errors", "401", "403", "500", "503",
    };

    /// <summary>
    /// Un percorso adatto a un'intestazione Location: sempre relativo al sito, con una sola barra iniziale. «//host» o «/\host» sarebbero
    /// letti dal browser come un altro sito (open redirect): le barre in testa si riducono a una e le barre rovesciate non passano.
    /// </summary>
    public static string SoloInterno(string percorso) => "/" + percorso.TrimStart('/', '\\').Replace('\\', '/');

    /// <summary>Nome del cookie di sessione (vedi ConfigureApplicationCookie in Program.cs).</summary>
    public const string CookieSessione = "anticrm.auth";

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path;
        if (path.StartsWithSegments("/api")) { await next(ctx); return; }

        var lettura = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method);

        // La radice è la landing del sito, ma chi ha già una sessione (anche «Ricordami») va dritto all'app. Basta la presenza del cookie:
        // se è scaduto o non valido l'app rimanda all'accesso. Redirect temporaneo e Vary: la risposta dipende dal cookie.
        if (lettura && (path.Value == "/" || path.Value == "/index.html"))
        {
            ctx.Response.Headers.Append("Vary", "Cookie");
            if (ctx.Request.Cookies.ContainsKey(CookieSessione))
            {
                ctx.Response.Redirect("/app/", permanent: false);
                return;
            }
        }

        if (path.StartsWithSegments("/app"))
        {
            // L'app non va indicizzata: dietro un accesso, non c'è nulla da cercare.
            ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            if (lettura && path.Value!.Equals("/app", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.Redirect("/app/" + ctx.Request.QueryString, permanent: true);   // costante: nulla di ciò che arriva finisce nel percorso
                return;
            }
            await next(ctx);
            return;
        }

        var primo = path.Value!.Split(['/', '\\'], 3, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (lettura && primo is not null && SegmentiVecchiApp.Contains(primo))
        {
            // Redirect temporaneo (302): la mappa dei vecchi indirizzi può ancora cambiare.
            ctx.Response.Redirect("/app" + SoloInterno(path.Value!) + ctx.Request.QueryString, permanent: false);
            return;
        }

        // Le pagine del sito sono cartelle con un index.html: «/privacy» diventa «/privacy/».
        if (lettura && primo is not null && !path.Value!.EndsWith('/') && !Path.HasExtension(path.Value)
            && env.WebRootFileProvider.GetFileInfo(path.Value.TrimStart('/') + "/index.html").Exists)
        {
            ctx.Response.Redirect(SoloInterno(path.Value!) + "/" + ctx.Request.QueryString, permanent: true);
            return;
        }

        await next(ctx);
    }
}

public static class SitoPubblicoExtensions
{
    /// <summary>
    /// Ciò che nessun altro ha servito: le pagine dell'app sotto `/app` (la SPA decide), le rotte `/api` sconosciute (JSON, non una
    /// pagina HTML con stato 200) e, per il resto, la pagina 404 del sito.
    /// </summary>
    public static void MapSitoPubblico(this WebApplication app)
    {
        // Sotto /app ogni percorso senza estensione è una pagina dell'app (decide il router della SPA); un file mancante (uno script,
        // un'immagine) è un vero 404, altrimenti il browser riceverebbe HTML al posto del file e l'errore sarebbe incomprensibile.
        app.MapFallback("/app/{*percorso}", async ctx =>
        {
            var env = ctx.RequestServices.GetRequiredService<IWebHostEnvironment>();
            var indice = env.WebRootFileProvider.GetFileInfo("app/index.html");
            if (Path.HasExtension(ctx.Request.Path.Value) || !indice.Exists)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            await ctx.Response.SendFileAsync(indice);
        });
        app.MapFallback(async ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                await ctx.Response.WriteAsJsonAsync(new { message = "Risorsa non trovata" });
                return;
            }
            var pagina = ctx.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider.GetFileInfo("404.html");
            if (!pagina.Exists) { await ctx.Response.WriteAsync("Pagina non trovata"); return; }
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.SendFileAsync(pagina);
        });
    }
}
