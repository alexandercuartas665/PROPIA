using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SegurosPermisoPropio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Seguros Ola C (2026-12-09): el modulo pasa a tener permiso propio SEGUROS. Antes sus escrituras pedian
            // el rol Administrador; el rol base Administrador (global) recibe todas las acciones (las mismas que tiene
            // en SINIESTROS). Los demas roles quedan sin permisos de Seguros, como estaban (solo datos, sin DDL).
            migrationBuilder.Sql(@"
INSERT INTO rol_permisos (id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
SELECT gen_random_uuid(), rp.rol_id, 'SEGUROS', rp.accion, rp.habilitado, rp.nivel_dato, now()
FROM rol_permisos rp
JOIN roles_copropiedad r ON r.id = rp.rol_id
WHERE r.tenant_id IS NULL AND r.nombre = 'Administrador' AND rp.modulo_codigo = 'SINIESTROS'
  AND NOT EXISTS (SELECT 1 FROM rol_permisos x WHERE x.rol_id = rp.rol_id AND x.modulo_codigo = 'SEGUROS' AND x.accion = rp.accion);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permisos WHERE modulo_codigo = 'SEGUROS';");
            migrationBuilder.Sql("DELETE FROM rol_permisos_tenant WHERE modulo_codigo = 'SEGUROS';");
        }
    }
}
