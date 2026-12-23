using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPatyModuloYDatosAdjunto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "modulo",
                table: "paty_conversaciones",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "datos_json",
                table: "paty_adjuntos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "filas",
                table: "paty_adjuntos",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_paty_conversaciones_tenant_id_usuario_id_modulo_actividad_at",
                table: "paty_conversaciones",
                columns: new[] { "tenant_id", "usuario_id", "modulo", "actividad_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_paty_conversaciones_tenant_id_usuario_id_modulo_actividad_at",
                table: "paty_conversaciones");

            migrationBuilder.DropColumn(
                name: "modulo",
                table: "paty_conversaciones");

            migrationBuilder.DropColumn(
                name: "datos_json",
                table: "paty_adjuntos");

            migrationBuilder.DropColumn(
                name: "filas",
                table: "paty_adjuntos");
        }
    }
}
