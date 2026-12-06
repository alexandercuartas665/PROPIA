using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCanales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "canales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    nombre = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    tipo = table.Column<int>(type: "integer", nullable: false),
                    icono = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    fuentes = table.Column<string>(type: "jsonb", nullable: true),
                    puente = table.Column<int>(type: "integer", nullable: false),
                    archivado = table.Column<bool>(type: "boolean", nullable: false),
                    ultimo_mensaje_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_canales", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "canal_mensajes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    canal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hilo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    tipo = table.Column<int>(type: "integer", nullable: false),
                    autor_persona_id = table.Column<Guid>(type: "uuid", nullable: true),
                    autor_usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                    autor_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    autor_clase = table.Column<int>(type: "integer", nullable: true),
                    via = table.Column<int>(type: "integer", nullable: false),
                    texto = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    icono = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_canal_mensajes", x => x.id);
                    table.ForeignKey(
                        name: "FK_canal_mensajes_canales_canal_id",
                        column: x => x.canal_id,
                        principalTable: "canales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "canal_miembros",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    canal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clase = table.Column<int>(type: "integer", nullable: false),
                    persona_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tercero_id = table.Column<Guid>(type: "uuid", nullable: true),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    rol = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    via = table.Column<int>(type: "integer", nullable: false),
                    registro_scope = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ultima_lectura_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_canal_miembros", x => x.id);
                    table.ForeignKey(
                        name: "FK_canal_miembros_canales_canal_id",
                        column: x => x.canal_id,
                        principalTable: "canales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_canal_mensajes_canal_id",
                table: "canal_mensajes",
                column: "canal_id");

            migrationBuilder.CreateIndex(
                name: "IX_canal_mensajes_tenant_id_canal_id_hilo_created_at",
                table: "canal_mensajes",
                columns: new[] { "tenant_id", "canal_id", "hilo", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_canal_miembros_canal_id_persona_id",
                table: "canal_miembros",
                columns: new[] { "canal_id", "persona_id" },
                unique: true,
                filter: "persona_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_canal_miembros_tenant_id_persona_id",
                table: "canal_miembros",
                columns: new[] { "tenant_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_canales_tenant_id_archivado_ultimo_mensaje_at",
                table: "canales",
                columns: new[] { "tenant_id", "archivado", "ultimo_mensaje_at" });

            // RLS: las 3 tablas son TenantEntity. FORCE para que tambien el owner respete la policy;
            // propia_app (runtime) solo ve las filas de la copropiedad fijada en app.tenant_id.
            foreach (var tabla in TablasRls)
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"ALTER TABLE {tabla} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY tenant_isolation ON {tabla}
    USING (tenant_id = current_tenant_id())
    WITH CHECK (tenant_id = current_tenant_id());");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO propia_app;");
            }

            // Permisos del modulo nuevo CANALES (roles globales). Administrador: las mismas acciones que tiene en
            // DOCUMENTOS (todas). Equipo interno (categorias Administrativo y Personal operativo): Ver, para que
            // el menu les muestre Canales; leer/escribir en un canal depende ademas de ser miembro. Residentes y
            // terceros no: entran como externos por el puente (Fase 4). Idempotente.
            migrationBuilder.Sql(@"
INSERT INTO rol_permisos (id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
SELECT gen_random_uuid(), rp.rol_id, 'CANALES', rp.accion, rp.habilitado, rp.nivel_dato, now()
FROM rol_permisos rp
JOIN roles_copropiedad r ON r.id = rp.rol_id
WHERE r.tenant_id IS NULL AND r.nombre = 'Administrador' AND rp.modulo_codigo = 'DOCUMENTOS'
  AND NOT EXISTS (SELECT 1 FROM rol_permisos x WHERE x.rol_id = rp.rol_id AND x.modulo_codigo = 'CANALES' AND x.accion = rp.accion);");
            migrationBuilder.Sql(@"
INSERT INTO rol_permisos (id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
SELECT gen_random_uuid(), r.id, 'CANALES', 1, true, 2, now()
FROM roles_copropiedad r
WHERE r.tenant_id IS NULL AND r.nombre <> 'Administrador' AND r.categoria IN (1, 2)
  AND NOT EXISTS (SELECT 1 FROM rol_permisos x WHERE x.rol_id = r.id AND x.modulo_codigo = 'CANALES' AND x.accion = 1);");

            // Menu: "Canales" (ini-canales) va debajo de Dashboard en Inicio. Si el Super Admin movio Dashboard a
            // otra seccion, Canales se ubica en esa misma seccion justo despues. Si no, no hace falta override.
            migrationBuilder.Sql(@"
INSERT INTO menu_overrides (id, node_key, parent_key, sort_order, created_at, is_custom, hidden)
SELECT gen_random_uuid(), 'ini-canales', s.parent_key, s.sort_order + 1, now(), false, false
FROM menu_overrides s
WHERE s.node_key = 'mi-dashboard' AND s.parent_key IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM menu_overrides x WHERE x.node_key = 'ini-canales');");
        }

        private static readonly string[] TablasRls = { "canales", "canal_miembros", "canal_mensajes" };

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM menu_overrides WHERE node_key = 'ini-canales';");
            migrationBuilder.Sql("DELETE FROM rol_permisos WHERE modulo_codigo = 'CANALES';");
            migrationBuilder.Sql("DELETE FROM rol_permisos_tenant WHERE modulo_codigo = 'CANALES';");

            migrationBuilder.DropTable(
                name: "canal_mensajes");

            migrationBuilder.DropTable(
                name: "canal_miembros");

            migrationBuilder.DropTable(
                name: "canales");
        }
    }
}
