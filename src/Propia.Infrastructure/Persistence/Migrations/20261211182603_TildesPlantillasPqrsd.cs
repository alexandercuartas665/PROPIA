using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Solo DATOS (sin cambios de esquema): pone las tildes que faltan en las cartas de PQRSD que vienen de fabrica, en la
    /// semilla global (pqrsd_plantillas_semilla) y en la copia de cada copropiedad (plantillas_documento, RLS FORCE), y en
    /// los nombres de los 4 reportes de PQRSD del catalogo. Cambia frases puntuales mal escritas: si una copropiedad edito
    /// su carta, lo que escribio se conserva. Los textos con tilde van como literales U&'...' (codigo ASCII). Idempotente.
    /// </summary>
    public partial class TildesPlantillasPqrsd : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE pqrsd_plantillas_semilla SET cuerpo_html = replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(cuerpo_html, 'Senor(a)',
    U&'Se\00f1or(a)'), 'la recepcion de su',
    U&'la recepci\00f3n de su'), 'bajo el numero',
    U&'bajo el n\00famero'), 'sera atendida dentro de los terminos',
    U&'ser\00e1 atendida dentro de los t\00e9rminos'), 'Administracion',
    U&'Administraci\00f3n'), 'En atencion a su',
    U&'En atenci\00f3n a su'), '[Escriba aqui la',
    U&'[Escriba aqu\00ed la'), 'Con relacion a su',
    U&'Con relaci\00f3n a su'), 'siguiente informacion adicional',
    U&'siguiente informaci\00f3n adicional'), 'con su tramite',
    U&'con su tr\00e1mite'), 'enviar la informacion al',
    U&'enviar la informaci\00f3n al'), 'la administracion.',
    U&'la administraci\00f3n.'), '[Descripcion de',
    U&'[Descripci\00f3n de'), 'su participacion.',
    U&'su participaci\00f3n.'), updated_at = now()
WHERE nombre IN ('Acuse de recibo', 'Cierre de PQRSD', 'Respuesta a peticion', U&'Respuesta a petici\00f3n', 'Respuesta a queja o reclamo', 'Solicitud de informacion adicional', U&'Solicitud de informaci\00f3n adicional') AND cuerpo_html <> replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(cuerpo_html, 'Senor(a)',
    U&'Se\00f1or(a)'), 'la recepcion de su',
    U&'la recepci\00f3n de su'), 'bajo el numero',
    U&'bajo el n\00famero'), 'sera atendida dentro de los terminos',
    U&'ser\00e1 atendida dentro de los t\00e9rminos'), 'Administracion',
    U&'Administraci\00f3n'), 'En atencion a su',
    U&'En atenci\00f3n a su'), '[Escriba aqui la',
    U&'[Escriba aqu\00ed la'), 'Con relacion a su',
    U&'Con relaci\00f3n a su'), 'siguiente informacion adicional',
    U&'siguiente informaci\00f3n adicional'), 'con su tramite',
    U&'con su tr\00e1mite'), 'enviar la informacion al',
    U&'enviar la informaci\00f3n al'), 'la administracion.',
    U&'la administraci\00f3n.'), '[Descripcion de',
    U&'[Descripci\00f3n de'), 'su participacion.',
    U&'su participaci\00f3n.');
UPDATE pqrsd_plantillas_semilla SET nombre = U&'Respuesta a petici\00f3n', updated_at = now() WHERE nombre = 'Respuesta a peticion';
UPDATE pqrsd_plantillas_semilla SET nombre = U&'Solicitud de informaci\00f3n adicional', updated_at = now() WHERE nombre = 'Solicitud de informacion adicional';
ALTER TABLE plantillas_documento NO FORCE ROW LEVEL SECURITY;
UPDATE plantillas_documento SET cuerpo_html = replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(cuerpo_html, 'Senor(a)',
    U&'Se\00f1or(a)'), 'la recepcion de su',
    U&'la recepci\00f3n de su'), 'bajo el numero',
    U&'bajo el n\00famero'), 'sera atendida dentro de los terminos',
    U&'ser\00e1 atendida dentro de los t\00e9rminos'), 'Administracion',
    U&'Administraci\00f3n'), 'En atencion a su',
    U&'En atenci\00f3n a su'), '[Escriba aqui la',
    U&'[Escriba aqu\00ed la'), 'Con relacion a su',
    U&'Con relaci\00f3n a su'), 'siguiente informacion adicional',
    U&'siguiente informaci\00f3n adicional'), 'con su tramite',
    U&'con su tr\00e1mite'), 'enviar la informacion al',
    U&'enviar la informaci\00f3n al'), 'la administracion.',
    U&'la administraci\00f3n.'), '[Descripcion de',
    U&'[Descripci\00f3n de'), 'su participacion.',
    U&'su participaci\00f3n.'), updated_at = now()
