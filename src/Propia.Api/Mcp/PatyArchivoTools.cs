using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Tareas;
using Propia.Application.UsuariosAccesos;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Mcp;

/// <summary>
/// Archivos de datos (Excel, CSV, TXT con columnas) que el usuario le adjunto a Paty. El modelo no ve las filas: las cuenta,
/// suma y filtra aqui, sobre TODAS. Cada quien usa solo los archivos de sus conversaciones.
/// </summary>
[McpServerToolType]
public sealed class PatyArchivoTools
{
    private const int MaxFilas = 50;
    private const int MaxGrupos = 60;
    private const int MaxTareas = 100;

    [McpServerTool(Name = "archivo_consultar")]
    [Description("Consulta un archivo de datos adjunto (Excel, CSV) sobre TODAS sus filas: filtra, cuenta, suma, promedia, agrupa, ordena y muestra filas. Usala para cualquier cifra o busqueda del archivo; no calcules a mano. Los filtros se cumplen todos a la vez.")]
    public static async Task<ArchivoConsultaResultado> Consultar(
        PropiaDbContext db, IHttpContextAccessor http,
        [Description("archivoId que aparece en el archivo adjunto.")] Guid archivoId,
        CancellationToken ct,
        [Description("Nombre de la hoja. Si se omite, la primera.")] string? hoja = null,
        [Description("Condiciones: Columna, Operador (igual, distinto, contiene, no contiene, mayor, mayor o igual, menor, menor o igual, vacio, no vacio) y Valor. Fechas como yyyy-MM-dd.")] List<PatyFiltro>? filtros = null,
        [Description("suma, promedio, minimo o maximo. El conteo de filas siempre viene.")] string? operacion = null,
        [Description("Columna de numeros para la operacion.")] string? columnaValor = null,
        [Description("Columna para agrupar (ej. total por proveedor).")] string? agruparPor = null,
        [Description("Columna para ordenar las filas que se muestran.")] string? ordenarPor = null,
        [Description("true = de mayor a menor.")] bool descendente = false,
        [Description("Cuantas filas mostrar (0 a 50). Por defecto 10. Pasa 0 si solo necesitas la cifra.")] int mostrar = 10)
    {
        try
        {
            var t = await TablaAsync(db, http, archivoId, hoja, ct);
            var filas = PatyTablas.Filtrar(t, filtros);
            var op = PatyTablas.Norm(operacion) switch
            {
                "" or "conteo" or "contar" => null,
                "suma" or "sumar" or "total" => "suma",
                "promedio" or "media" => "promedio",
                "minimo" or "min" => "minimo",
                "maximo" or "max" => "maximo",
                _ => throw new InvalidOperationException("Operaciones: suma, promedio, minimo o maximo."),
            };
            var cv = op is null ? -1 : PatyTablas.ColumnaExigida(t, columnaValor);
            decimal? Calcular(IEnumerable<object?[]> fs)
            {
                var n = fs.Select(f => PatyTablas.Numero(f[cv])).OfType<decimal>().ToList();
                return n.Count == 0 ? null : op switch { "suma" => n.Sum(), "promedio" => Math.Round(n.Average(), 4), "minimo" => n.Min(), _ => n.Max() };
            }

            var notas = new List<string>();
            var malas = cv < 0 ? 0 : filas.Count(f => PatyTablas.Texto(f[cv]).Trim().Length > 0 && PatyTablas.Numero(f[cv]) is null);
            if (malas > 0) notas.Add($"{malas} fila(s) traen en '{t.Columnas[cv]}' algo que no es un numero y no entraron en el calculo.");

            List<ArchivoGrupo>? grupos = null;
            if (!string.IsNullOrWhiteSpace(agruparPor))
            {
                var g = PatyTablas.ColumnaExigida(t, agruparPor);
                var todos = filas.GroupBy(f => PatyTablas.Norm(PatyTablas.Texto(f[g])))
                    .Select(x => new ArchivoGrupo(PatyTablas.Texto(x.First()[g]) is { Length: > 0 } n ? n : "(vacio)", x.Count(), op is null ? null : Calcular(x)))
                    .OrderByDescending(x => x.Valor ?? x.Filas).ToList();
                if (todos.Count > MaxGrupos) notas.Add($"Se muestran {MaxGrupos} de {todos.Count} grupos.");
                grupos = todos.Take(MaxGrupos).ToList();
            }

            IEnumerable<object?[]> orden = string.IsNullOrWhiteSpace(ordenarPor) ? filas : PatyTablas.Ordenar(filas, PatyTablas.ColumnaExigida(t, ordenarPor), descendente);
            var vista = orden.Take(Math.Clamp(mostrar, 0, MaxFilas))
                .Select(f => t.Columnas.Select((c, i) => (c, v: PatyTablas.Texto(f[i]))).Where(x => x.v.Length > 0).ToDictionary(x => x.c, x => x.v)).ToList();
            if (t.Recortada) notas.Add($"El archivo es muy grande: solo se leyeron las primeras {t.Filas.Count} filas.");
            return new ArchivoConsultaResultado(true, $"{filas.Count} de {t.Filas.Count} filas cumplen.{(notas.Count > 0 ? " " + string.Join(" ", notas) : "")}", filas.Count,
                op is null ? null : $"{op} de {t.Columnas[cv]}", op is null ? null : Calcular(filas), grupos, vista);
        }
        catch (InvalidOperationException ex) { return new ArchivoConsultaResultado(false, ex.Message, 0, null, null, null, null); }
    }

