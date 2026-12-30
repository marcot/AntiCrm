using AntiCrm.Api.Features.Cestino;
using AntiCrm.Api.Features.Admin;
using AntiCrm.Api.Features.Assistente;
using AntiCrm.Api.Features.AggiornamentiMassivi;
using AntiCrm.Api.Features.Azioni;
using AntiCrm.Api.Features.Beta;
using AntiCrm.Api.Features.BlackList;
using AntiCrm.Api.Features.Dashboard;
using AntiCrm.Api.Features.Arricchimento;
using AntiCrm.Api.Features.Feed;
using AntiCrm.Api.Features.Odoo;
using AntiCrm.Enrichment.Company;
using AntiCrm.Enrichment.Email;
using AntiCrm.Enrichment.Http;
using AntiCrm.Enrichment.LinkedIn;
using AntiCrm.Enrichment.Web;
using AntiCrm.Api.Features.Entita;
using AntiCrm.Api.Features.Export;
using AntiCrm.Api.Features.Import;
using AntiCrm.Api.Features.Query;
using AntiCrm.Api.Features.Recenti;
using AntiCrm.Api.Features.Report;
using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Features.Viste;
using AntiCrm.Api.Features.Condivisione;
using AntiCrm.Api.Features.ChiaviApi;
using AntiCrm.Api.Features.Mcp;
using AntiCrm.Api.Features.ApiV1;
using AntiCrm.Api.Features.Lead;
using AntiCrm.Api.Features.EmailTemplates;
using AntiCrm.Api.Infrastructure;
using Microsoft.OpenApi;

namespace AntiCrm.Api.Features;

