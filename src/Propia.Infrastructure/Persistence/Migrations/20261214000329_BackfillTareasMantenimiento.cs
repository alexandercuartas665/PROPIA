using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hallazgos Media del manual de Mantenimiento (Alex 2026-12-13, "Preparar migracion de datos"): alinea las
    /// tareas que se crearon ANTES del arreglo con lo que el codigo hace hoy. Solo datos (sin cambio de modelo),
    /// idempotente (cada paso salta lo que ya esta bien):
    ///  1. Tareas del job de programaciones de equipo/zona: Origen ModuloExterno, modulo MANTENIMIENTO (entidad =
    ///     la programacion) y OrigenEntidadId = el activo. Antes nacian "Manual" (ProgramacionTareasJob).
    ///  2. Tareas ligadas a una intervencion sin modulo: MANTENIMIENTO (entidad = la intervencion).
    ///  3. Tareas ligadas a una intervencion sin activo: OrigenTipo/OrigenEntidadId/OrigenReferencia del activo.
    ///  4. Tareas abiertas de intervenciones ya Completadas/Canceladas: se cierran como lo hace
    ///     MantenimientoService.CerrarTareaVinculadaAsync (estado Completada + motivo CierreCorrecto, o Cancelada +
    ///     motivo Perdida) y se deja la entrada en su historial. Si el tablero no tiene la columna o la copropiedad
    ///     no tiene motivos de Tareas, la tarea se deja como esta (igual que el codigo).
    /// Las tablas tienen FORCE ROW LEVEL SECURITY: se suspende solo durante los UPDATE/INSERT.
    /// Down no deshace: los datos viejos estaban mal y el historial es append-only.
    /// </summary>
    public partial class BackfillTareasMantenimiento : Migration
    {
        private static readonly string[] Tablas =
        {
            "tareas", "tarea_historial", "tarea_estados", "motivos_cierre", "programacion_tareas",
            "mantenimiento_intervenciones", "equipos_activos", "zonas_comunes",
        };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var t in Tablas) migrationBuilder.Sql($"ALTER TABLE {t} NO FORCE ROW LEVEL SECURITY;");

            // 1. Tareas del job de programaciones (equipo/zona).
            migrationBuilder.Sql(@"
UPDATE tareas t
SET origen = 3, modulo_origen_codigo = 'MANTENIMIENTO', modulo_origen_entidad_id = p.id,
    origen_entidad_id = COALESCE(t.origen_entidad_id, p.entidad_origen_id), updated_at = now()
FROM programacion_tareas p
WHERE p.id = t.programacion_tarea_id AND p.tenant_id = t.tenant_id
  AND p.modulo_origen_codigo IN ('equipo', 'zona') AND t.modulo_origen_codigo IS NULL;");

            // 2. Tareas de intervenciones sin modulo.
            migrationBuilder.Sql(@"
UPDATE tareas t
SET origen = 3, modulo_origen_codigo = 'MANTENIMIENTO', modulo_origen_entidad_id = i.id, updated_at = now()
FROM mantenimiento_intervenciones i
WHERE i.tarea_id = t.id AND i.tenant_id = t.tenant_id AND t.modulo_origen_codigo IS NULL;");

            // 3. Tareas de intervenciones sin el activo (activo_tipo: 1 equipo, 2 zona comun).
            migrationBuilder.Sql(@"
UPDATE tareas t
SET origen_tipo = CASE WHEN i.activo_tipo = 2 THEN 'zona' ELSE 'equipo' END,
    origen_entidad_id = i.activo_id,
    origen_referencia = COALESCE(t.origen_referencia,
        CASE WHEN i.activo_tipo = 2
             THEN (SELECT z.nombre FROM zonas_comunes z WHERE z.id = i.activo_id)
             ELSE (SELECT e.nombre FROM equipos_activos e WHERE e.id = i.activo_id) END),
    updated_at = now()
FROM mantenimiento_intervenciones i
WHERE i.tarea_id = t.id AND i.tenant_id = t.tenant_id AND t.origen_entidad_id IS NULL;");

            // 4. Cerrar las tareas abiertas de intervenciones Completadas (4) o Canceladas (5).
            migrationBuilder.Sql(@"
WITH obj AS (
    SELECT t.id AS tarea_id, t.tenant_id, i.codigo, (i.estado = 5) AS cancelar,
           ant.nombre AS anterior, e.id AS estado_id, e.nombre AS estado, m.id AS motivo_id, m.nombre AS motivo
    FROM tareas t
    JOIN mantenimiento_intervenciones i ON i.tarea_id = t.id AND i.tenant_id = t.tenant_id
    LEFT JOIN tarea_estados ant ON ant.id = t.estado_id
    JOIN LATERAL (
        SELECT x.id, x.nombre FROM tarea_estados x
        WHERE x.tenant_id = t.tenant_id AND x.tablero_id IS NOT DISTINCT FROM t.tablero_id AND x.es_terminal
          AND (CASE WHEN i.estado = 5 THEN x.nombre = 'Cancelada' ELSE x.nombre <> 'Cancelada' END)
        ORDER BY (x.nombre = 'Completada') DESC, x.orden
        LIMIT 1) e ON true
    JOIN LATERAL (
        SELECT y.id, y.nombre FROM motivos_cierre y
        WHERE y.tenant_id = t.tenant_id AND y.modulo = 'tareas' AND y.activo
          AND (CASE WHEN i.estado = 5 THEN y.clasificacion <> 1 ELSE y.clasificacion = 1 END)
        ORDER BY (y.clasificacion = 3) DESC, y.orden, y.nombre
        LIMIT 1) m ON true
    WHERE i.estado IN (4, 5) AND NOT t.cerrada AND NOT t.eliminada
),
upd AS (
    UPDATE tareas t
    SET estado_id = obj.estado_id, estado_desde = now(), cerrada = true, cerrada_at = now(),
        motivo_cierre_id = obj.motivo_id, motivo_cancelacion = obj.motivo,
        fecha_completada = CASE WHEN obj.estado = 'Completada' THEN now() ELSE t.fecha_completada END,
        progreso = CASE WHEN obj.estado = 'Completada' THEN 100 ELSE t.progreso END,
        updated_at = now()
    FROM obj
    WHERE t.id = obj.tarea_id
    RETURNING t.id
)
INSERT INTO tarea_historial (id, tarea_id, tipo_evento, descripcion, valor_anterior, valor_nuevo,
                             realizado_por_usuario_id, ocurrido_at, created_at, tenant_id)
SELECT gen_random_uuid(), obj.tarea_id, CASE WHEN obj.cancelar THEN 12 ELSE 2 END,
       LEFT('Cerrada (' || obj.estado || ') - motivo: ' || obj.motivo || U&' - la intervenci\00f3n '
            || obj.codigo || CASE WHEN obj.cancelar THEN ' ya estaba cancelada' ELSE ' ya estaba cerrada' END, 300),
       json_build_object('prev', obj.anterior)::text,
       json_build_object('nuevo', obj.estado, 'motivo', obj.motivo, 'nota', NULL)::text,
       '00000000-0000-0000-0000-000000000000', now(), now(), obj.tenant_id
FROM obj JOIN upd ON upd.id = obj.tarea_id;");

            foreach (var t in Tablas) migrationBuilder.Sql($"ALTER TABLE {t} FORCE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Sin vuelta atras: ver el resumen de la clase.
        }
    }
}