    [McpServerTool(Name = "archivo_crear_tareas")]
    [Description("Crea una tarea por cada fila de un archivo adjunto (maximo 100). Indica que columna es el titulo y, si las hay, descripcion, vencimiento, prioridad y responsable. Usa filtros para tomar solo algunas filas. Dry-run por defecto: dice cuantas crearia, muestra ejemplos y que filas tienen problemas.")]
    public static async Task<ResultadoCreacionMcp> CrearTareas(
        ITareasService tareas, PropiaDbContext db, ITenantContext tenant, IAgentCallContext call, IRolesService roles, IHttpContextAccessor http,
        [Description("archivoId que aparece en el archivo adjunto.")] Guid archivoId,
        [Description("Columna con el titulo de cada tarea.")] string columnaTitulo,
        CancellationToken ct,
        [Description("Nombre de la hoja. Si se omite, la primera.")] string? hoja = null,
        [Description("Condiciones para elegir filas (igual que en archivo_consultar).")] List<PatyFiltro>? filtros = null,
        [Description("Columna con la descripcion (opcional).")] string? columnaDescripcion = null,
        [Description("Columna con la fecha de vencimiento (opcional).")] string? columnaVencimiento = null,
        [Description("Columna con la prioridad (opcional).")] string? columnaPrioridad = null,
        [Description("Columna con el nombre del responsable (opcional).")] string? columnaResponsable = null,
        [Description("Tablero destino (opcional; si se omite, el tablero por defecto).")] string? tablero = null,
        [Description("Si true (por defecto) solo propone. Pasa false para crearlas.")] bool dryRun = true)
    {
        static ResultadoCreacionMcp Fail(bool d, string m) => new(d, false, m, null);
        List<object?[]> filas;
        int cT;
        int? cD, cV, cP, cR;
        try
        {
            var t = await TablaAsync(db, http, archivoId, hoja, ct);
            filas = PatyTablas.Filtrar(t, filtros);
            cT = PatyTablas.ColumnaExigida(t, columnaTitulo);
            int? Opcional(string? n) => string.IsNullOrWhiteSpace(n) ? null : PatyTablas.ColumnaExigida(t, n);
            (cD, cV, cP, cR) = (Opcional(columnaDescripcion), Opcional(columnaVencimiento), Opcional(columnaPrioridad), Opcional(columnaResponsable));
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }
        if (filas.Count == 0) return Fail(dryRun, "Ninguna fila cumple esas condiciones.");
        if (filas.Count > MaxTareas) return Fail(dryRun, $"Son {filas.Count} filas y el maximo es {MaxTareas} tareas por vez. Filtra el archivo o hazlo por partes.");

        // Cada fila pasa por crear_tarea: mismo permiso, tableros del agente, prioridad, responsable y fecha.
        var (hechas, problemas, avisos) = (new List<string>(), new List<string>(), new List<string>());
        for (var i = 0; i < filas.Count; i++)
        {
            var fila = filas[i];
            string? Celda(int? c) => c is { } k && PatyTablas.Texto(fila[k]).Trim() is { Length: > 0 } s ? s : null;
            var titulo = Celda(cT) ?? "";
            if (titulo.Length > 200) titulo = titulo[..200];
            var fecha = Celda(cV);
            if (fecha is not null) fecha = PatyTablas.Fecha(fecha)?.ToString("yyyy-MM-dd") ?? fecha;
            var r = await TareasAgenteTools.CrearTarea(tareas, db, tenant, call, roles, http, titulo, ct, Celda(cD), tablero, Celda(cP), Celda(cR), fecha, dryRun);
            var nombre = titulo.Length == 0 ? $"fila {i + 1} sin titulo" : titulo;
            if (!r.Exito)
            {
                // Sin permiso o sin tablero no sirve seguir: el motivo es el mismo para todas.
                if (r.Mensaje.Contains("permiso") || r.Mensaje.Contains("tablero", StringComparison.OrdinalIgnoreCase)) return Fail(dryRun, r.Mensaje);
                problemas.Add($"{nombre}: {r.Mensaje}");
                continue;
            }
            hechas.Add(nombre + (fecha is null ? "" : $" (vence {fecha})"));
            if (Celda(cR) is { } quien && r.Mensaje.Contains("sin asignar")) avisos.Add($"{nombre}: no se encontro a '{quien}', queda sin asignar");
        }
        if (hechas.Count == 0) return Fail(dryRun, $"Ninguna fila sirve para crear una tarea. {string.Join("; ", problemas.Take(5))}");
        var resumen = new { total = hechas.Count, ejemplos = hechas.Take(8), conProblemas = problemas.Count, problemas = problemas.Take(10), sinResponsable = avisos.Take(10) };
        return new ResultadoCreacionMcp(dryRun, true, dryRun
            ? $"Propuesta (aun sin crear): {hechas.Count} tareas{(problemas.Count > 0 ? $"; {problemas.Count} filas no se crearian" : "")}. DILE al usuario antes del boton cuantas son, los ejemplos y las filas con problemas{(cR is null ? "" : ", y que se le avisa a cada responsable")}. Vuelve a llamar con dryRun=false y los MISMOS datos para crearlas."
            : $"{hechas.Count} tareas creadas.{(problemas.Count > 0 ? $" {problemas.Count} filas no se crearon." : "")}", resumen);
    }

