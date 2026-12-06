using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCanalAncla : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ancla_modulo",
                table: "canales",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ancla_registro_id",
                table: "canales",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_canales_tenant_id_ancla_modulo_ancla_registro_id",
                table: "canales",
                columns: new[] { "tenant_id", "ancla_modulo", "ancla_registro_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_canales_tenant_id_ancla_modulo_ancla_registro_id",
                table: "canales");

            migrationBuilder.DropColumn(
                name: "ancla_modulo",
                table: "canales");

            migrationBuilder.DropColumn(
                name: "ancla_registro_id",
                table: "canales");
        }
    }
}
