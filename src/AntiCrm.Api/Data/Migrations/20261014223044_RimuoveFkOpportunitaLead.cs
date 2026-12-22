using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AntiCrm.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RimuoveFkOpportunitaLead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Lead_Opportunita_OpportunitaId",
                table: "Lead");

            migrationBuilder.DropIndex(
                name: "IX_Lead_OpportunitaId",
                table: "Lead");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Lead_OpportunitaId",
                table: "Lead",
                column: "OpportunitaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Lead_Opportunita_OpportunitaId",
                table: "Lead",
                column: "OpportunitaId",
                principalTable: "Opportunita",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