    internal static async Task<PatyTabla> TablaAsync(PropiaDbContext db, IHttpContextAccessor http, Guid archivoId, string? hoja, CancellationToken ct)
    {
        var json = Guid.TryParse(http.HttpContext?.User.FindFirst("user_id")?.Value, out var uid)
            ? await db.PatyAdjuntos.AsNoTracking().Where(a => a.Id == archivoId && a.Conversacion!.UsuarioId == uid && a.Conversacion.EliminadaAt == null)
                .Select(a => a.DatosJson).FirstOrDefaultAsync(ct)
            : null;
        var tablas = PatyTablas.DeJson(json);
        if (tablas.Count == 0) throw new InvalidOperationException("Ese archivo ya no esta en la conversacion o no tiene una tabla de datos.");
        if (string.IsNullOrWhiteSpace(hoja)) return tablas[0];
        return tablas.FirstOrDefault(t => PatyTablas.Norm(t.Nombre) == PatyTablas.Norm(hoja))
            ?? throw new InvalidOperationException($"No hay una hoja '{hoja}'. Hojas: {string.Join(", ", tablas.Select(t => t.Nombre))}.");
    }
}

public sealed record ArchivoGrupo(string Grupo, int Filas, decimal? Valor);
public sealed record ArchivoConsultaResultado(bool Exito, string Mensaje, int Total, string? Calculo, decimal? Valor, List<ArchivoGrupo>? Grupos, List<Dictionary<string, string>>? Filas);
