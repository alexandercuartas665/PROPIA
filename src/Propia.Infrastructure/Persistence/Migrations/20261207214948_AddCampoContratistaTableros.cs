using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Plan del cliente 2026-11-16, ola 2a (Alex 2026-12-07): campo "Contratista" (tipo Directorio = 17) en TODOS los
    /// tableros que ya existen, al final de sus campos. Solo datos (sin cambio de modelo). Los tableros nuevos lo
    /// reciben al crearse (TareasService.SembrarCampoContratistaAsync). Idempotente: salta los tableros que ya tienen
    /// un campo con esa etiqueta. tablero_campos tiene FORCE ROW LEVEL SECURITY: se suspende solo durante el INSERT.
    /// </summary>
    public partial class AddCampoContratistaTableros : Migration
    {
        private const string Descripcion = "Proveedor o contratista que ejecuta el trabajo. Mantenimiento lo llena con el proveedor.";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE tablero_campos NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($@"
INSERT INTO tablero_campos (id, tenant_id, tablero_id, label, orden, tipo, columna, descripcion,
                            mostrar_en_filtro, permite_varios, requerido, activo, created_at)
SELECT gen_random_uuid(), t.tenant_id, t.id, 'Contratista',
       COALESCE((SELECT MAX(c.orden) FROM tablero_campos c WHERE c.tablero_id = t.id), 0) + 1,
       17, 1, '{Descripcion}', false, false, false, true, now()
FROM tableros t
WHERE NOT EXISTS (SELECT 1 FROM tablero_campos c WHERE c.tablero_id = t.id AND c.label = 'Contratista');");
            migrationBuilder.Sql("ALTER TABLE tablero_campos FORCE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE tablero_campos NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE tarea_campo_valores NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($@"
DELETE FROM tarea_campo_valores v USING tablero_campos c
WHERE v.tablero_campo_id = c.id AND c.label = 'Contratista' AND c.tipo = 17 AND c.descripcion = '{Descripcion}';
DELETE FROM tablero_campos WHERE label = 'Contratista' AND tipo = 17 AND descripcion = '{Descripcion}';");
            migrationBuilder.Sql("ALTER TABLE tarea_campo_valores FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE tablero_campos FORCE ROW LEVEL SECURITY;");
        }
    }
}
