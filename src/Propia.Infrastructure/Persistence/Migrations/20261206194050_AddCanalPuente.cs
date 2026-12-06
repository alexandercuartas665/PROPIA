using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCanalPuente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "entidad_tipo",
                table: "canal_miembros",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "telefono",
                table: "canal_miembros",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ultimo_entrante_at",
                table: "canal_miembros",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "autor_miembro_id",
                table: "canal_mensajes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "envio_error",
                table: "canal_mensajes",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "envio_intentos",
                table: "canal_mensajes",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "estado_envio",
                table: "canal_mensajes",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "external_id",
                table: "canal_mensajes",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "visible_externos",
                table: "canal_mensajes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_canal_miembros_tenant_id_telefono",
                table: "canal_miembros",
                columns: new[] { "tenant_id", "telefono" },
                filter: "telefono IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_canal_mensajes_tenant_id_estado_envio",
                table: "canal_mensajes",
                columns: new[] { "tenant_id", "estado_envio" },
                filter: "estado_envio = 'pendiente'");

            migrationBuilder.CreateIndex(
                name: "IX_canal_mensajes_tenant_id_external_id",
                table: "canal_mensajes",
                columns: new[] { "tenant_id", "external_id" },
                unique: true,
                filter: "external_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_canal_miembros_tenant_id_telefono",
                table: "canal_miembros");

            migrationBuilder.DropIndex(
                name: "IX_canal_mensajes_tenant_id_estado_envio",
                table: "canal_mensajes");

            migrationBuilder.DropIndex(
                name: "IX_canal_mensajes_tenant_id_external_id",
                table: "canal_mensajes");

            migrationBuilder.DropColumn(
                name: "entidad_tipo",
                table: "canal_miembros");

            migrationBuilder.DropColumn(
                name: "telefono",
                table: "canal_miembros");

            migrationBuilder.DropColumn(
                name: "ultimo_entrante_at",
                table: "canal_miembros");

            migrationBuilder.DropColumn(
                name: "autor_miembro_id",
                table: "canal_mensajes");

            migrationBuilder.DropColumn(
                name: "envio_error",
                table: "canal_mensajes");

            migrationBuilder.DropColumn(
                name: "envio_intentos",
                table: "canal_mensajes");

            migrationBuilder.DropColumn(
                name: "estado_envio",
                table: "canal_mensajes");

            migrationBuilder.DropColumn(
                name: "external_id",
                table: "canal_mensajes");

            migrationBuilder.DropColumn(
                name: "visible_externos",
                table: "canal_mensajes");
        }
    }
}
