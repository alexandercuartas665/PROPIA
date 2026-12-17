using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFirmas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "firma_configuracion",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    permite_simple = table.Column<bool>(type: "boolean", nullable: false),
                    permite_otp = table.Column<bool>(type: "boolean", nullable: false),
                    recordatorios_automaticos = table.Column<bool>(type: "boolean", nullable: false),
                    dias_recordatorio = table.Column<int>(type: "integer", nullable: false),
                    dias_vencimiento = table.Column<int>(type: "integer", nullable: false),
                    modalidad_por_defecto = table.Column<int>(type: "integer", nullable: false),
                    metodo_por_defecto = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_firma_configuracion", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "solicitudes_firma",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tipo_documento = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    estado = table.Column<int>(type: "integer", nullable: false),
                    modalidad = table.Column<int>(type: "integer", nullable: false),
                    metodo = table.Column<int>(type: "integer", nullable: false),
                    creado_por_persona_id = table.Column<Guid>(type: "uuid", nullable: true),
                    creado_por_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    enviado_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    vence_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    mensaje = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    documento_nombre = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    documento_key = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    documento_bytes = table.Column<long>(type: "bigint", nullable: false),
                    documento_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    firmado_key = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    firmado_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    sellado_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelado_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_cancelacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    relacionado_modulo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    relacionado_id = table.Column<Guid>(type: "uuid", nullable: true),
                    relacionado_etiqueta = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    documento_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitudes_firma", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "eventos_firma",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    solicitud_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<int>(type: "integer", nullable: false),
                    quien = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    detalle = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ip = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    secuencia = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eventos_firma", x => x.id);
                    table.ForeignKey(
                        name: "FK_eventos_firma_solicitudes_firma_solicitud_id",
                        column: x => x.solicitud_id,
                        principalTable: "solicitudes_firma",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "firmantes_solicitud",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    solicitud_id = table.Column<Guid>(type: "uuid", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    persona_id = table.Column<Guid>(type: "uuid", nullable: true),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    externo = table.Column<bool>(type: "boolean", nullable: false),
                    rol = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    metodo = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<int>(type: "integer", nullable: false),
                    visto_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    firmado_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ip = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    user_agent = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    firma_modo = table.Column<int>(type: "integer", nullable: true),
                    firma_key = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    firma_texto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    otp_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    otp_expira = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    otp_intentos = table.Column<int>(type: "integer", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    token_expira = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultimo_aviso_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_firmantes_solicitud", x => x.id);
                    table.ForeignKey(
                        name: "FK_firmantes_solicitud_solicitudes_firma_solicitud_id",
                        column: x => x.solicitud_id,
                        principalTable: "solicitudes_firma",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_eventos_firma_solicitud_id_secuencia",
                table: "eventos_firma",
                columns: new[] { "solicitud_id", "secuencia" });

            migrationBuilder.CreateIndex(
                name: "IX_firma_configuracion_tenant_id",
                table: "firma_configuracion",
                column: "tenant_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_firmantes_solicitud_solicitud_id_orden",
                table: "firmantes_solicitud",
                columns: new[] { "solicitud_id", "orden" });

            migrationBuilder.CreateIndex(
                name: "IX_firmantes_solicitud_tenant_id_persona_id",
                table: "firmantes_solicitud",
                columns: new[] { "tenant_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_firmantes_solicitud_token_hash",
                table: "firmantes_solicitud",
                column: "token_hash",
                filter: "token_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_solicitudes_firma_tenant_id_codigo",
                table: "solicitudes_firma",
                columns: new[] { "tenant_id", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_solicitudes_firma_tenant_id_estado",
                table: "solicitudes_firma",
                columns: new[] { "tenant_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_solicitudes_firma_tenant_id_relacionado_modulo_relacionado_~",
                table: "solicitudes_firma",
                columns: new[] { "tenant_id", "relacionado_modulo", "relacionado_id" });

            // RLS: las 4 tablas son TenantEntity. FORCE para que tambien el owner respete la policy;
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

            // Permisos del modulo nuevo FIRMAS (roles globales). Administrador: las mismas acciones que tiene en
            // DOCUMENTOS (todas). Equipo interno (categorias Administrativo y Personal operativo): Ver y Exportar
            // (Exportar = Ver, regla de la matriz de roles). Firmar no depende del permiso: depende de ser firmante.
            // Idempotente.
            migrationBuilder.Sql(@"
INSERT INTO rol_permisos (id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
SELECT gen_random_uuid(), rp.rol_id, 'FIRMAS', rp.accion, rp.habilitado, rp.nivel_dato, now()
FROM rol_permisos rp
JOIN roles_copropiedad r ON r.id = rp.rol_id
WHERE r.tenant_id IS NULL AND r.nombre = 'Administrador' AND rp.modulo_codigo = 'DOCUMENTOS'
  AND NOT EXISTS (SELECT 1 FROM rol_permisos x WHERE x.rol_id = rp.rol_id AND x.modulo_codigo = 'FIRMAS' AND x.accion = rp.accion);");
            migrationBuilder.Sql(@"
INSERT INTO rol_permisos (id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
SELECT gen_random_uuid(), r.id, 'FIRMAS', a.accion, true, 2, now()
FROM roles_copropiedad r
CROSS JOIN (VALUES (1), (6)) AS a(accion)
WHERE r.tenant_id IS NULL AND r.nombre <> 'Administrador' AND r.categoria IN (1, 2)
  AND NOT EXISTS (SELECT 1 FROM rol_permisos x WHERE x.rol_id = r.id AND x.modulo_codigo = 'FIRMAS' AND x.accion = a.accion);");

            // Menu: "Firmas" (com-firmas) va debajo de Documentos. Si el Super Admin movio Documentos a otra
            // seccion, Firmas se ubica en esa misma seccion justo despues. Si no, no hace falta override.
            migrationBuilder.Sql(@"
INSERT INTO menu_overrides (id, node_key, parent_key, sort_order, created_at, is_custom, hidden)
SELECT gen_random_uuid(), 'com-firmas', s.parent_key, s.sort_order + 1, now(), false, false
FROM menu_overrides s
WHERE s.node_key = 'com-documentos' AND s.parent_key IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM menu_overrides x WHERE x.node_key = 'com-firmas');");
        }

        private static readonly string[] TablasRls = { "solicitudes_firma", "firmantes_solicitud", "eventos_firma", "firma_configuracion" };

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM menu_overrides WHERE node_key = 'com-firmas';");
            migrationBuilder.Sql("DELETE FROM rol_permisos WHERE modulo_codigo = 'FIRMAS';");
            migrationBuilder.Sql("DELETE FROM rol_permisos_tenant WHERE modulo_codigo = 'FIRMAS';");

            migrationBuilder.DropTable(
                name: "eventos_firma");

            migrationBuilder.DropTable(
                name: "firma_configuracion");

            migrationBuilder.DropTable(
                name: "firmantes_solicitud");

            migrationBuilder.DropTable(
                name: "solicitudes_firma");
        }
    }
}
