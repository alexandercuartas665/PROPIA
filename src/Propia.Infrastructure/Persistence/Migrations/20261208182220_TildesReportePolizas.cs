using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Solo DATOS (Seguros Ola B, 2026-12-08): nombre y descripcion del reporte global de polizas con tildes
    /// ("Polizas de seguro proximas a vencer" se sembro sin ellas en SeedReportesContratosSeguros). Textos con
    /// tilde como literales U&'...' de PostgreSQL (codigo ASCII). reporte_catalogo tiene FORCE RLS, pero su
    /// policy deja ver las filas globales (tenant_id NULL). Idempotente: filtra por el texto viejo.
    /// </summary>
    public partial class TildesReportePolizas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE reporte_catalogo
   SET nombre = U&'P\00f3lizas de seguro pr\00f3ximas a vencer',
       descripcion = U&'P\00f3lizas con sem\00e1foro de vencimiento, d\00edas restantes y valor asegurado.'
 WHERE tenant_id IS NULL AND clave = 'seguros.polizas_por_vencer' AND nombre = 'Polizas de seguro proximas a vencer';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE reporte_catalogo
   SET nombre = 'Polizas de seguro proximas a vencer',
       descripcion = 'Polizas con semaforo de vencimiento, dias restantes y valor asegurado.'
 WHERE tenant_id IS NULL AND clave = 'seguros.polizas_por_vencer';
");
        }
    }
}
