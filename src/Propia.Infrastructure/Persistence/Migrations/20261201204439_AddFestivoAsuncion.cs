using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFestivoAsuncion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // La siembra de 20260517031325_Add2_9FestivosColombianos omitio la Asuncion de la Virgen (15 de agosto,
            // trasladada al lunes siguiente por Ley 51 de 1983 - Emiliani). Desde 2026-12-01 los plazos legales de
            // PQRSD descuentan festivos, asi que se agregan las 9 fechas 2024-2032. Idempotente: no duplica si ya estan.
            // festivos_colombianos es global (sin tenant_id ni RLS).
            migrationBuilder.Sql(@"
INSERT INTO festivos_colombianos (id, fecha, descripcion, created_at)
SELECT gen_random_uuid(), v.fecha::date, 'Asuncion de la Virgen (trasladado)', now()
FROM (VALUES ('2024-08-19'), ('2025-08-18'), ('2026-08-17'), ('2027-08-16'), ('2028-08-21'), ('2029-08-20'), ('2030-08-19'), ('2031-08-18'), ('2032-08-16')) AS v(fecha)
WHERE NOT EXISTS (SELECT 1 FROM festivos_colombianos f WHERE f.fecha = v.fecha::date);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM festivos_colombianos
WHERE descripcion = 'Asuncion de la Virgen (trasladado)'
  AND fecha IN ('2024-08-19', '2025-08-18', '2026-08-17', '2027-08-16', '2028-08-21', '2029-08-20', '2030-08-19', '2031-08-18', '2032-08-16');");
        }
    }
}
