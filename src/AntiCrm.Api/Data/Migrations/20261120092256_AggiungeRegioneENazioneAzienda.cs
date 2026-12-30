using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AggiungeRegioneENazioneAzienda : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Nazione",
                table: "Aziende",
                type: "TEXT",
                maxLength: 120,
                nullable: false,
                defaultValue: "Italia");

            migrationBuilder.AddColumn<string>(
                name: "Regione",
                table: "Aziende",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE Aziende
                SET Regione = CASE
                    WHEN Provincia IN ('CH','AQ','PE','TE') THEN 'Abruzzo'
                    WHEN Provincia IN ('MT','PZ') THEN 'Basilicata'
                    WHEN Provincia IN ('CS','CZ','KR','RC','VV') THEN 'Calabria'
                    WHEN Provincia IN ('AV','BN','CE','NA','SA') THEN 'Campania'
                    WHEN Provincia IN ('BO','FC','FE','MO','PR','PC','RA','RE','RN') THEN 'Emilia-Romagna'
                    WHEN Provincia IN ('GO','PN','TS','UD') THEN 'Friuli-Venezia Giulia'
                    WHEN Provincia IN ('FR','LT','RI','RM','VT') THEN 'Lazio'
                    WHEN Provincia IN ('GE','IM','SP','SV') THEN 'Liguria'
                    WHEN Provincia IN ('BG','BS','CO','CR','LC','LO','MN','MI','MB','PV','SO','VA') THEN 'Lombardia'
                    WHEN Provincia IN ('AN','AP','FM','MC','PU') THEN 'Marche'
                    WHEN Provincia IN ('CB','IS') THEN 'Molise'
                    WHEN Provincia IN ('AL','AT','BI','CN','NO','TO','VB','VC') THEN 'Piemonte'
                    WHEN Provincia IN ('BA','BT','BR','FG','LE','TA') THEN 'Puglia'
                    WHEN Provincia IN ('CA','NU','OR','SS','SU') THEN 'Sardegna'
                    WHEN Provincia IN ('AG','CL','CT','EN','ME','PA','RG','SR','TP') THEN 'Sicilia'
                    WHEN Provincia IN ('AR','FI','GR','LI','LU','MS','PI','PT','PO','SI') THEN 'Toscana'
                    WHEN Provincia IN ('BZ','TN') THEN 'Trentino-Alto Adige'
                    WHEN Provincia IN ('PG','TR') THEN 'Umbria'
                    WHEN Provincia = 'AO' THEN 'Valle d''Aosta'
                    WHEN Provincia IN ('BL','PD','RO','TV','VE','VR','VI') THEN 'Veneto'
                    ELSE NULL
                END
                WHERE Provincia IS NOT NULL
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Nazione",
                table: "Aziende");

            migrationBuilder.DropColumn(
                name: "Regione",
                table: "Aziende");
        }
    }
}
