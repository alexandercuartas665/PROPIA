using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Solo DATOS (sin cambios de esquema): pone tildes en los textos de fabrica de Contratos que se
    /// sembraron sin ellas. Los textos con tilde van como literales U&'...' de PostgreSQL (codigo ASCII).
    /// - catalogo_opciones (global, sin RLS) y lista_opciones (copia por copropiedad, RLS FORCE): solo el
    ///   LABEL; la CLAVE se queda sin tilde (es estable y la semilla la sigue generando igual). Solo se tocan
    ///   filas cuyo label sigue siendo el de fabrica: lo que una copropiedad renombro no se pisa.
    /// - contratos_servicio: el contrato guarda el TEXTO de la opcion; se actualiza el valor identico.
    /// - contrato_etapas: las dos etapas base sin tilde (por nombre exacto).
    /// - reporte_catalogo (filas globales, tenant_id NULL): nombre y descripcion de los 2 reportes de
    ///   contratos (la descripcion vieja hablaba del semaforo por % de dias; la regla es por dias de aviso).
    /// Idempotente: cada UPDATE filtra por el texto viejo.
    /// </summary>
    public partial class TildesListasContratos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE catalogo_opciones SET label = U&'Prestaci\00f3n de servicios', updated_at = now() WHERE lista = 'contrato.tipocontrato' AND clave = 'Prestacion de servicios' AND label = 'Prestacion de servicios';
