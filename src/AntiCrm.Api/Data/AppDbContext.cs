using System.Text.Json;
using AntiCrm.Api.Domain;
using AntiCrm.Api.Features.Arricchimento;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AntiCrm.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, IAuditContext audit, IVisibilitaContext visibilita)
    : IdentityDbContext<AppUser>(options)
{
    public DbSet<Azienda> Aziende => Set<Azienda>();
    public DbSet<CestinoRecord> RecordNelCestino => Set<CestinoRecord>();
    public DbSet<Contatto> Contatti => Set<Contatto>();
    public DbSet<CondivisioneRecord> CondivisioniRecord => Set<CondivisioneRecord>();
    public DbSet<ChiaveApi> ChiaviApi => Set<ChiaveApi>();
    public DbSet<ChiaveMcp> ChiaviMcp => Set<ChiaveMcp>();
    public DbSet<EsperienzaLinkedIn> Esperienze => Set<EsperienzaLinkedIn>();
    public DbSet<EventoFeed> EventiFeed => Set<EventoFeed>();
    public DbSet<SnapshotImpiegoLinkedIn> SnapshotImpieghi => Set<SnapshotImpiegoLinkedIn>();
    public DbSet<CacheLinkedIn> CacheLinkedIn => Set<CacheLinkedIn>();
    public DbSet<ConsumoLinkedIn> ConsumiLinkedIn => Set<ConsumoLinkedIn>();
    public DbSet<Qualifica> Qualifiche => Set<Qualifica>();
    public DbSet<TipoChiaveEsterna> TipiChiaveEsterna => Set<TipoChiaveEsterna>();
    public DbSet<ChiaveEsterna> ChiaviEsterne => Set<ChiaveEsterna>();
    public DbSet<CampoCustom> CampiCustom => Set<CampoCustom>();
    public DbSet<DefaultCampo> DefaultCampi => Set<DefaultCampo>();
    public DbSet<EtichettaCampoCore> EtichetteCampiCore => Set<EtichettaCampoCore>();
    public DbSet<PermessoCampo> PermessiCampo => Set<PermessoCampo>();
    public DbSet<LayoutOggetto> LayoutOggetti => Set<LayoutOggetto>();
    public DbSet<CampoCalcolato> CampiCalcolati => Set<CampoCalcolato>();
    public DbSet<OggettoCustom> OggettiCustom => Set<OggettoCustom>();
    public DbSet<CampoOggetto> CampiOggetto => Set<CampoOggetto>();
    public DbSet<RecordOggetto> RecordOggetto => Set<RecordOggetto>();
    public DbSet<DefinizioneRelazione> DefinizioniRelazione => Set<DefinizioneRelazione>();
    public DbSet<RelazioneOggetto> RelazioniOggetto => Set<RelazioneOggetto>();
    public DbSet<ReportSalvato> ReportSalvati => Set<ReportSalvato>();
    public DbSet<Dashboard> Dashboards => Set<Dashboard>();
    public DbSet<Vista> Viste => Set<Vista>();
    public DbSet<VistaOggetto> VisteOggetto => Set<VistaOggetto>();
    public DbSet<Contatore> Contatori => Set<Contatore>();
    public DbSet<StoricoModifica> Storico => Set<StoricoModifica>();
    public DbSet<Impostazione> Impostazioni => Set<Impostazione>();
    public DbSet<VisualizzazioneRecente> VisualizzazioniRecenti => Set<VisualizzazioneRecente>();
    public DbSet<Traduzione> Traduzioni => Set<Traduzione>();
    public DbSet<LottoImport> LottiImport => Set<LottoImport>();
    public DbSet<RigaImport> RigheImport => Set<RigaImport>();
    public DbSet<ModelloMapping> ModelliMapping => Set<ModelloMapping>();
    public DbSet<AggiornamentoMassivo> AggiornamentiMassivi => Set<AggiornamentoMassivo>();
    public DbSet<RigaAggiornamento> RigheAggiornamento => Set<RigaAggiornamento>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<JobItem> JobItems => Set<JobItem>();
    public DbSet<Proposta> Proposte => Set<Proposta>();
    public DbSet<Pianificazione> Pianificazioni => Set<Pianificazione>();
    public DbSet<LogSistema> LogSistema => Set<LogSistema>();
    public DbSet<InteresseBeta> InteressiBeta => Set<InteresseBeta>();
    public DbSet<RegolaValidazione> RegoleValidazione => Set<RegolaValidazione>();
    public DbSet<Azione> Azioni => Set<Azione>();
    public DbSet<StatoLead> StatiLead => Set<StatoLead>();
    public DbSet<FaseOpportunita> FasiOpportunita => Set<FaseOpportunita>();
    public DbSet<FinalitaTrattamento> FinalitaTrattamenti => Set<FinalitaTrattamento>();
    public DbSet<VersioneInformativa> VersioniInformativa => Set<VersioneInformativa>();
    public DbSet<VoceBlackList> BlackList => Set<VoceBlackList>();
    public DbSet<EsclusioneGdpr> EsclusioniGdpr => Set<EsclusioneGdpr>();
    public DbSet<Consenso> Consensi => Set<Consenso>();
    public DbSet<RichiestaInteressato> RichiesteInteressati => Set<RichiestaInteressato>();
    public DbSet<ModuloWeb> ModuliWeb => Set<ModuloWeb>();
    public DbSet<RegolaScoringLead> RegoleScoringLead => Set<RegolaScoringLead>();
    public DbSet<ConversazioneAssistente> ConversazioniAssistente => Set<ConversazioneAssistente>();
    public DbSet<MessaggioAssistente> MessaggiAssistente => Set<MessaggioAssistente>();
    public DbSet<AzioneAssistente> AzioniAssistente => Set<AzioneAssistente>();
    public DbSet<WhatsAppLink> WhatsAppLinks => Set<WhatsAppLink>();
    public DbSet<WhatsAppProcessedMessage> WhatsAppProcessedMessages => Set<WhatsAppProcessedMessage>();
    public DbSet<ModelloEmailPersonale> ModelliEmailPersonali => Set<ModelloEmailPersonale>();

    public IAuditContext Audit => audit;

    private IVisibilitaContext Vis => visibilita;

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<WhatsAppLink>(e =>
        {
            e.ToTable("WhatsAppLinks");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasIndex(x => x.Sender).IsUnique();
            e.HasIndex(x => x.CodeHash).IsUnique();
            e.Property(x => x.UserId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Sender).HasMaxLength(128);
            e.Property(x => x.CodeHash).HasMaxLength(64);
            e.Property(x => x.PinHash).HasMaxLength(300);
        });
        b.Entity<WhatsAppProcessedMessage>(e =>
        {
            e.ToTable("WhatsAppProcessedMessages");
            e.HasKey(x => x.MessageId);
            e.Property(x => x.MessageId).HasMaxLength(256);
            e.Property(x => x.Sender).HasMaxLength(128);
            e.Property(x => x.Reply).HasMaxLength(5000);
        });

        b.Entity<ConversazioneAssistente>(e =>
        {
            e.ToTable("ConversazioniAssistente");
            e.HasIndex(x => new { x.UtenteId, x.AggiornatoIl });
            e.Property(x => x.UtenteId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Titolo).HasMaxLength(160).IsRequired();
            e.HasMany(x => x.Messaggi).WithOne(x => x.Conversazione)
                .HasForeignKey(x => x.ConversazioneAssistenteId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Azioni).WithOne(x => x.Conversazione)
                .HasForeignKey(x => x.ConversazioneAssistenteId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<MessaggioAssistente>(e =>
        {
            e.ToTable("MessaggiAssistente");
            e.HasIndex(x => new { x.ConversazioneAssistenteId, x.CreatoIl });
            e.Property(x => x.Ruolo).HasMaxLength(16).IsRequired();
            e.Property(x => x.Contenuto).HasMaxLength(16000).IsRequired();
            e.Property(x => x.Metadati).HasMaxLength(2000);
            e.Property(x => x.Dati);
        });
        b.Entity<AzioneAssistente>(e =>
        {
            e.ToTable("AzioniAssistente");
            e.HasIndex(x => new { x.UtenteId, x.Stato, x.ScadeIl });
            e.Property(x => x.UtenteId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Tipo).HasMaxLength(40).IsRequired();
            e.Property(x => x.Stato).HasMaxLength(20).IsRequired();
            e.Property(x => x.Riepilogo).HasMaxLength(1000).IsRequired();
            e.Property(x => x.Anteprima).HasMaxLength(16000);
            e.Property(x => x.Risultato).HasMaxLength(4000);
        });

        // Permessi per record (piano): un utente non Admin vede i record di cui è proprietario, quelli condivisi
        // con lui e quelli senza proprietario. I Contatti seguono la loro Azienda. Il filtro vale anche per le
        // query composte (liste, export, report, dashboard, ricerca).
        // Il cestino è invisibile alle query normali: si legge con IgnoreQueryFilters().
        b.Entity<OggettoCustom>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<CampoOggetto>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<CampoCustom>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<CampoCalcolato>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<DefinizioneRelazione>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<VistaOggetto>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<RegolaValidazione>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<Azione>().HasQueryFilter(x => x.EliminatoIl == null);
        b.Entity<Azienda>().HasQueryFilter(a => !this.Vis.Filtra
            || a.ProprietarioId == this.Vis.UtenteId
            || CondivisioniRecord.Any(c => c.Entita == "azienda" && c.RecordId == a.Id
                && (c.UtenteId == this.Vis.UtenteId || c.UtenteId == "*")));
        b.Entity<RecordOggetto>().HasQueryFilter(r => !this.Vis.Filtra
            || r.ProprietarioId == this.Vis.UtenteId
            || CondivisioniRecord.Any(c => c.Entita == "oggetto" && c.RecordId == r.Id
                && (c.UtenteId == this.Vis.UtenteId || c.UtenteId == "*")));
        b.Entity<Contatto>().HasQueryFilter(c => !this.Vis.Filtra || Aziende.Any(a => a.Id == c.AziendaId));

        b.Entity<ChiaveApi>(e =>
        {
            e.ToTable("ChiaviApi");
            e.HasIndex(x => x.Prefisso).IsUnique();
            e.HasIndex(x => x.UtenteId);
            e.Property(x => x.Nome).HasMaxLength(80).IsRequired();
            e.Property(x => x.Prefisso).HasMaxLength(16).IsRequired();
            e.Property(x => x.HashSegreto).HasMaxLength(128).IsRequired();
            e.Property(x => x.UtenteId).HasMaxLength(64).IsRequired();
        });

        b.Entity<ChiaveMcp>(e =>
        {
            e.ToTable("ChiaviMcp");
            e.HasIndex(x => x.Prefisso).IsUnique();
            e.HasIndex(x => x.UtenteId);
            e.Property(x => x.Nome).HasMaxLength(80).IsRequired();
            e.Property(x => x.Prefisso).HasMaxLength(16).IsRequired();
            e.Property(x => x.HashSegreto).HasMaxLength(128).IsRequired();
            e.Property(x => x.UtenteId).HasMaxLength(64).IsRequired();
        });

        b.Entity<CondivisioneRecord>(e =>
        {
            e.ToTable("CondivisioneRecord");
            e.HasIndex(x => new { x.Entita, x.RecordId, x.UtenteId }).IsUnique();
            e.HasIndex(x => x.UtenteId);
            e.Property(x => x.Entita).HasMaxLength(16);
            e.Property(x => x.UtenteId).HasMaxLength(64);
            e.Property(x => x.Diritto).HasMaxLength(16);
        });

        b.Entity<Azienda>(e =>
        {
            e.ToTable("Aziende");
            e.HasIndex(x => x.CrmKey).IsUnique();
            e.HasIndex(x => x.PartitaIva).IsUnique().HasFilter("PartitaIva IS NOT NULL");
            e.HasIndex(x => x.RagioneSociale);
            e.HasIndex(x => x.QualificaId);
            e.HasIndex(x => new { x.Paese, x.Settore });
            e.Property(x => x.RagioneSociale).IsRequired();
            e.Property(x => x.Regione).HasMaxLength(80);
            e.Property(x => x.Nazione).HasMaxLength(120).HasDefaultValue("Italia").IsRequired();
            e.Property(x => x.Fatturato).HasConversion<double?>();
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.TipoAzienda).HasConversion<string>().HasMaxLength(40);
            e.HasOne(x => x.Qualifica).WithMany().HasForeignKey(x => x.QualificaId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Contatti).WithOne(x => x.Azienda).HasForeignKey(x => x.AziendaId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.ChiaviEsterne).WithOne().HasForeignKey(x => x.AziendaId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Contatto>(e =>
        {
            e.ToTable("Contatti");
            e.HasIndex(x => x.CrmKey).IsUnique();
            e.HasIndex(x => x.Email).IsUnique().HasFilter("Email IS NOT NULL");
            e.HasIndex(x => x.AziendaId).IsUnique().HasFilter("Principale = 1").HasDatabaseName("IX_Contatti_Principale");
            e.HasIndex(x => x.AziendaId);
            e.HasIndex(x => new { x.AziendaId, x.CategoriaRuolo });
            e.HasIndex(x => new { x.AziendaId, x.RuoloCercato });
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Ignore(x => x.NomeCompleto);
            e.HasMany(x => x.Esperienze).WithOne().HasForeignKey(x => x.ContattoId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ModelloEmailPersonale>(e =>
        {
            e.ToTable("ModelliEmailPersonali");
            e.Property(x => x.UtenteId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Nome).HasMaxLength(120).IsRequired();
            e.Property(x => x.Oggetto).HasMaxLength(300).IsRequired();
            e.Property(x => x.CorpoHtml).HasMaxLength(100_000).IsRequired();
            e.Property(x => x.TipoAzienda).HasConversion<string>().HasMaxLength(64);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.UtenteId, x.TipoAzienda, x.Attivo });
        });

        b.Entity<EsperienzaLinkedIn>().ToTable("EsperienzeLinkedIn");
        b.Entity<EventoFeed>(e =>
        {
            e.ToTable("EventiFeed");
            e.HasIndex(x => new { x.RilevatoIl, x.Id });
            e.HasIndex(x => new { x.AziendaId, x.RilevatoIl });
            e.HasIndex(x => x.ChiaveDedup).IsUnique();
            e.Property(x => x.Tipo).HasMaxLength(64).IsRequired();
            e.Property(x => x.Stato).HasMaxLength(32).IsRequired();
            e.Property(x => x.ChiaveDedup).HasMaxLength(300).IsRequired();
            e.Property(x => x.Evidenze).HasMaxLength(4000);
        });
        b.Entity<SnapshotImpiegoLinkedIn>(e =>
        {
            e.ToTable("SnapshotImpieghiLinkedIn");
            e.HasKey(x => x.ContattoId);
            e.HasIndex(x => x.OsservatoIl);
            e.Property(x => x.Hash).HasMaxLength(128).IsRequired();
        });
        b.Entity<CacheLinkedIn>(e =>
        {
            e.ToTable("CacheLinkedIn");
            e.HasKey(x => x.Chiave);
            e.HasIndex(x => x.ScadeIl);
            e.Property(x => x.Chiave).HasMaxLength(64);
            e.Property(x => x.Url).HasMaxLength(2000).IsRequired();
        });
        b.Entity<ConsumoLinkedIn>(e =>
        {
            e.ToTable("ConsumiLinkedIn");
            e.HasKey(x => new { x.UtenteId, x.Giorno, x.Ora });
            e.Property(x => x.UtenteId).HasMaxLength(64);
        });
        b.Entity<Qualifica>(e => { e.ToTable("Qualifiche"); e.HasIndex(x => x.Nome).IsUnique(); });
        b.Entity<TipoChiaveEsterna>(e => { e.ToTable("TipiChiaveEsterna"); e.HasIndex(x => x.Codice).IsUnique(); });
        b.Entity<ChiaveEsterna>(e =>
        {
            e.ToTable("ChiaviEsterne");
            e.HasIndex(x => new { x.TipoId, x.Valore }).IsUnique();
            e.HasOne(x => x.Tipo).WithMany().HasForeignKey(x => x.TipoId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CampoCustom>(e => { e.ToTable("CampiCustom"); e.HasIndex(x => new { x.Entita, x.Chiave }).IsUnique().HasFilter("EliminatoIl IS NULL"); });
        b.Entity<DefaultCampo>(e =>
        {
            e.ToTable("DefaultCampi");
            e.HasIndex(x => new { x.Entita, x.Chiave }).IsUnique();
        });
        b.Entity<LayoutOggetto>(e =>
        {
            e.ToTable("LayoutOggetti");
            e.HasIndex(x => x.Oggetto).IsUnique();
        });
        b.Entity<PermessoCampo>(e =>
        {
            e.ToTable("PermessiCampo");
            e.HasIndex(x => new { x.Oggetto, x.Chiave, x.Ruolo }).IsUnique();
        });
        b.Entity<EtichettaCampoCore>(e =>
        {
            e.ToTable("EtichetteCampiCore");
            e.HasIndex(x => new { x.Entita, x.Chiave }).IsUnique();
        });
        b.Entity<CampoCalcolato>(e =>
        {
            e.ToTable("CampiCalcolati");
            e.HasIndex(x => new { x.Entita, x.Chiave }).IsUnique().HasFilter("OggettoCustomId IS NULL AND EliminatoIl IS NULL");
            e.HasIndex(x => new { x.OggettoCustomId, x.Chiave }).IsUnique().HasFilter("OggettoCustomId IS NOT NULL AND EliminatoIl IS NULL");
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.OggettoCustomId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OggettoCustom>(e => { e.ToTable("OggettiCustom"); e.HasIndex(x => x.Codice).IsUnique().HasFilter("EliminatoIl IS NULL"); });
        b.Entity<CampoOggetto>(e =>
        {
            e.ToTable("CampiOggetto");
            e.HasIndex(x => new { x.OggettoCustomId, x.Chiave }).IsUnique().HasFilter("EliminatoIl IS NULL");
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.OggettoCustomId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RecordOggetto>(e =>
        {
            e.ToTable("RecordOggetto");
            e.HasIndex(x => new { x.OggettoCustomId, x.Titolo });
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.OggettoCustomId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Version).IsConcurrencyToken();
        });
        b.Entity<DefinizioneRelazione>(e =>
        {
            e.ToTable("DefinizioniRelazione");
            e.HasIndex(x => new { x.SorgenteTipo, x.SorgenteOggettoId, x.Chiave }).IsUnique()
                .HasFilter("SorgenteOggettoId IS NOT NULL AND EliminatoIl IS NULL");
            e.HasIndex(x => new { x.SorgenteTipo, x.Chiave }).IsUnique()
                .HasFilter("SorgenteOggettoId IS NULL AND EliminatoIl IS NULL");
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.SorgenteOggettoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.DestinazioneOggettoId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RelazioneOggetto>(e =>
        {
            e.ToTable("RelazioniOggetto", t =>
            {
                t.HasCheckConstraint("CK_Relazioni_Sorgente", "(SorgenteAziendaId IS NOT NULL) + (SorgenteContattoId IS NOT NULL) + (SorgenteRecordId IS NOT NULL) = 1");
                t.HasCheckConstraint("CK_Relazioni_Destinazione", "(DestinazioneAziendaId IS NOT NULL) + (DestinazioneContattoId IS NOT NULL) + (DestinazioneRecordId IS NOT NULL) = 1");
            });
            e.HasOne<DefinizioneRelazione>().WithMany().HasForeignKey(x => x.DefinizioneRelazioneId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Azienda>().WithMany().HasForeignKey(x => x.SorgenteAziendaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Contatto>().WithMany().HasForeignKey(x => x.SorgenteContattoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RecordOggetto>().WithMany().HasForeignKey(x => x.SorgenteRecordId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Azienda>().WithMany().HasForeignKey(x => x.DestinazioneAziendaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Contatto>().WithMany().HasForeignKey(x => x.DestinazioneContattoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RecordOggetto>().WithMany().HasForeignKey(x => x.DestinazioneRecordId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.DefinizioneRelazioneId, x.SorgenteAziendaId }).IsUnique().HasFilter("SorgenteAziendaId IS NOT NULL");
            e.HasIndex(x => new { x.DefinizioneRelazioneId, x.SorgenteContattoId }).IsUnique().HasFilter("SorgenteContattoId IS NOT NULL");
            e.HasIndex(x => new { x.DefinizioneRelazioneId, x.SorgenteRecordId }).IsUnique().HasFilter("SorgenteRecordId IS NOT NULL");
            e.HasIndex(x => new { x.DefinizioneRelazioneId, x.DestinazioneAziendaId });
            e.HasIndex(x => new { x.DefinizioneRelazioneId, x.DestinazioneContattoId });
            e.HasIndex(x => new { x.DefinizioneRelazioneId, x.DestinazioneRecordId });
        });
        b.Entity<ReportSalvato>(e => { e.ToTable("ReportSalvati"); e.HasIndex(x => x.OwnerId); });
        b.Entity<Dashboard>(e => { e.ToTable("Dashboards"); e.HasIndex(x => x.OwnerId); });
        b.Entity<Vista>(e => { e.ToTable("Viste"); e.HasIndex(x => x.OwnerId); });
        b.Entity<CestinoRecord>(e =>
        {
            e.ToTable("CestinoRecord");
            e.Property(x => x.Tipo).HasMaxLength(20).IsRequired();
            e.Property(x => x.Titolo).HasMaxLength(500).IsRequired();
            e.Property(x => x.EliminatoDa).HasMaxLength(450).IsRequired();
            e.Property(x => x.ProprietarioId).HasMaxLength(450);
            e.HasIndex(x => x.EliminatoIl);
            e.HasIndex(x => x.EliminatoDa);
            e.HasIndex(x => x.ProprietarioId);
        });
        b.Entity<VistaOggetto>(e =>
        {
            e.ToTable("VisteOggetto");
            e.HasIndex(x => new { x.OggettoCustomId, x.OwnerId });
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.OggettoCustomId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Contatore>(e => { e.ToTable("Contatori"); e.HasKey(x => x.Nome); });
        b.Entity<Impostazione>(e => { e.ToTable("Impostazioni"); e.HasKey(x => x.Chiave); });
        b.Entity<VisualizzazioneRecente>(e =>
        {
            e.ToTable("VisualizzazioniRecenti");
            e.HasIndex(x => new { x.UtenteId, x.Tipo, x.OggettoCustomId, x.RecordId }).IsUnique();
            e.HasIndex(x => new { x.UtenteId, x.VistoIl });
        });
        b.Entity<Traduzione>(e =>
        {
            e.ToTable("Traduzioni");
            e.Property(x => x.Chiave).HasMaxLength(160).IsRequired();
            e.Property(x => x.Lingua).HasMaxLength(16).IsRequired();
            e.Property(x => x.Valore).HasMaxLength(2000).IsRequired();
            e.Property(x => x.Descrizione).HasMaxLength(500);
            e.HasIndex(x => new { x.Chiave, x.Lingua }).IsUnique();
        });
        b.Entity<StoricoModifica>(e =>
        {
            e.ToTable("StoricoModifiche");
            e.HasIndex(x => new { x.Entita, x.EntitaId, x.Data });
            e.HasIndex(x => new { x.AziendaId, x.Data });
            e.HasIndex(x => new { x.UtenteId, x.Data });
            e.HasIndex(x => x.Data).HasDatabaseName("IX_StoricoModifiche_Data");
        });
        b.Entity<LottoImport>(e =>
        {
            e.ToTable("LottiImport");
            e.HasMany(x => x.RigheDettaglio).WithOne().HasForeignKey(x => x.LottoImportId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<RigaImport>(e => { e.ToTable("RigheImport"); e.HasIndex(x => x.LottoImportId); });
        b.Entity<AggiornamentoMassivo>(e =>
        {
            e.ToTable("AggiornamentiMassivi");
            e.HasMany(x => x.Righe).WithOne().HasForeignKey(x => x.AggiornamentoMassivoId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<RigaAggiornamento>(e => { e.ToTable("RigheAggiornamento"); e.HasIndex(x => x.AggiornamentoMassivoId); });
        b.Entity<ModelloMapping>().ToTable("ModelliMapping");
        b.Entity<Job>(e =>
        {
            e.ToTable("Jobs");
            e.HasMany(x => x.Items).WithOne(x => x.Job).HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.Stato);
        });
        b.Entity<JobItem>(e =>
        {
            e.ToTable("JobItems");
            e.HasIndex(x => new { x.Stato, x.ProssimoTentativo });
            e.HasIndex(x => x.JobId);
        });
        b.Entity<Proposta>(e =>
        {
            e.ToTable("Proposte");
            e.HasIndex(x => new { x.Stato, x.Tipo });
            e.HasIndex(x => new { x.Entita, x.EntitaId, x.Campo });
        });
        b.Entity<Pianificazione>().ToTable("Pianificazioni");
        b.Entity<RegolaValidazione>(e =>
        {
            e.ToTable("RegoleValidazione");
            e.Property(x => x.Nome).HasMaxLength(120).IsRequired();
            e.Property(x => x.Messaggio).HasMaxLength(1000).IsRequired();
            e.Property(x => x.Espressione).HasMaxLength(2000).IsRequired();
            e.Property(x => x.CampoMessaggio).HasMaxLength(160);
            e.HasIndex(x => new { x.Entita, x.OggettoCustomId, x.Nome }).IsUnique().HasFilter("EliminatoIl IS NULL");
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.OggettoCustomId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Azione>(e =>
        {
            e.ToTable("Azioni");
            e.Property(x => x.Etichetta).HasMaxLength(120).IsRequired();
            e.Property(x => x.Configurazione).HasMaxLength(32_000).IsRequired();
            e.HasIndex(x => new { x.SorgenteTipo, x.SorgenteOggettoId, x.Ordine });
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.SorgenteOggettoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<OggettoCustom>().WithMany().HasForeignKey(x => x.DestinazioneOggettoId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<InteresseBeta>(e =>
        {
            e.ToTable("InteressiBeta");
            e.Property(x => x.Nome).HasMaxLength(80);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.EmailNormalizzata).HasMaxLength(254);
            e.Property(x => x.VersioneInformativa).HasMaxLength(32);
            e.Property(x => x.Origine).HasMaxLength(32);
            e.HasIndex(x => x.EmailNormalizzata).IsUnique();
            e.HasIndex(x => x.CreatedAt);
        });
        b.Entity<StatoLead>(e =>
        {
            e.ToTable("StatiLead");
            e.Property(x => x.Codice).HasMaxLength(64).IsRequired();
            e.Property(x => x.Nome).HasMaxLength(120).IsRequired();
            e.HasIndex(x => x.Codice).IsUnique();
        });
        b.Entity<FaseOpportunita>(e =>
        {
            e.ToTable("FasiOpportunita");
            e.Property(x => x.Codice).HasMaxLength(64).IsRequired();
            e.Property(x => x.Nome).HasMaxLength(120).IsRequired();
            e.HasIndex(x => x.Codice).IsUnique();
        });
        b.Entity<FinalitaTrattamento>(e =>
        {
            e.ToTable("FinalitaTrattamento");
            e.Property(x => x.Codice).HasMaxLength(64).IsRequired();
            e.Property(x => x.Nome).HasMaxLength(160).IsRequired();
            e.Property(x => x.Descrizione).HasMaxLength(2000).IsRequired();
            e.HasIndex(x => x.Codice).IsUnique();
        });
        b.Entity<VoceBlackList>(e =>
        {
            e.ToTable("VoceBlackList");
            e.Property(x => x.ValoreHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Valore).HasMaxLength(320);
            e.Property(x => x.Nome).HasMaxLength(300);
            e.Property(x => x.Note).HasMaxLength(2000);
            e.Property(x => x.MotivoRimozione).HasMaxLength(2000);
            // Business e vecchie righe OptOut possono coesistere; le nuove opposizioni sono in EsclusioniGdpr.
            e.HasIndex(x => new { x.Livello, x.TipoLista, x.ValoreHash }).IsUnique().HasFilter("RimossaIl IS NULL");
            e.HasIndex(x => x.ContattoId);
            e.HasIndex(x => x.AziendaId);
        });
        b.Entity<EsclusioneGdpr>(e =>
        {
            e.ToTable("EsclusioniGdpr");
            e.Property(x => x.ValoreHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.RimossaDa).HasMaxLength(64);
            e.Property(x => x.MotivoRimozione).HasMaxLength(2000);
            // SQLite considera distinti i NULL: due indici filtrati separano l'opposizione
            // generale (finalità nulla) dalle proiezioni per finalità.
            e.HasIndex(x => new { x.Livello, x.ValoreHash }).IsUnique()
                .HasFilter("RimossaIl IS NULL AND FinalitaTrattamentoId IS NULL");
            e.HasIndex(x => new { x.Livello, x.ValoreHash, x.FinalitaTrattamentoId }).IsUnique()
                .HasFilter("RimossaIl IS NULL AND FinalitaTrattamentoId IS NOT NULL");
            e.HasIndex(x => x.ScadeIl);
            e.HasIndex(x => x.ContattoId);
            e.HasIndex(x => x.AziendaId);
            e.HasIndex(x => x.ConsensoId);
            e.HasOne<Consenso>().WithMany().HasForeignKey(x => x.ConsensoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<FinalitaTrattamento>().WithMany().HasForeignKey(x => x.FinalitaTrattamentoId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<VersioneInformativa>(e =>
        {
            e.ToTable("VersioniInformativa");
            e.Property(x => x.Codice).HasMaxLength(64).IsRequired();
            e.Property(x => x.Lingua).HasMaxLength(16).IsRequired();
            e.Property(x => x.Numero).HasMaxLength(32).IsRequired();
            e.Property(x => x.Testo).HasMaxLength(100_000).IsRequired();
            e.Property(x => x.Hash).HasMaxLength(128).IsRequired();
            e.HasIndex(x => new { x.Codice, x.Numero }).IsUnique();
        });
        b.Entity<Consenso>(e =>
        {
            e.ToTable("Consensi");
            e.Property(x => x.Soggetto).HasMaxLength(320).IsRequired();
            e.Property(x => x.EmailNormalizzata).HasMaxLength(254);
            e.Property(x => x.Fonte).HasMaxLength(64).IsRequired();
            e.Property(x => x.Modulo).HasMaxLength(120);
            e.Property(x => x.SubmissionId).HasMaxLength(128);
            e.Property(x => x.IndirizzoIp).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(1024);
            e.Property(x => x.Prova).HasMaxLength(4000);
            e.Property(x => x.TokenRevocaHash).HasMaxLength(128);
            e.Property(x => x.TokenOptInHash).HasMaxLength(128);
            e.HasIndex(x => new { x.Soggetto, x.FinalitaTrattamentoId, x.RegistratoIl });
            e.HasIndex(x => new { x.EmailNormalizzata, x.FinalitaTrattamentoId, x.RegistratoIl });
            e.HasIndex(x => x.EmailNormalizzata);
            e.HasIndex(x => x.TokenRevocaHash).IsUnique().HasFilter("TokenRevocaHash IS NOT NULL");
            e.HasIndex(x => x.TokenOptInHash).IsUnique().HasFilter("TokenOptInHash IS NOT NULL");
            e.HasOne(x => x.FinalitaTrattamento).WithMany().HasForeignKey(x => x.FinalitaTrattamentoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.VersioneInformativa).WithMany().HasForeignKey(x => x.VersioneInformativaId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RichiestaInteressato>(e =>
        {
            e.ToTable("RichiesteInteressati");
            e.Property(x => x.Soggetto).HasMaxLength(320).IsRequired();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Descrizione).HasMaxLength(4000);
            e.Property(x => x.Esito).HasMaxLength(4000);
            e.Property(x => x.EvasaDa).HasMaxLength(64);
            e.HasIndex(x => new { x.Stato, x.CreatedAt });
            e.HasIndex(x => x.Soggetto);
        });
        b.Entity<ModuloWeb>(e =>
        {
            e.ToTable("ModuliWeb");
            e.Property(x => x.Slug).HasMaxLength(120).IsRequired();
            e.Property(x => x.Nome).HasMaxLength(160).IsRequired();
            e.Property(x => x.Configurazione).HasMaxLength(32_000).IsRequired();
            e.Property(x => x.HtmlTemplate).HasMaxLength(100_000).IsRequired();
            e.Property(x => x.CssTemplate).HasMaxLength(100_000).IsRequired();
            e.HasIndex(x => new { x.Slug, x.NumeroVersione }).IsUnique();
            e.HasOne(x => x.VersioneInformativa).WithMany().HasForeignKey(x => x.VersioneInformativaId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<RegolaScoringLead>(e =>
        {
            e.ToTable("RegoleScoringLead");
            e.Property(x => x.Nome).HasMaxLength(160).IsRequired();
            e.Property(x => x.Campo).HasMaxLength(160).IsRequired();
            e.Property(x => x.Operatore).HasMaxLength(32).IsRequired();
            e.Property(x => x.Valore).HasMaxLength(1000);
            e.HasIndex(x => new { x.Campo, x.Nome }).IsUnique();
        });
        b.Entity<LogSistema>(e =>
        {
            e.ToTable("LogSistema");
            e.Property(x => x.Livello).HasMaxLength(24);
            e.Property(x => x.Evento).HasMaxLength(128);
            e.Property(x => x.Categoria).HasMaxLength(256);
            e.Property(x => x.UtenteId).HasMaxLength(64);
            e.Property(x => x.UtenteEmail).HasMaxLength(320);
            e.Property(x => x.IndirizzoIp).HasMaxLength(64);
            e.Property(x => x.ProvenienzaIp).HasMaxLength(512);
            e.Property(x => x.Metodo).HasMaxLength(16);
            e.Property(x => x.Percorso).HasMaxLength(2048);
            e.Property(x => x.TraceId).HasMaxLength(128);
            e.HasIndex(x => x.Data);
            e.HasIndex(x => new { x.Livello, x.Data });
            e.HasIndex(x => new { x.Evento, x.Data });
            e.HasIndex(x => new { x.UtenteId, x.Data });
        });
    }

    private bool _savingAudit;
    /// <summary>Vero mentre il contesto accoda il job «Indovina email» di un Contatto principale: quel salvataggio non rientra nel controllo.</summary>
    private bool _accodandoPrincipali;
    /// <summary>Vero mentre il contesto accoda il job «Classifica tipo azienda»: quel salvataggio non rientra nel controllo.</summary>
    private bool _accodandoClassificazioni;

    /// <summary>Primo Admin in ordine di email: proprietario predefinito dei record creati senza un utente.</summary>
    private async Task<string?> AdminPredefinitoAsync(CancellationToken ct) =>
        await (from ur in UserRoles
               join r in Roles on ur.RoleId equals r.Id
               join u in Users on ur.UserId equals u.Id
               where r.NormalizedName == "ADMIN"
               orderby u.Email
               select u.Id).FirstOrDefaultAsync(ct);

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        if (_savingAudit) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);

        // I record nuovi ricevono le condivisioni predefinite dell'utente («condividi sempre») dopo il salvataggio,
        // quando hanno già un Id.
        var nuovi = ChangeTracker.Entries().Where(e => e.State == EntityState.Added && (e.Entity is Azienda || e.Entity is RecordOggetto))
            .Select(e => e.Entity).ToList();
        // Un Contatto che diventa principale: va letto prima del salvataggio, quando si vede il valore precedente.
        var principali = _accodandoPrincipali ? new List<Contatto>() : ContattiDiventatiPrincipali();
        // Un'Azienda salvata senza Tipo: va letto prima del salvataggio, quando il ChangeTracker conosce ancora gli stati.
        var senzaTipo = _accodandoClassificazioni || _savingAudit ? [] : AziendeSenzaTipo();
        var n = await SalvaConAuditAsync(acceptAllChangesOnSuccess, ct);
        if (nuovi.Count > 0 && Vis.UtenteId is { } uid) await CondividiPredefiniteAsync(nuovi, uid, ct);
        if (principali.Count > 0) await AccodaIndovinaEmailPrincipaliAsync(principali, ct);
        if (senzaTipo.Count > 0) await AccodaClassificaTipoAziendeAsync(senzaTipo, ct);
        return n;
    }

    /// <summary>Le Aziende che questo salvataggio crea o modifica e che restano senza Tipo azienda.</summary>
    private List<Azienda> AziendeSenzaTipo() =>
        ChangeTracker.Entries<Azienda>()
            .Where(e => (e.State == EntityState.Added || e.State == EntityState.Modified) && e.Entity.TipoAzienda is null)
            .Select(e => e.Entity).ToList();

    /// <summary>
    /// «Classifica tipo azienda» sulle Aziende senza Tipo. Un solo job per salvataggio, senza duplicare un elemento
    /// già in coda. Il Tipo si ricontrolla quando il job parte: nel frattempo potrebbe essere arrivato.
    /// </summary>
    private async Task AccodaClassificaTipoAziendeAsync(List<Azienda> aziende, CancellationToken ct)
    {
        var ids = aziende.Select(a => a.Id).Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0 || !await ImpostazioniArricchimento.ClassificaTipoAutomaticoAttivoAsync(this, ct)) return;
        var giaInCoda = await JobItems.AsNoTracking()
            .Where(i => ids.Contains(i.EntitaId) && i.Job!.Tipo == OrigineJob.TipoClassificaTipoAzienda
                && (i.Job.Stato == StatoJob.InCoda || i.Job.Stato == StatoJob.InCorso || i.Job.Stato == StatoJob.InPausa)
                && (i.Stato == StatoItem.InCoda || i.Stato == StatoItem.InCorso))
            .Select(i => i.EntitaId).ToListAsync(ct);
        var daAccodare = ids.Except(giaInCoda).ToList();
        if (daAccodare.Count == 0) return;

        var ownTx = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(ct) : null;
        _accodandoClassificazioni = true;
        try
        {
            var job = new Job
            {
                Tipo = OrigineJob.TipoClassificaTipoAzienda, Entita = EntitaTipo.Azienda, Stato = StatoJob.InCoda, Totale = daAccodare.Count,
                UtenteId = AuditContext.Sistema, CreatoIl = DateTime.UtcNow, Parametri = OrigineJob.ClassificaTipoAutomatico,
                Descrizione = daAccodare.Count == 1 ? "Classifica tipo azienda" : $"Classifica tipo azienda su {daAccodare.Count} aziende",
            };
            Jobs.Add(job);
            await SaveChangesAsync(true, ct);
            foreach (var chunk in daAccodare.Chunk(1000))
            {
                JobItems.AddRange(chunk.Select(id => new JobItem { JobId = job.Id, EntitaId = id, Stato = StatoItem.InCoda }));
                await SaveChangesAsync(true, ct);
            }
            if (ownTx is not null) await ownTx.CommitAsync(ct);
        }
        finally
        {
            _accodandoClassificazioni = false;
            if (ownTx is not null) await ownTx.DisposeAsync();
        }
    }

    /// <summary>I Contatti che, con questo salvataggio, diventano principali: nuovi con il flag, o passati da non principali a principali.</summary>
    private List<Contatto> ContattiDiventatiPrincipali() =>
        ChangeTracker.Entries<Contatto>()
            .Where(e => e.Entity.Principale && (e.State == EntityState.Added ||
                e.State == EntityState.Modified && e.Property(nameof(Contatto.Principale)).IsModified
                && e.OriginalValues.GetValue<bool>(nameof(Contatto.Principale)) == false))
            .Select(e => e.Entity).ToList();

    /// <summary>
    /// «Indovina email» sul Contatto principale che non ha un'email. Un solo job per salvataggio, senza duplicare
    /// un elemento già in coda. Il controllo dell'email si ripete quando il job parte: nel frattempo potrebbe essere arrivata.
    /// </summary>
    private async Task AccodaIndovinaEmailPrincipaliAsync(List<Contatto> principali, CancellationToken ct)
    {
        var ids = principali.Select(c => c.Id).Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0 || !await ImpostazioniArricchimento.IndovinaEmailPrincipaleAttivoAsync(this, ct)) return;
        var senzaEmail = await Contatti.AsNoTracking()
            .Where(c => ids.Contains(c.Id) && (c.Email == null || c.Email.Trim() == "") && c.CancellazioneGdprIl == null)
            .Select(c => c.Id).ToListAsync(ct);
        var giaInCoda = await JobItems.AsNoTracking()
            .Where(i => senzaEmail.Contains(i.EntitaId) && i.Job!.Tipo == OrigineJob.TipoIndovinaEmail
                && (i.Job.Stato == StatoJob.InCoda || i.Job.Stato == StatoJob.InCorso || i.Job.Stato == StatoJob.InPausa)
                && (i.Stato == StatoItem.InCoda || i.Stato == StatoItem.InCorso))
            .Select(i => i.EntitaId).ToListAsync(ct);
        var daAccodare = senzaEmail.Except(giaInCoda).ToList();
        if (daAccodare.Count == 0) return;

        var ownTx = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(ct) : null;
        _accodandoPrincipali = true;
        try
        {
            var job = new Job
            {
                Tipo = OrigineJob.TipoIndovinaEmail, Entita = EntitaTipo.Contatto, Stato = StatoJob.InCoda, Totale = daAccodare.Count,
                UtenteId = AuditContext.Sistema, CreatoIl = DateTime.UtcNow, Parametri = OrigineJob.PrincipaleAutomatico,
                Descrizione = daAccodare.Count == 1 ? "Indovina email sul contatto principale" : $"Indovina email su {daAccodare.Count} contatti principali",
            };
            Jobs.Add(job);
            await SaveChangesAsync(true, ct);
            foreach (var chunk in daAccodare.Chunk(1000))
            {
                JobItems.AddRange(chunk.Select(id => new JobItem { JobId = job.Id, EntitaId = id, Stato = StatoItem.InCoda }));
                await SaveChangesAsync(true, ct);
            }
            if (ownTx is not null) await ownTx.CommitAsync(ct);
        }
        finally
        {
            _accodandoPrincipali = false;
            if (ownTx is not null) await ownTx.DisposeAsync();
        }
    }

    private async Task CondividiPredefiniteAsync(List<object> nuovi, string uid, CancellationToken ct)
    {
        var utente = await Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid, ct);
        if (utente is null || !utente.CondividiSempre) return;
        var predefinite = (JsonSerializer.Deserialize<List<CondivisioneDefault>>(utente.CondivisionePredefinita) ?? [])
            .Where(p => p.Tutti || (p.UtenteId is not null && p.UtenteId != uid))
            .DistinctBy(p => p.Tutti ? DestinatariCondivisione.TuttiGliUtenti : p.UtenteId)
            .ToList();
        if (predefinite.Count == 0) return;
        var ora = DateTime.UtcNow;
        foreach (var entita in nuovi)
        {
            var (tipo, id) = entita is Azienda a ? (EntitaCondivisibili.Azienda, a.Id) : (EntitaCondivisibili.Oggetto, ((RecordOggetto)entita).Id);
            foreach (var p in predefinite)
                CondivisioniRecord.Add(new CondivisioneRecord
                {
                    Entita = tipo, RecordId = id, UtenteId = p.Tutti ? DestinatariCondivisione.TuttiGliUtenti : p.UtenteId!,
                    Diritto = p.Diritto, CreatedAt = ora, CreatedBy = uid, UpdatedAt = ora, UpdatedBy = uid,
                });
        }
        await base.SaveChangesAsync(true, ct);
    }

    private async Task<int> SalvaConAuditAsync(bool acceptAllChangesOnSuccess, CancellationToken ct)
    {

        // Ogni record nuovo ha un proprietario: chi lo crea, o l'Admin se la creazione non viene da una richiesta utente (job, import, arricchimento).
        var aziendeNuove = ChangeTracker.Entries<Azienda>().Where(e => e.State == EntityState.Added && e.Entity.ProprietarioId is null).Select(e => e.Entity).ToList();
        var oggettiNuovi = ChangeTracker.Entries<RecordOggetto>().Where(e => e.State == EntityState.Added && e.Entity.ProprietarioId is null).Select(e => e.Entity).ToList();
        if (aziendeNuove.Count + oggettiNuovi.Count > 0)
        {
            var proprietario = Vis.UtenteId ?? await AdminPredefinitoAsync(ct);
            if (proprietario is not null)
            {
                foreach (var a in aziendeNuove) a.ProprietarioId = proprietario;
                foreach (var r in oggettiNuovi) r.ProprietarioId = proprietario;
            }
        }

        var collector = await AuditCollector.PrepareAsync(this, audit, ct);
        if (!collector.HasWork) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);

        var ownTx = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(ct) : null;
        try
        {
            await collector.AssignCrmKeysAsync(ct);
            var n = await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
            var rows = await collector.BuildRowsAsync(ct);
            if (rows.Count > 0)
            {
                _savingAudit = true;
                try
                {
                    Storico.AddRange(rows);
                    await base.SaveChangesAsync(true, ct);
                    foreach (var r in rows) Entry(r).State = EntityState.Detached;
                }
                finally { _savingAudit = false; }
            }
            if (ownTx is not null) await ownTx.CommitAsync(ct);
            return n;
        }
        finally
        {
            if (ownTx is not null) await ownTx.DisposeAsync();
        }
    }
}