WHERE categoria = 'pqrsd' AND nombre IN ('Acuse de recibo', 'Cierre de PQRSD', 'Respuesta a peticion', U&'Respuesta a petici\00f3n', 'Respuesta a queja o reclamo', 'Solicitud de informacion adicional', U&'Solicitud de informaci\00f3n adicional') AND cuerpo_html <> replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(cuerpo_html, 'Senor(a)',
    U&'Se\00f1or(a)'), 'la recepcion de su',
    U&'la recepci\00f3n de su'), 'bajo el numero',
    U&'bajo el n\00famero'), 'sera atendida dentro de los terminos',
    U&'ser\00e1 atendida dentro de los t\00e9rminos'), 'Administracion',
    U&'Administraci\00f3n'), 'En atencion a su',
    U&'En atenci\00f3n a su'), '[Escriba aqui la',
    U&'[Escriba aqu\00ed la'), 'Con relacion a su',
    U&'Con relaci\00f3n a su'), 'siguiente informacion adicional',
    U&'siguiente informaci\00f3n adicional'), 'con su tramite',
    U&'con su tr\00e1mite'), 'enviar la informacion al',
    U&'enviar la informaci\00f3n al'), 'la administracion.',
    U&'la administraci\00f3n.'), '[Descripcion de',
    U&'[Descripci\00f3n de'), 'su participacion.',
    U&'su participaci\00f3n.');
UPDATE plantillas_documento SET nombre = U&'Respuesta a petici\00f3n', updated_at = now() WHERE categoria = 'pqrsd' AND nombre = 'Respuesta a peticion';
UPDATE plantillas_documento SET nombre = U&'Solicitud de informaci\00f3n adicional', updated_at = now() WHERE categoria = 'pqrsd' AND nombre = 'Solicitud de informacion adicional';
ALTER TABLE plantillas_documento FORCE ROW LEVEL SECURITY;
ALTER TABLE reporte_catalogo NO FORCE ROW LEVEL SECURITY;
UPDATE reporte_catalogo SET nombre = U&'Resumen de PQRSD del per\00edodo', descripcion = U&'Radicados, resueltos, vencidos y en tr\00e1mite por tipo.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'pqrsd.resumen' AND nombre IN ('Resumen de PQRSD del periodo', U&'Resumen de PQRSD del per\00edodo');
UPDATE reporte_catalogo SET nombre = 'Tiempos de respuesta', descripcion = U&'Promedio de d\00edas de resoluci\00f3n por tipo de PQRSD vs. plazo legal.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'pqrsd.tiempos_respuesta' AND nombre IN ('Tiempos de respuesta', 'Tiempos de respuesta');
UPDATE reporte_catalogo SET nombre = U&'PQRSD por categor\00eda', descripcion = U&'Distribuci\00f3n por categor\00eda y por tipo de caso.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'pqrsd.por_categoria' AND nombre IN ('PQRSD por categoria', U&'PQRSD por categor\00eda');
UPDATE reporte_catalogo SET nombre = 'Felicitaciones recibidas', descripcion = U&'Registro de felicitaciones como indicador positivo de gesti\00f3n.', updated_at = now() WHERE tenant_id IS NULL AND clave = 'pqrsd.felicitaciones' AND nombre IN ('Felicitaciones recibidas', 'Felicitaciones recibidas');
ALTER TABLE reporte_catalogo FORCE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Corregir la ortografia no se deshace: quitar las tildes tambien las quitaria de lo que escribio cada copropiedad.
        }
    }
}
