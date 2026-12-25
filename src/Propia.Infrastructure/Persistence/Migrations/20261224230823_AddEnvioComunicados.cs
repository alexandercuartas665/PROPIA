using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEnvioComunicados : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "archivo_bytes",
                table: "paty_adjuntos",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "archivo_key",
                table: "paty_adjuntos",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "archivo_mime",
                table: "paty_adjuntos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "correo",
                table: "comunicado_destinatarios",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "error_envio",
                table: "comunicado_destinatarios",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "intentos",
                table: "comunicado_destinatarios",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "whatsapp",
                table: "comunicado_destinatarios",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "archivo_bytes",
                table: "paty_adjuntos");

            migrationBuilder.DropColumn(
                name: "archivo_key",
                table: "paty_adjuntos");

            migrationBuilder.DropColumn(
                name: "archivo_mime",
                table: "paty_adjuntos");

            migrationBuilder.DropColumn(
                name: "correo",
                table: "comunicado_destinatarios");

            migrationBuilder.DropColumn(
                name: "error_envio",
                table: "comunicado_destinatarios");

            migrationBuilder.DropColumn(
                name: "intentos",
                table: "comunicado_destinatarios");

            migrationBuilder.DropColumn(
                name: "whatsapp",
                table: "comunicado_destinatarios");
        }
    }
}