public static class FeatureSetup
{
    public static IServiceCollection AddAntiCrmFeatures(this IServiceCollection services, AppSettings settings)
    {
        services.AddExceptionHandler<DomainExceptionHandler>();
        // Documento OpenAPI della sola superficie /api/v1, con lo schema di sicurezza delle chiavi API.
        services.AddOpenApi(ApiV1Endpoints.Documento, o =>
        {
            // Salesforce External Services importa OpenAPI 3.0.x, non il formato 3.1 prodotto di default dal runtime.
            o.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
            o.ShouldInclude = d => d.RelativePath?.StartsWith("api/v1/", StringComparison.OrdinalIgnoreCase) == true;
            o.AddDocumentTransformer((doc, _, _) =>
            {
                doc.Info.Title = "AntiCRM API";
                doc.Info.Version = "1.0.0";
                doc.Info.Description = "Specifica OpenAPI 3.0 per integrazioni esterne e Salesforce External Services. "
                    + "Autenticazione con chiave: Authorization: Bearer ak_… La chiave agisce come l'utente a cui è collegata "
                    + "e ne rispetta i permessi per record.";
                doc.Components ??= new();
                doc.Components.SecuritySchemes ??= new Dictionary<string, Microsoft.OpenApi.IOpenApiSecurityScheme>();
                doc.Components.SecuritySchemes["ChiaveApi"] = new Microsoft.OpenApi.OpenApiSecurityScheme
                {
                    Type = Microsoft.OpenApi.SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "ak_<prefisso>_<segreto>",
                    Description = "Chiave rilasciata dall'Admin in Setup › Chiavi API.",
                };
                doc.Security ??= [];
                doc.Security.Add(new Microsoft.OpenApi.OpenApiSecurityRequirement
                {
                    [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("ChiaveApi", doc)] = [],
                });
                return Task.CompletedTask;
            });
        });
        services.AddProblemDetails();
        services.AddSingleton<BetaSfida>();
        services.AddSingleton<BetaLimite>();
        services.AddScoped<QueryService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ReportService>();
        services.AddScoped<EntitaService>();
        services.AddScoped<DefaultCampiService>();
        services.AddScoped<RegoleValidazioneService>();
        services.AddScoped<AzioneService>();
        services.AddScoped<AggiornamentoMassivoService>();
        services.AddScoped<IAssistentePlanner, AssistentePlanner>();
        services.AddScoped<AssistenteStrumenti>();
        services.AddScoped<AssistenteService>();
        services.AddSingleton<ElaborazioniAssistente>();
        services.AddMcpServer()
            .WithHttpTransport(options => options.SessionMode = ModelContextProtocol.AspNetCore.HttpServerSessionMode.Stateless)
            .WithTools<McpTools>();
        services.AddHostedService<AssistenteRetentionWorker>();
        services.AddHostedService<AnteprimeMassiveRetentionWorker>();
        services.AddScoped<RecordOggettoWriter>();
        services.AddScoped<AntiCrm.Api.Features.Lead.OpportunitaRecordService>();
        services.AddScoped<AntiCrm.Api.Features.Lead.LeadRecordService>();
        services.AddScoped<ConfrontoPartitaIva>();
        services.AddScoped<VisualizzazioniRecentiService>();
        services.AddScoped<LeadScoringService>();
        services.AddScoped<LeadConversionService>();
        services.AddScoped<LeadPrivacyRetentionService>();
        services.AddHostedService<LeadPrivacyRetentionWorker>();
        services.AddScoped<GdprRetentionService>();
        services.AddHostedService<GdprRetentionWorker>();
        services.AddScoped<CestinoPurgeService>();
        services.AddHostedService<CestinoPurgeWorker>();

        // Arricchimenti
        services.AddScoped<ImpostazioniArricchimento>();
        services.AddScoped<EsecuzionePianificazioni>();
        services.AddScoped<ProposteService>();
        services.AddSingleton<JobEventi>();
        services.AddSingleton<ISmtpTransport, TcpSmtpTransport>();
        services.AddHttpClient("email-proxy", c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddHttpClient("spamhaus", c =>
        {
            c.BaseAddress = new Uri("https://apibl.spamhaus.net/");
            c.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddSingleton<ISpamhausProxyChecker>(sp =>
        {
            var scopes = sp.GetRequiredService<IServiceScopeFactory>();
            return new SpamhausProxyChecker(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("spamhaus"),
                async ct =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().SpamhausQueryKeyAsync(ct);
                },
                async ct =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().VerificaProxySpamhausAsync(ct);
                });
        });
        services.AddSingleton<IEmailProxyPool>(sp =>
        {
            var scopes = sp.GetRequiredService<IServiceScopeFactory>();
            var registro = sp.GetRequiredService<RegistroLogSistema>();
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("VerificaEmail.Proxy");
            return new PublicProxyPool(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("email-proxy"),
                new PublicProxyPoolOptions(Path.Combine(Path.GetDirectoryName(settings.DbPath) ?? ".", "email-proxies.txt")),
                // Quanti proxy tenere pronti: scelta dell'Admin (Setup › Impostazioni), default al primo setup.
                target: async ct =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().NumeroProxyEmailAsync(ct);
                },
                spamhaus: sp.GetRequiredService<ISpamhausProxyChecker>(),
                minimumReadyAfterSpamhaus: async ct =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    return await scope.ServiceProvider.GetRequiredService<ImpostazioniArricchimento>().MinimoProxySpamhausAsync(ct);
                },
                // Statistiche aggregate, senza indirizzi IP o chiavi, nel log di sistema e in quello tecnico.
                onRefreshStats: async stats =>
                {
                    var livello = stats.Error is null ? "Informazione" : "Errore";
                    var stato = stats.Error is null
                        ? $"{stats.Ready} proxy pronti, {stats.Discarded} scartati, Spamhaus: {stats.SpamhausChecked} controllati/{stats.SpamhausBlocked} listati"
                        : $"refresh interrotto: {stats.Error}";
                    // L'imbuto (fonti raggiunte, tunnel, SMTP, IP di uscita, Spamhaus) spiega un pool vuoto senza riprodurlo.
                    var imbuto = stats.Funnel?.ToString();
                    if (stats.Error is null)
                        logger.LogInformation("Refresh proxy verifica email: {Stato}; {Candidati} candidati in {Secondi:0.0}s; {Imbuto}",
                            stato, stats.Candidates, stats.Duration.TotalSeconds, imbuto);
                    else
                        logger.LogWarning("Refresh proxy verifica email: {Stato}; {Candidati} candidati in {Secondi:0.0}s; {Imbuto}",
                            stato, stats.Candidates, stats.Duration.TotalSeconds, imbuto);
                    await registro.ScriviAsync(new NuovoLogSistema(
                        DateTime.UtcNow, livello, "verifica-email.proxy-refresh", "Verifica email",
                        $"Refresh proxy SOCKS5: {stato} ({stats.Candidates} candidati, {stats.Duration.TotalSeconds:0.0}s)",
                        Dettagli: string.Join(Environment.NewLine, new[] { stats.Error, imbuto }.Where(x => x is not null))));
                });
        });
        services.AddSingleton<IMxResolver, DnsMxResolver>();
        services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new EmailVerifierOptions
            {
                EhloHostname = cfg["SMTP_PROBE_HELO_DOMAIN"] is { Length: > 0 } h ? h : "verify-email.local",
            };
        });
        services.AddSingleton<EmailVerifier>();
        services.AddSingleton<DiagnosticaEmailOptions>();
        services.AddSingleton<IArricchimento, VerificaEmail>();
        services.AddSingleton<IArricchimento, CreaBozzaOutlook>();
        services.AddSingleton<IArricchimento, InviaEmailOutlook>();
        services.AddSingleton<IArricchimento, MonitorConsegnaOutlook>();
        services.AddSingleton<IArricchimento, ClassificaTipoAzienda>();
        services.AddSingleton<IArricchimento, IndovinaEmail>();
        services.AddSingleton<IArricchimento, EmailPersonaleReferente>();

        services.AddScoped<ImpostazioniApplicazione>();
        services.AddSingleton<IWebFetcher, SafeWebFetcher>();
        services.AddSingleton(sp => new WebSearch(sp.GetRequiredService<IWebFetcher>(),
            sp.GetRequiredService<IConfiguration>()["SEARXNG_URL"],
            async ct =>
            {
                // L'indirizzo di SearXNG si legge dalle impostazioni a ogni ricerca (può cambiare dalla UI).
                await using var scope = sp.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<ImpostazioniApplicazione>().SearxngAsync(ct);
            },
            // Cache degli esiti con TTL: query ripetute non ribattono sui motori.
            cache: new RicercaCache(TimeSpan.FromMinutes(10))));
        services.AddSingleton<ILinkedInCacheStore, CacheLinkedInDb>();
        services.AddSingleton<IConsumiLinkedIn, ConsumiLinkedInDb>();
        services.AddSingleton<LinkedInServizio>();
        // Profilo aziendale (AI): il modello si sceglie a runtime dalle impostazioni (Setup › Impostazioni (Modello AI, Ricerca web, Email),
        // con ripiego sulle variabili d'ambiente: Claude, oppure OpenAI o un endpoint compatibile).
        services.AddHttpClient("modello-llm", c => c.Timeout = ModelloLlmScelta.TimeoutRichiesta);
        services.AddSingleton<ModelloLlmFornitore>();
        services.AddSingleton(sp => new ProfiloAziendale(
            new SiteChecker(sp.GetRequiredService<IWebFetcher>(), sp.GetRequiredService<WebSearch>()),
            sp.GetRequiredService<WebSearch>(), new ProfiloAziendaleOptions()));
        services.AddSingleton<IArricchimento, CercaContattoLinkedIn>();
        services.AddSingleton<IArricchimento, ImportaProfiloLinkedIn>();
        services.AddSingleton<IArricchimento, VerificaImpiegoLinkedIn>();
        services.AddSingleton<IArricchimento, TracciaImpiegoLinkedIn>();
        services.AddSingleton<FeedService>();
        services.AddSingleton<IArricchimento, VerificaSito>();
        services.AddSingleton<IArricchimento, TrovaLinkedInAzienda>();
        services.AddSingleton<IArricchimento, TrovaSitoDaLinkedIn>();
        services.AddSingleton<IArricchimento, TrovaContattoPrincipale>();
        services.AddSingleton<IArricchimento, RivalutaContattoPrincipale>();
        services.AddSingleton<IArricchimento, TrovaReferenti>();
        services.AddSingleton<IArricchimento, TrovaReferentiLeggero>();
        services.AddSingleton<ReportAziendeServizio>();
        services.AddSingleton<IArricchimento, SitoEContattoReportaziende>();
        services.AddSingleton<IArricchimento, ProfiloAziendaArricchimento>();
        services.AddSingleton<RegistroArricchimenti>();
        services.AddSingleton<StatoEngine>();
        services.AddSingleton<JobWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<JobWorker>());
        services.AddSingleton<SorveglianzaEngine>();
        services.AddHostedService(sp => sp.GetRequiredService<SorveglianzaEngine>());
        // Pubblicazione su SharePoint
        services.AddHttpClient(GraphClient.ClientGraph, c => c.Timeout = TimeSpan.FromSeconds(100));
        services.AddHttpClient(GraphClient.ClientEntra, c => c.Timeout = TimeSpan.FromSeconds(30));
        // Integrazione Odoo nella scheda azienda: timeout breve, il lookup non deve bloccare la pagina.
        services.AddHttpClient("odoo", c => c.Timeout = TimeSpan.FromSeconds(8))
            .ConfigurePrimaryHttpMessageHandler(OdooConnessione.CreaHandler);
        services.AddMemoryCache();
        services.AddScoped<OdooStore>();
        services.AddScoped<OdooClient>();
        services.AddScoped<SharePointStore>();
        services.AddSingleton<GraphClient>();
        services.AddSingleton<AccessiMicrosoftInCorso>();
        services.AddSingleton<AccessiEmailInCorso>();
        services.AddScoped<Office365Store>();
        services.AddSingleton<Office365Log>();
        services.AddScoped<BozzaOutlookService>();
        services.AddScoped<MonitoraggioInviiOutlookService>();
        services.AddScoped<EmailAttivitaService>();
        services.AddSingleton<PubblicazioneSharePoint>();
        services.AddHostedService<PubblicatoreSharePoint>();
        services.AddSingleton<Pianificatore>();
        services.AddHostedService(sp => sp.GetRequiredService<Pianificatore>());
        return services;
    }

    public static void MapAntiCrmFeatures(this WebApplication app)
    {
        app.MapEntita();
        app.MapAssistente();
        app.MapWhatsApp();
        app.MapAggiornamentiMassivi();
        app.MapConservazioneMassivi();
        app.MapOggetti();
        app.MapObjectManager();
        app.MapVisualizzazioniRecenti();
        app.MapRelazioni();
        app.MapReport();
        app.MapViste();
        app.MapAdmin();
        app.MapRegoleValidazione();
        app.MapCestinoRecord();
        app.MapAzioni();
        app.MapTraduzioni();
        app.MapLogSistema();
        app.MapQuerypad();
        app.MapExport();
        app.MapBeta();
        app.MapBlackList();
        app.MapSharePoint();
        app.MapOffice365();
        app.MapOdoo();
        app.MapImport();
        app.MapCruscotto();
        app.MapFeed();
        app.MapDashboard();
        app.MapCampiCalcolati();
        app.MapDangerZone();
        app.MapArricchimento();
        app.MapBozzeOutlook();
        app.MapDiagnostica();
        app.MapCondivisione();
        app.MapChiaviApi();
        app.MapMcpKeyEndpoints();
        app.MapLead();
        app.MapModuliWeb();
        app.MapEmailTemplates();
        app.MapApiV1();
        app.MapOpenApi("/api/v1/openapi.json");
        // Solo identità create da McpTokenMiddleware: un cookie di sessione o una chiave API non bastano.
        app.MapMcp("/mcp").RequireAuthorization(p => p.RequireAuthenticatedUser().RequireClaim("mcp_token"));
        app.MapFallback("/api/{**rest}", () => Errore.NotFound("Endpoint inesistente"));
    }
}
