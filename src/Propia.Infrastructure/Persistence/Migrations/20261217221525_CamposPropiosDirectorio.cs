using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// T21 (manual Terceros): catalogo PROPIO de campos del Directorio de terceros, con el valor colgado de la
    /// persona o la empresa en la copropiedad (con o sin unidad). Hasta hoy el Directorio reusaba el catalogo
    /// de Residentes (persona_campos_*) y leia el valor del vinculo unidad-persona activo principal; por eso un
    /// proveedor sin unidad no podia llenarlos. Se copian las definiciones (MISMO id, para que la config de
    /// columnas "cd:{id}" y las formulas sigan apuntando bien) y el valor que el Directorio mostraba (el del
    /// vinculo activo mas antiguo). Residentes conserva su catalogo intacto.
    /// </summary>
    public partial class CamposPropiosDirectorio : Migration
    {
        private static readonly string[] TablasNuevas = { "directorio_campos_definiciones", "directorio_campos_valores" };
        private static readonly string[] TablasOrigen = { "persona_campos_definiciones", "persona_campos_valores", "unidad_personas" };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "directorio_campos_definiciones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    tipo = table.Column<int>(type: "integer", nullable: false),
                    opciones = table.Column<string>(type: "text", nullable: true),
                    descripcion = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_directorio_campos_definiciones", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "directorio_campos_valores",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    definicion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entidad_tipo = table.Column<int>(type: "integer", nullable: false),
                    entidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                    valor = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_directorio_campos_valores", x => x.id);
                    table.ForeignKey(
                        name: "FK_directorio_campos_valores_directorio_campos_definiciones_de~",
                        column: x => x.definicion_id,
                        principalTable: "directorio_campos_definiciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_directorio_campos_definiciones_tenant_id",
                table: "directorio_campos_definiciones",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "IX_directorio_campos_definiciones_tenant_id_label",
                table: "directorio_campos_definiciones",
                columns: new[] { "tenant_id", "label" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_directorio_campos_valores_definicion_id_entidad_id",
                table: "directorio_campos_valores",
                columns: new[] { "definicion_id", "entidad_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_directorio_campos_valores_tenant_id",
                table: "directorio_campos_valores",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "IX_directorio_campos_valores_tenant_id_entidad_id",
                table: "directorio_campos_valores",
                columns: new[] { "tenant_id", "entidad_id" });

            // Copia de lo que hoy se ve en el Directorio. Las tablas de origen tienen FORCE ROW LEVEL SECURITY:
            // se suspende solo durante la lectura (sin app.tenant_id la policy devolveria 0 filas).
            foreach (var t in TablasOrigen) migrationBuilder.Sql($"ALTER TABLE {t} NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
INSERT INTO directorio_campos_definiciones (id, tenant_id, label, orden, tipo, opciones, descripcion, created_at)
SELECT d.id, d.tenant_id, d.label, d.orden, d.tipo, d.opciones, d.descripcion, now()
FROM persona_campos_definiciones d;");
            migrationBuilder.Sql(@"
INSERT INTO directorio_campos_valores (id, tenant_id, definicion_id, entidad_tipo, entidad_id, valor, created_at)
SELECT gen_random_uuid(), r.tenant_id, v.definicion_id, r.entidad_tipo, r.entidad_id, v.valor, now()
FROM (
    SELECT DISTINCT ON (up.tenant_id, COALESCE(up.persona_id, up.empresa_id))
           up.id, up.tenant_id, up.entidad_tipo, COALESCE(up.persona_id, up.empresa_id) AS entidad_id
    FROM unidad_personas up
    WHERE (up.entidad_tipo = 1 AND up.persona_id IS NOT NULL) OR (up.entidad_tipo = 2 AND up.empresa_id IS NOT NULL)
    ORDER BY up.tenant_id, COALESCE(up.persona_id, up.empresa_id), up.activo DESC, up.created_at ASC
) r
JOIN persona_campos_valores v ON v.unidad_persona_id = r.id AND v.tenant_id = r.tenant_id
WHERE v.valor IS NOT NULL AND v.valor <> '';");
            foreach (var t in TablasOrigen) migrationBuilder.Sql($"ALTER TABLE {t} FORCE ROW LEVEL SECURITY;");

            // RLS de las tablas nuevas (TenantEntity): FORCE + policy; propia_app solo ve su copropiedad.
            foreach (var tabla in TablasNuevas)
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
                name: "directorio_campos_valores");

            migrationBuilder.DropTable(
                name: "directorio_campos_definiciones");
        }
    }
}
