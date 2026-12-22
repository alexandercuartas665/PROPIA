using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Paty Studio (/paty): conversaciones guardadas con la asistente, privadas de cada usuario. Dos tablas nuevas con
    /// RLS (FORCE + policy); no toca tablas existentes.
    /// </summary>
    public partial class AddPatyConversaciones : Migration
    {
        private static readonly string[] Tablas = { "paty_conversaciones", "paty_mensajes" };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "paty_conversaciones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    titulo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    fijada = table.Column<bool>(type: "boolean", nullable: false),
                    actividad_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    eliminada_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paty_conversaciones", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "paty_mensajes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    rol = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    contenido = table.Column<string>(type: "text", nullable: false),
                    herramientas_json = table.Column<string>(type: "text", nullable: true),
                    propuesta_json = table.Column<string>(type: "text", nullable: true),
                    duracion_ms = table.Column<int>(type: "integer", nullable: true),
                    es_error = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paty_mensajes", x => x.id);
                    table.ForeignKey(
                        name: "FK_paty_mensajes_paty_conversaciones_conversacion_id",
                        column: x => x.conversacion_id,
                        principalTable: "paty_conversaciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_paty_conversaciones_tenant_id_usuario_id_actividad_at",
                table: "paty_conversaciones",
                columns: new[] { "tenant_id", "usuario_id", "actividad_at" });

            migrationBuilder.CreateIndex(
                name: "IX_paty_mensajes_conversacion_id_orden",
                table: "paty_mensajes",
                columns: new[] { "conversacion_id", "orden" });

            foreach (var tabla in Tablas)
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"ALTER TABLE {tabla} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY tenant_isolation ON {tabla}
    USING (tenant_id = current_tenant_id())
    WITH CHECK (tenant_id = current_tenant_id());");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO propia_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "paty_mensajes");

            migrationBuilder.DropTable(
                name: "paty_conversaciones");
        }
    }
}
