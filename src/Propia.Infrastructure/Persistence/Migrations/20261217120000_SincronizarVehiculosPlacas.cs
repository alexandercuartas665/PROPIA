using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hallazgo R11 del manual de Residentes (Alex 2026-12-17, "Sincronizar ambas" + "copiar los existentes"):
    /// las placas habilitadas de la unidad (unidad_placas, pestana Vehiculos de Residentes) y los vehiculos
    /// autorizados de Porteria (vehiculos_autorizados) eran dos listas sueltas. Desde este cambio el codigo
    /// las mantiene en espejo (VehiculosSync); esta migracion copia lo que ya existia. Solo datos, idempotente:
    ///  1. Normaliza la placa de unidad_placas (mayusculas, solo letras y numeros) cuando queda valida (3-10).
    ///  2. Placas de unidad sin vehiculo activo en Porteria -> se crea el vehiculo (activo).
    ///  3. Vehiculos activos de Porteria sin placa en su unidad -> se crea la placa.
    /// Las tablas tienen FORCE ROW LEVEL SECURITY: se suspende solo durante los UPDATE/INSERT.
    /// Down no deshace: las filas copiadas son datos validos y ya pueden tener historial.
    /// </summary>
    public partial class SincronizarVehiculosPlacas : Migration
    {
        private static readonly string[] Tablas = { "unidad_placas", "vehiculos_autorizados" };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var t in Tablas) migrationBuilder.Sql($"ALTER TABLE {t} NO FORCE ROW LEVEL SECURITY;");

            // 1. Placas de unidad con el mismo formato que Porteria.
            migrationBuilder.Sql(@"
UPDATE unidad_placas
SET placa = regexp_replace(upper(placa), '[^A-Z0-9]', '', 'g'), updated_at = now()
WHERE placa <> regexp_replace(upper(placa), '[^A-Z0-9]', '', 'g')
  AND length(regexp_replace(upper(placa), '[^A-Z0-9]', '', 'g')) BETWEEN 3 AND 10;");

            // 2. Unidad -> Porteria (una por placa y copropiedad; si la placa ya esta activa en Porteria, se salta).
            migrationBuilder.Sql(@"
INSERT INTO vehiculos_autorizados (id, tenant_id, unidad_privada_id, placa, tipo, activo, created_at)
SELECT gen_random_uuid(), x.tenant_id, x.unidad_id, x.placa, x.tipo_vehiculo, true, now()
FROM (
    SELECT DISTINCT ON (p.tenant_id, p.placa) p.tenant_id, p.unidad_id, p.placa, p.tipo_vehiculo
    FROM unidad_placas p
    WHERE p.placa ~ '^[A-Z0-9]{3,10}$'
    ORDER BY p.tenant_id, p.placa, p.created_at
) x
WHERE NOT EXISTS (
    SELECT 1 FROM vehiculos_autorizados v
    WHERE v.tenant_id = x.tenant_id AND v.placa = x.placa AND v.activo);");

            // 3. Porteria -> unidad.
            migrationBuilder.Sql(@"
INSERT INTO unidad_placas (id, tenant_id, unidad_id, placa, tipo_vehiculo, created_at)
SELECT gen_random_uuid(), v.tenant_id, v.unidad_privada_id, v.placa, v.tipo, now()
FROM vehiculos_autorizados v
WHERE v.activo
  AND NOT EXISTS (
    SELECT 1 FROM unidad_placas p
    WHERE p.tenant_id = v.tenant_id AND p.unidad_id = v.unidad_privada_id AND p.placa = v.placa);");

            foreach (var t in Tablas) migrationBuilder.Sql($"ALTER TABLE {t} FORCE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