UPDATE catalogo_opciones SET label = U&'Administraci\00f3n', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Administracion' AND label = 'Administracion';
UPDATE catalogo_opciones SET label = U&'Asesor\00eda', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Asesoria' AND label = 'Asesoria';
UPDATE catalogo_opciones SET label = U&'Jardiner\00eda', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Jardineria' AND label = 'Jardineria';
UPDATE catalogo_opciones SET label = U&'Servicios p\00fablicos', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Servicios publicos' AND label = 'Servicios publicos';
UPDATE catalogo_opciones SET label = U&'D\00e9bito autom\00e1tico', updated_at = now() WHERE lista = 'contrato.formapago' AND clave = 'Debito automatico' AND label = 'Debito automatico';
UPDATE catalogo_opciones SET label = U&'Jardiner\00eda', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Jardineria' AND label = 'Jardineria';
UPDATE catalogo_opciones SET label = U&'Energ\00eda', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Energia' AND label = 'Energia';
ALTER TABLE lista_opciones NO FORCE ROW LEVEL SECURITY;
UPDATE lista_opciones SET label = U&'Prestaci\00f3n de servicios', updated_at = now() WHERE lista = 'contrato.tipocontrato' AND clave = 'Prestacion de servicios' AND label = 'Prestacion de servicios';
UPDATE lista_opciones SET label = U&'Administraci\00f3n', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Administracion' AND label = 'Administracion';
UPDATE lista_opciones SET label = U&'Asesor\00eda', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Asesoria' AND label = 'Asesoria';
UPDATE lista_opciones SET label = U&'Jardiner\00eda', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Jardineria' AND label = 'Jardineria';
UPDATE lista_opciones SET label = U&'Servicios p\00fablicos', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Servicios publicos' AND label = 'Servicios publicos';
UPDATE lista_opciones SET label = U&'D\00e9bito autom\00e1tico', updated_at = now() WHERE lista = 'contrato.formapago' AND clave = 'Debito automatico' AND label = 'Debito automatico';
UPDATE lista_opciones SET label = U&'Jardiner\00eda', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Jardineria' AND label = 'Jardineria';
UPDATE lista_opciones SET label = U&'Energ\00eda', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Energia' AND label = 'Energia';
ALTER TABLE lista_opciones FORCE ROW LEVEL SECURITY;
ALTER TABLE contratos_servicio NO FORCE ROW LEVEL SECURITY;
UPDATE contratos_servicio SET tipo_contrato = U&'Prestaci\00f3n de servicios' WHERE tipo_contrato = 'Prestacion de servicios';
UPDATE contratos_servicio SET categoria = U&'Administraci\00f3n' WHERE categoria = 'Administracion';
UPDATE contratos_servicio SET categoria = U&'Asesor\00eda' WHERE categoria = 'Asesoria';
UPDATE contratos_servicio SET categoria = U&'Jardiner\00eda' WHERE categoria = 'Jardineria';
UPDATE contratos_servicio SET categoria = U&'Servicios p\00fablicos' WHERE categoria = 'Servicios publicos';
UPDATE contratos_servicio SET forma_pago = U&'D\00e9bito autom\00e1tico' WHERE forma_pago = 'Debito automatico';
UPDATE contratos_servicio SET tipo_servicio_texto = U&'Jardiner\00eda' WHERE tipo_servicio_texto = 'Jardineria';
UPDATE contratos_servicio SET tipo_servicio_texto = U&'Energ\00eda' WHERE tipo_servicio_texto = 'Energia';
ALTER TABLE contratos_servicio FORCE ROW LEVEL SECURITY;
ALTER TABLE contrato_etapas NO FORCE ROW LEVEL SECURITY;
UPDATE contrato_etapas SET nombre = U&'En tr\00e1mite' WHERE nombre = 'En tramite';
UPDATE contrato_etapas SET nombre = U&'Pendiente aprobaci\00f3n asamblea' WHERE nombre = 'Pendiente aprobacion asamblea';
ALTER TABLE contrato_etapas FORCE ROW LEVEL SECURITY;
ALTER TABLE reporte_catalogo NO FORCE ROW LEVEL SECURITY;
UPDATE reporte_catalogo SET nombre = U&'Contratos pr\00f3ximos a vencer', descripcion = U&'Contratos dentro de sus d\00edas de aviso o ya vencidos, con d\00edas restantes, sem\00e1foro y valor.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'contratos.por_vencer' AND nombre = 'Contratos proximos a vencer' AND descripcion = 'Contratos con semaforo amarillo/rojo por % de dias transcurridos, con dias restantes y valor.';
UPDATE reporte_catalogo SET nombre = 'Resumen de contratos', descripcion = U&'Contratos activos, por vencer, vencidos y valor total contratado del per\00edodo.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'contratos.resumen' AND nombre = 'Resumen de contratos' AND descripcion = 'Contratos activos, por vencer, vencidos y valor total contratado del periodo.';
ALTER TABLE reporte_catalogo FORCE ROW LEVEL SECURITY;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE catalogo_opciones SET label = 'Prestacion de servicios', updated_at = now() WHERE lista = 'contrato.tipocontrato' AND clave = 'Prestacion de servicios' AND label = U&'Prestaci\00f3n de servicios';
UPDATE catalogo_opciones SET label = 'Administracion', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Administracion' AND label = U&'Administraci\00f3n';
UPDATE catalogo_opciones SET label = 'Asesoria', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Asesoria' AND label = U&'Asesor\00eda';
UPDATE catalogo_opciones SET label = 'Jardineria', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Jardineria' AND label = U&'Jardiner\00eda';
UPDATE catalogo_opciones SET label = 'Servicios publicos', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Servicios publicos' AND label = U&'Servicios p\00fablicos';
UPDATE catalogo_opciones SET label = 'Debito automatico', updated_at = now() WHERE lista = 'contrato.formapago' AND clave = 'Debito automatico' AND label = U&'D\00e9bito autom\00e1tico';
UPDATE catalogo_opciones SET label = 'Jardineria', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Jardineria' AND label = U&'Jardiner\00eda';
UPDATE catalogo_opciones SET label = 'Energia', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Energia' AND label = U&'Energ\00eda';
ALTER TABLE lista_opciones NO FORCE ROW LEVEL SECURITY;
UPDATE lista_opciones SET label = 'Prestacion de servicios', updated_at = now() WHERE lista = 'contrato.tipocontrato' AND clave = 'Prestacion de servicios' AND label = U&'Prestaci\00f3n de servicios';
UPDATE lista_opciones SET label = 'Administracion', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Administracion' AND label = U&'Administraci\00f3n';
UPDATE lista_opciones SET label = 'Asesoria', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Asesoria' AND label = U&'Asesor\00eda';
UPDATE lista_opciones SET label = 'Jardineria', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Jardineria' AND label = U&'Jardiner\00eda';
UPDATE lista_opciones SET label = 'Servicios publicos', updated_at = now() WHERE lista = 'contrato.categoria' AND clave = 'Servicios publicos' AND label = U&'Servicios p\00fablicos';
UPDATE lista_opciones SET label = 'Debito automatico', updated_at = now() WHERE lista = 'contrato.formapago' AND clave = 'Debito automatico' AND label = U&'D\00e9bito autom\00e1tico';
UPDATE lista_opciones SET label = 'Jardineria', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Jardineria' AND label = U&'Jardiner\00eda';
UPDATE lista_opciones SET label = 'Energia', updated_at = now() WHERE lista = 'contrato.tiposervicio' AND clave = 'Energia' AND label = U&'Energ\00eda';
ALTER TABLE lista_opciones FORCE ROW LEVEL SECURITY;
ALTER TABLE contratos_servicio NO FORCE ROW LEVEL SECURITY;
UPDATE contratos_servicio SET tipo_contrato = 'Prestacion de servicios' WHERE tipo_contrato = U&'Prestaci\00f3n de servicios';
UPDATE contratos_servicio SET categoria = 'Administracion' WHERE categoria = U&'Administraci\00f3n';
UPDATE contratos_servicio SET categoria = 'Asesoria' WHERE categoria = U&'Asesor\00eda';
UPDATE contratos_servicio SET categoria = 'Jardineria' WHERE categoria = U&'Jardiner\00eda';
UPDATE contratos_servicio SET categoria = 'Servicios publicos' WHERE categoria = U&'Servicios p\00fablicos';
UPDATE contratos_servicio SET forma_pago = 'Debito automatico' WHERE forma_pago = U&'D\00e9bito autom\00e1tico';
UPDATE contratos_servicio SET tipo_servicio_texto = 'Jardineria' WHERE tipo_servicio_texto = U&'Jardiner\00eda';
UPDATE contratos_servicio SET tipo_servicio_texto = 'Energia' WHERE tipo_servicio_texto = U&'Energ\00eda';
ALTER TABLE contratos_servicio FORCE ROW LEVEL SECURITY;
ALTER TABLE contrato_etapas NO FORCE ROW LEVEL SECURITY;
UPDATE contrato_etapas SET nombre = 'En tramite' WHERE nombre = U&'En tr\00e1mite';
UPDATE contrato_etapas SET nombre = 'Pendiente aprobacion asamblea' WHERE nombre = U&'Pendiente aprobaci\00f3n asamblea';
ALTER TABLE contrato_etapas FORCE ROW LEVEL SECURITY;
ALTER TABLE reporte_catalogo NO FORCE ROW LEVEL SECURITY;
UPDATE reporte_catalogo SET nombre = 'Contratos proximos a vencer', descripcion = 'Contratos con semaforo amarillo/rojo por % de dias transcurridos, con dias restantes y valor.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'contratos.por_vencer' AND nombre = U&'Contratos pr\00f3ximos a vencer' AND descripcion = U&'Contratos dentro de sus d\00edas de aviso o ya vencidos, con d\00edas restantes, sem\00e1foro y valor.';
UPDATE reporte_catalogo SET nombre = 'Resumen de contratos', descripcion = 'Contratos activos, por vencer, vencidos y valor total contratado del periodo.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'contratos.resumen' AND nombre = 'Resumen de contratos' AND descripcion = U&'Contratos activos, por vencer, vencidos y valor total contratado del per\00edodo.';
ALTER TABLE reporte_catalogo FORCE ROW LEVEL SECURITY;
");
        }
    }
}
