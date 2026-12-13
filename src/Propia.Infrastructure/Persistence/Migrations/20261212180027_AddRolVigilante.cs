using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRolVigilante : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Ola B de la auditoria (2026-12-12, decision de Alex): rol del sistema "Vigilante" para el turno de porteria.
            // Antes ningun rol base traia Porteria: el vigilante llenaba "Registrar ingreso" y al guardar recibia 403.
            // Porteria: Ver, Crear, Editar y Aprobar (cerrar turno pide Aprobar); sin Eliminar. Inicio: Ver. Tareas: Ver
            // solo lo propio. Tildes con U&'..' (codigo ASCII). Categoria 2 = Personal Operativo. Id fijo de la serie base (a0..08, libre).
            migrationBuilder.Sql(@"
                INSERT INTO roles_copropiedad (id, tenant_id, nombre, descripcion, tipo, es_eliminable, activo, created_at, solo_directorio, categoria)
                VALUES ('a0000000-0000-0000-0000-000000000008', NULL, 'Vigilante',
                        U&'Turno de porter\00EDa: registra visitantes, veh\00EDculos, paquetes y novedades, y abre y cierra su turno.',
                        2, false, true, now(), false, 2)
                ON CONFLICT (id) DO NOTHING;

                INSERT INTO rol_permisos (id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
                SELECT gen_random_uuid(), 'a0000000-0000-0000-0000-000000000008', m, a, true, n, now()
                FROM (VALUES ('PORTERIA', 1, 2), ('PORTERIA', 2, 2), ('PORTERIA', 3, 2), ('PORTERIA', 5, 2),
                             ('DASHBOARD', 1, 1), ('TAREAS', 1, 1)) AS v(m, a, n)
                ON CONFLICT (rol_id, modulo_codigo, accion) DO NOTHING;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Solo si nadie tiene el rol (si no, la reversion se detiene en vez de dejar usuarios sin rol).
            migrationBuilder.Sql(@"
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM usuarios_tenant WHERE rol_id = 'a0000000-0000-0000-0000-000000000008') THEN
                        RAISE EXCEPTION 'Hay usuarios con el rol Vigilante: reasignarlos antes de revertir.';
                    END IF;
                END $$;
                DELETE FROM rol_permisos_tenant WHERE rol_id = 'a0000000-0000-0000-0000-000000000008';
                DELETE FROM rol_permisos WHERE rol_id = 'a0000000-0000-0000-0000-000000000008';
                DELETE FROM roles_copropiedad WHERE id = 'a0000000-0000-0000-0000-000000000008';
            ");
        }
    }
}
