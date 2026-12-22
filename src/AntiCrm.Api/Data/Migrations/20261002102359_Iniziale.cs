using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Iniziale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AspNetRoles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    NomeVisualizzato = table.Column<string>(type: "TEXT", nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    UserName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    PasswordHash = table.Column<string>(type: "TEXT", nullable: true),
                    SecurityStamp = table.Column<string>(type: "TEXT", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "TEXT", nullable: true),
                    PhoneNumber = table.Column<string>(type: "TEXT", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CampiCustom",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    Chiave = table.Column<string>(type: "TEXT", nullable: false),
                    Etichetta = table.Column<string>(type: "TEXT", nullable: false),
                    Tipo = table.Column<int>(type: "INTEGER", nullable: false),
                    Opzioni = table.Column<string>(type: "TEXT", nullable: true),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    VisibileInLista = table.Column<bool>(type: "INTEGER", nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampiCustom", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Contatori",
                columns: table => new
                {
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Valore = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contatori", x => x.Nome);
                });

            migrationBuilder.CreateTable(
                name: "Impostazioni",
                columns: table => new
                {
                    Chiave = table.Column<string>(type: "TEXT", nullable: false),
                    Valore = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Impostazioni", x => x.Chiave);
                });

            migrationBuilder.CreateTable(
                name: "Jobs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Tipo = table.Column<string>(type: "TEXT", nullable: false),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    Parametri = table.Column<string>(type: "TEXT", nullable: true),
                    Descrizione = table.Column<string>(type: "TEXT", nullable: true),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    Totale = table.Column<int>(type: "INTEGER", nullable: false),
                    Completati = table.Column<int>(type: "INTEGER", nullable: false),
                    Falliti = table.Column<int>(type: "INTEGER", nullable: false),
                    Saltati = table.Column<int>(type: "INTEGER", nullable: false),
                    UtenteId = table.Column<string>(type: "TEXT", nullable: false),
                    PianificazioneId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AvviatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FinitoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    MotivoPausa = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Jobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LottiImport",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    NomeFile = table.Column<string>(type: "TEXT", nullable: false),
                    Foglio = table.Column<string>(type: "TEXT", nullable: true),
                    Configurazione = table.Column<string>(type: "TEXT", nullable: false),
                    Modalita = table.Column<int>(type: "INTEGER", nullable: false),
                    ChiaveCorrispondenza = table.Column<string>(type: "TEXT", nullable: false),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    Righe = table.Column<int>(type: "INTEGER", nullable: false),
                    Nuovi = table.Column<int>(type: "INTEGER", nullable: false),
                    Aggiornati = table.Column<int>(type: "INTEGER", nullable: false),
                    Invariati = table.Column<int>(type: "INTEGER", nullable: false),
                    Saltati = table.Column<int>(type: "INTEGER", nullable: false),
                    Errori = table.Column<int>(type: "INTEGER", nullable: false),
                    UtenteId = table.Column<string>(type: "TEXT", nullable: false),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ApplicatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PercorsoFile = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LottiImport", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ModelliMapping",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Definizione = table.Column<string>(type: "TEXT", nullable: false),
                    UtenteId = table.Column<string>(type: "TEXT", nullable: false),
                    CreatoIl = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelliMapping", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Pianificazioni",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Tipo = table.Column<string>(type: "TEXT", nullable: false),
                    VistaId = table.Column<int>(type: "INTEGER", nullable: false),
                    FrequenzaGiorni = table.Column<int>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    UltimaEsecuzione = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pianificazioni", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Proposte",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    EntitaId = table.Column<int>(type: "INTEGER", nullable: false),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    Tipo = table.Column<string>(type: "TEXT", nullable: false),
                    Campo = table.Column<string>(type: "TEXT", nullable: false),
                    ValoreAttuale = table.Column<string>(type: "TEXT", nullable: true),
                    ValoreProposto = table.Column<string>(type: "TEXT", nullable: true),
                    Confidenza = table.Column<int>(type: "INTEGER", nullable: false),
                    Evidenze = table.Column<string>(type: "TEXT", nullable: true),
                    JobItemId = table.Column<long>(type: "INTEGER", nullable: true),
                    JobId = table.Column<int>(type: "INTEGER", nullable: true),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    CreataIl = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DecisaIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DecisaDa = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Proposte", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Qualifiche",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Colore = table.Column<string>(type: "TEXT", nullable: false),
                    Ordine = table.Column<int>(type: "INTEGER", nullable: false),
                    Attiva = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Qualifiche", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StoricoModifiche",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<string>(type: "TEXT", nullable: false),
                    EntitaId = table.Column<int>(type: "INTEGER", nullable: false),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    Operazione = table.Column<int>(type: "INTEGER", nullable: false),
                    Campo = table.Column<string>(type: "TEXT", nullable: false),
                    ValoreVecchio = table.Column<string>(type: "TEXT", nullable: true),
                    ValoreNuovo = table.Column<string>(type: "TEXT", nullable: true),
                    UtenteId = table.Column<string>(type: "TEXT", nullable: false),
                    Data = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Origine = table.Column<int>(type: "INTEGER", nullable: false),
                    OrigineId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoricoModifiche", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TipiChiaveEsterna",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Codice = table.Column<string>(type: "TEXT", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Normalizzazione = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TipiChiaveEsterna", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Viste",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Entita = table.Column<int>(type: "INTEGER", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                    Condivisa = table.Column<bool>(type: "INTEGER", nullable: false),
                    Definizione = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Viste", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RoleId = table.Column<string>(type: "TEXT", nullable: false),
                    ClaimType = table.Column<string>(type: "TEXT", nullable: true),
                    ClaimValue = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    ClaimType = table.Column<string>(type: "TEXT", nullable: true),
                    ClaimValue = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "TEXT", nullable: false),
                    ProviderKey = table.Column<string>(type: "TEXT", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "TEXT", nullable: true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserRoles",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    RoleId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    LoginProvider = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    JobId = table.Column<int>(type: "INTEGER", nullable: false),
                    EntitaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Stato = table.Column<int>(type: "INTEGER", nullable: false),
                    Tentativi = table.Column<int>(type: "INTEGER", nullable: false),
                    ProssimoTentativo = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AvviatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FinitoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Risultato = table.Column<string>(type: "TEXT", nullable: true),
                    Errore = table.Column<string>(type: "TEXT", nullable: true),
                    Lock = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobItems_Jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "Jobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RigheImport",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LottoImportId = table.Column<int>(type: "INTEGER", nullable: false),
                    NumeroRiga = table.Column<int>(type: "INTEGER", nullable: false),
                    Chiave = table.Column<string>(type: "TEXT", nullable: true),
                    Esito = table.Column<int>(type: "INTEGER", nullable: false),
                    Messaggio = table.Column<string>(type: "TEXT", nullable: true),
                    Differenze = table.Column<string>(type: "TEXT", nullable: true),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RigheImport", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RigheImport_LottiImport_LottoImportId",
                        column: x => x.LottoImportId,
                        principalTable: "LottiImport",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Aziende",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CrmKey = table.Column<string>(type: "TEXT", nullable: false),
                    PartitaIva = table.Column<string>(type: "TEXT", nullable: true),
                    RagioneSociale = table.Column<string>(type: "TEXT", nullable: false),
                    QualificaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Fatturato = table.Column<double>(type: "REAL", nullable: true),
                    Sito = table.Column<string>(type: "TEXT", nullable: true),
                    Telefono = table.Column<string>(type: "TEXT", nullable: true),
                    Citta = table.Column<string>(type: "TEXT", nullable: true),
                    Provincia = table.Column<string>(type: "TEXT", nullable: true),
                    LinkedInAzienda = table.Column<string>(type: "TEXT", nullable: true),
                    Confidenza = table.Column<string>(type: "TEXT", nullable: true),
                    FontePrincipale = table.Column<string>(type: "TEXT", nullable: true),
                    Note = table.Column<string>(type: "TEXT", nullable: true),
                    CustomFields = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Aziende", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Aziende_Qualifiche_QualificaId",
                        column: x => x.QualificaId,
                        principalTable: "Qualifiche",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChiaviEsterne",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: false),
                    TipoId = table.Column<int>(type: "INTEGER", nullable: false),
                    Valore = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiaviEsterne", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiaviEsterne_Aziende_AziendaId",
                        column: x => x.AziendaId,
                        principalTable: "Aziende",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChiaviEsterne_TipiChiaveEsterna_TipoId",
                        column: x => x.TipoId,
                        principalTable: "TipiChiaveEsterna",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Contatti",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CrmKey = table.Column<string>(type: "TEXT", nullable: false),
                    AziendaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    Cognome = table.Column<string>(type: "TEXT", nullable: true),
                    Ruolo = table.Column<string>(type: "TEXT", nullable: true),
                    Email = table.Column<string>(type: "TEXT", nullable: true),
                    TipoEmail = table.Column<string>(type: "TEXT", nullable: true),
                    Telefono = table.Column<string>(type: "TEXT", nullable: true),
                    LinkedIn = table.Column<string>(type: "TEXT", nullable: true),
                    Principale = table.Column<bool>(type: "INTEGER", nullable: false),
                    Attivo = table.Column<bool>(type: "INTEGER", nullable: false),
                    Note = table.Column<string>(type: "TEXT", nullable: true),
                    CustomFields = table.Column<string>(type: "TEXT", nullable: false),
                    EsitoVerificaEmail = table.Column<string>(type: "TEXT", nullable: true),
                    ConfidenzaEmail = table.Column<int>(type: "INTEGER", nullable: true),
                    EmailVerificataIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LinkedInProfileId = table.Column<string>(type: "TEXT", nullable: true),
                    LinkedInAgganciatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LinkedInHeadline = table.Column<string>(type: "TEXT", nullable: true),
                    LinkedInLocalita = table.Column<string>(type: "TEXT", nullable: true),
                    ProfiloImportatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    StatoImpiego = table.Column<string>(type: "TEXT", nullable: false),
                    AziendaAttualeDichiarata = table.Column<string>(type: "TEXT", nullable: true),
                    ImpiegoVerificatoIl = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contatti", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Contatti_Aziende_AziendaId",
                        column: x => x.AziendaId,
                        principalTable: "Aziende",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EsperienzeLinkedIn",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContattoId = table.Column<int>(type: "INTEGER", nullable: false),
                    Azienda = table.Column<string>(type: "TEXT", nullable: false),
                    AziendaLinkedInUrl = table.Column<string>(type: "TEXT", nullable: true),
                    Ruolo = table.Column<string>(type: "TEXT", nullable: true),
                    Inizio = table.Column<string>(type: "TEXT", nullable: true),
                    Fine = table.Column<string>(type: "TEXT", nullable: true),
                    Attuale = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EsperienzeLinkedIn", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EsperienzeLinkedIn_Contatti_ContattoId",
                        column: x => x.ContattoId,
                        principalTable: "Contatti",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetRoleClaims_RoleId",
                table: "AspNetRoleClaims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "AspNetRoles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserClaims_UserId",
                table: "AspNetUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserLogins_UserId",
                table: "AspNetUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserRoles_RoleId",
                table: "AspNetUserRoles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_CrmKey",
                table: "Aziende",
                column: "CrmKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_PartitaIva",
                table: "Aziende",
                column: "PartitaIva",
                unique: true,
                filter: "PartitaIva IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_QualificaId",
                table: "Aziende",
                column: "QualificaId");

            migrationBuilder.CreateIndex(
                name: "IX_Aziende_RagioneSociale",
                table: "Aziende",
                column: "RagioneSociale");

            migrationBuilder.CreateIndex(
                name: "IX_CampiCustom_Entita_Chiave",
                table: "CampiCustom",
                columns: new[] { "Entita", "Chiave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiaviEsterne_AziendaId",
                table: "ChiaviEsterne",
                column: "AziendaId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiaviEsterne_TipoId_Valore",
                table: "ChiaviEsterne",
                columns: new[] { "TipoId", "Valore" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contatti_CrmKey",
                table: "Contatti",
                column: "CrmKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contatti_Email",
                table: "Contatti",
                column: "Email",
                unique: true,
                filter: "Email IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Contatti_Principale",
                table: "Contatti",
                column: "AziendaId",
                unique: true,
                filter: "Principale = 1");

            migrationBuilder.CreateIndex(
                name: "IX_EsperienzeLinkedIn_ContattoId",
                table: "EsperienzeLinkedIn",
                column: "ContattoId");

            migrationBuilder.CreateIndex(
                name: "IX_JobItems_JobId",
                table: "JobItems",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_JobItems_Stato_ProssimoTentativo",
                table: "JobItems",
                columns: new[] { "Stato", "ProssimoTentativo" });

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_Stato",
                table: "Jobs",
                column: "Stato");

            migrationBuilder.CreateIndex(
                name: "IX_Proposte_Entita_EntitaId_Campo",
                table: "Proposte",
                columns: new[] { "Entita", "EntitaId", "Campo" });

            migrationBuilder.CreateIndex(
                name: "IX_Proposte_Stato_Tipo",
                table: "Proposte",
                columns: new[] { "Stato", "Tipo" });

            migrationBuilder.CreateIndex(
                name: "IX_Qualifiche_Nome",
                table: "Qualifiche",
                column: "Nome",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RigheImport_LottoImportId",
                table: "RigheImport",
                column: "LottoImportId");

            migrationBuilder.CreateIndex(
                name: "IX_StoricoModifiche_AziendaId_Data",
                table: "StoricoModifiche",
                columns: new[] { "AziendaId", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_StoricoModifiche_Entita_EntitaId_Data",
                table: "StoricoModifiche",
                columns: new[] { "Entita", "EntitaId", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_StoricoModifiche_UtenteId_Data",
                table: "StoricoModifiche",
                columns: new[] { "UtenteId", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_TipiChiaveEsterna_Codice",
                table: "TipiChiaveEsterna",
                column: "Codice",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Viste_OwnerId",
                table: "Viste",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AspNetRoleClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserLogins");

            migrationBuilder.DropTable(
                name: "AspNetUserRoles");

            migrationBuilder.DropTable(
                name: "AspNetUserTokens");

            migrationBuilder.DropTable(
                name: "CampiCustom");

            migrationBuilder.DropTable(
                name: "ChiaviEsterne");

            migrationBuilder.DropTable(
                name: "Contatori");

            migrationBuilder.DropTable(
                name: "EsperienzeLinkedIn");

            migrationBuilder.DropTable(
                name: "Impostazioni");

            migrationBuilder.DropTable(
                name: "JobItems");

            migrationBuilder.DropTable(
                name: "ModelliMapping");

            migrationBuilder.DropTable(
                name: "Pianificazioni");

            migrationBuilder.DropTable(
                name: "Proposte");

            migrationBuilder.DropTable(
                name: "RigheImport");

            migrationBuilder.DropTable(
                name: "StoricoModifiche");

            migrationBuilder.DropTable(
                name: "Viste");

            migrationBuilder.DropTable(
                name: "AspNetRoles");

            migrationBuilder.DropTable(
                name: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "TipiChiaveEsterna");

            migrationBuilder.DropTable(
                name: "Contatti");

            migrationBuilder.DropTable(
                name: "Jobs");

            migrationBuilder.DropTable(
                name: "LottiImport");

            migrationBuilder.DropTable(
                name: "Aziende");

            migrationBuilder.DropTable(
                name: "Qualifiche");
        }
    }
}
