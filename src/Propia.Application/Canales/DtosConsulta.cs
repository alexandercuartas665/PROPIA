namespace Propia.Application.Canales;

// Modulo Canales, Fase 3 (2026-12-06): canal Inteligente (fuente = consulta a un modulo, hilo por registro).

/// <summary>Opcion de un campo filtrable (valor = id o codigo que se guarda en la regla).</summary>
public record CanalOpcionDto(string Valor, string Etiqueta);

/// <summary>Campo filtrable de un modulo para la fuente de un canal Inteligente (catalogo cerrado).</summary>
public record CanalCampoFuenteDto(string Campo, string Etiqueta, IReadOnlyList<CanalOpcionDto> Opciones);

/// <summary>
/// Registro que hoy cumple la fuente de un canal Inteligente, con su hilo. Grupo = "abierto" | "curso" | "ok"
/// (chips Abiertos / En curso / Cerrados de la maqueta). NoLeidos = mensajes de otros en su hilo sin leer.
/// </summary>
public record CanalRegistroHiloDto(
    Guid Id,
    string Codigo,
    string Titulo,
    string? Sub,
    string Grupo,
    string EstadoLbl,
    int NoLeidos,
    int Mensajes,
    DateTimeOffset? UltimoMensajeAt);

/// <summary>Campos filtrables por modulo y operadores admitidos en las reglas de la fuente.</summary>
public static class CanalFuenteCampos
{
    public const string OpIgual = "=";
    public const string OpDistinto = "!=";
    public const int MaxReglas = 6;
    public const int MaxRegistros = 300;

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Campo, string Etiqueta)>> PorModulo =
        new Dictionary<string, IReadOnlyList<(string, string)>>
        {
            [CanalModuloAncla.Pqrsd] = new[] { ("categoria", "Categor\u00eda"), ("tipo", "Tipo"), ("estado", "Estado") },
            [CanalModuloAncla.Tarea] = new[] { ("tablero", "Tablero"), ("etiqueta", "Etiqueta"), ("estado", "Estado"), ("responsable", "Responsable") },
            [CanalModuloAncla.Equipo] = new[] { ("categoria", "Categor\u00eda"), ("estado", "Estado"), ("ubicacion", "Ubicaci\u00f3n") },
            [CanalModuloAncla.Contrato] = new[] { ("estado", "Estado"), ("etapa", "Etapa"), ("tiposervicio", "Tipo de servicio") },
        };

    public static string? EtiquetaCampo(string modulo, string campo)
        => PorModulo.TryGetValue(modulo, out var l) ? l.FirstOrDefault(x => x.Campo == campo).Etiqueta : null;
}
