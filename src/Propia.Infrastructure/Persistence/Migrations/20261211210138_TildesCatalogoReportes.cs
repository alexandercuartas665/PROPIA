using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Solo DATOS (sin cambios de esquema): pone las tildes que faltan en el catalogo global de Reportes (categoria
    /// "Gestion Operativa" y nombres/descripciones de reportes sembrados en AddReportesModulo216). Cambia textos exactos:
    /// lo que ya tenga otro texto no se toca. Literales U&'...' para dejar el codigo en ASCII. Idempotente.
    /// </summary>
    public partial class TildesCatalogoReportes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
ALTER TABLE reporte_categorias NO FORCE ROW LEVEL SECURITY;
ALTER TABLE reporte_catalogo NO FORCE ROW LEVEL SECURITY;
UPDATE reporte_categorias SET nombre = U&'Gesti\00f3n Operativa' WHERE nombre = 'Gestion Operativa';
UPDATE reporte_catalogo SET nombre = U&'Eficiencia de comunicaci\00f3n' WHERE nombre = 'Eficiencia de comunicacion';
UPDATE reporte_catalogo SET nombre = U&'Ejecuci\00f3n presupuestal del periodo' WHERE nombre = 'Ejecucion presupuestal del periodo';
UPDATE reporte_catalogo SET nombre = U&'Evoluci\00f3n de la mora' WHERE nombre = 'Evolucion de la mora';
UPDATE reporte_catalogo SET nombre = U&'Recaudo de cuota de administraci\00f3n' WHERE nombre = 'Recaudo de cuota de administracion';
UPDATE reporte_catalogo SET nombre = U&'Tiempo medio de resoluci\00f3n (MTTR)' WHERE nombre = 'Tiempo medio de resolucion (MTTR)';
UPDATE reporte_catalogo SET descripcion = U&'Inventario de equipos con preventivo vencido o pr\00f3ximo.' WHERE descripcion = 'Inventario de equipos con preventivo vencido o proximo.';
UPDATE reporte_catalogo SET descripcion = U&'Distribuci\00f3n de tareas activas y completadas por persona asignada.' WHERE descripcion = 'Distribucion de tareas activas y completadas por persona asignada.';
UPDATE reporte_catalogo SET descripcion = U&'Detalle de deuda por unidad con estado y d\00edas de mora.' WHERE descripcion = 'Detalle de deuda por unidad con estado y dias de mora.';
UPDATE reporte_catalogo SET descripcion = U&'Tiempo promedio entre creaci\00f3n y env\00edo de comunicados.' WHERE descripcion = 'Tiempo promedio entre creacion y envio de comunicados.';
UPDATE reporte_catalogo SET descripcion = U&'Presupuestado vs. ejecutado por rubro con % de ejecuci\00f3n.' WHERE descripcion = 'Presupuestado vs. ejecutado por rubro con % de ejecucion.';
UPDATE reporte_catalogo SET descripcion = U&'Distribuci\00f3n de mora por tramos (0-30, 31-60, 61-90, +90 d\00edas).' WHERE descripcion = 'Distribucion de mora por tramos (0-30, 31-60, 61-90, +90 dias).';
UPDATE reporte_catalogo SET descripcion = U&'Resumen ejecutivo del periodo: presupuesto + cartera + operaci\00f3n.' WHERE descripcion = 'Resumen ejecutivo del periodo: presupuesto + cartera + operacion.';
UPDATE reporte_catalogo SET descripcion = U&'Evoluci\00f3n mensual del recaudo con variaci\00f3n vs. periodo anterior.' WHERE descripcion = 'Evolucion mensual del recaudo con variacion vs. periodo anterior.';
UPDATE reporte_catalogo SET descripcion = U&'Total de documentos, nuevos en el periodo y tama\00f1o acumulado.' WHERE descripcion = 'Total de documentos, nuevos en el periodo y tamano acumulado.';
UPDATE reporte_catalogo SET descripcion = U&'Desde creaci\00f3n hasta completada, filtrable por origen y prioridad.' WHERE descripcion = 'Desde creacion hasta completada, filtrable por origen y prioridad.';
ALTER TABLE reporte_categorias FORCE ROW LEVEL SECURITY;
ALTER TABLE reporte_catalogo FORCE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
ALTER TABLE reporte_categorias NO FORCE ROW LEVEL SECURITY;
ALTER TABLE reporte_catalogo NO FORCE ROW LEVEL SECURITY;
UPDATE reporte_categorias SET nombre = 'Gestion Operativa' WHERE nombre = U&'Gesti\00f3n Operativa';
UPDATE reporte_catalogo SET nombre = 'Eficiencia de comunicacion' WHERE nombre = U&'Eficiencia de comunicaci\00f3n';
UPDATE reporte_catalogo SET nombre = 'Ejecucion presupuestal del periodo' WHERE nombre = U&'Ejecuci\00f3n presupuestal del periodo';
UPDATE reporte_catalogo SET nombre = 'Evolucion de la mora' WHERE nombre = U&'Evoluci\00f3n de la mora';
UPDATE reporte_catalogo SET nombre = 'Recaudo de cuota de administracion' WHERE nombre = U&'Recaudo de cuota de administraci\00f3n';
UPDATE reporte_catalogo SET nombre = 'Tiempo medio de resolucion (MTTR)' WHERE nombre = U&'Tiempo medio de resoluci\00f3n (MTTR)';
UPDATE reporte_catalogo SET descripcion = 'Inventario de equipos con preventivo vencido o proximo.' WHERE descripcion = U&'Inventario de equipos con preventivo vencido o pr\00f3ximo.';
UPDATE reporte_catalogo SET descripcion = 'Distribucion de tareas activas y completadas por persona asignada.' WHERE descripcion = U&'Distribuci\00f3n de tareas activas y completadas por persona asignada.';
UPDATE reporte_catalogo SET descripcion = 'Detalle de deuda por unidad con estado y dias de mora.' WHERE descripcion = U&'Detalle de deuda por unidad con estado y d\00edas de mora.';
UPDATE reporte_catalogo SET descripcion = 'Tiempo promedio entre creacion y envio de comunicados.' WHERE descripcion = U&'Tiempo promedio entre creaci\00f3n y env\00edo de comunicados.';
UPDATE reporte_catalogo SET descripcion = 'Presupuestado vs. ejecutado por rubro con % de ejecucion.' WHERE descripcion = U&'Presupuestado vs. ejecutado por rubro con % de ejecuci\00f3n.';
UPDATE reporte_catalogo SET descripcion = 'Distribucion de mora por tramos (0-30, 31-60, 61-90, +90 dias).' WHERE descripcion = U&'Distribuci\00f3n de mora por tramos (0-30, 31-60, 61-90, +90 d\00edas).';
UPDATE reporte_catalogo SET descripcion = 'Resumen ejecutivo del periodo: presupuesto + cartera + operacion.' WHERE descripcion = U&'Resumen ejecutivo del periodo: presupuesto + cartera + operaci\00f3n.';
UPDATE reporte_catalogo SET descripcion = 'Evolucion mensual del recaudo con variacion vs. periodo anterior.' WHERE descripcion = U&'Evoluci\00f3n mensual del recaudo con variaci\00f3n vs. periodo anterior.';
UPDATE reporte_catalogo SET descripcion = 'Total de documentos, nuevos en el periodo y tamano acumulado.' WHERE descripcion = U&'Total de documentos, nuevos en el periodo y tama\00f1o acumulado.';
UPDATE reporte_catalogo SET descripcion = 'Desde creacion hasta completada, filtrable por origen y prioridad.' WHERE descripcion = U&'Desde creaci\00f3n hasta completada, filtrable por origen y prioridad.';
ALTER TABLE reporte_categorias FORCE ROW LEVEL SECURITY;
ALTER TABLE reporte_catalogo FORCE ROW LEVEL SECURITY;");
        }
    }
}
