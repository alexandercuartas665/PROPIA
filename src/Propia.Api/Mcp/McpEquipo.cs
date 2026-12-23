using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Propia.Api.Middleware;
using Propia.Application.Common;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Mcp;

/// <summary>Ayudas comunes de las tools con las que el EQUIPO de la copropiedad actua por medio de Paty: permiso, busqueda
/// por nombre como lo dice una persona y las tres respuestas posibles (fallo, propuesta, hecho).</summary>
internal static class McpEquipo
{
    /// <summary>Null = puede. El agente de WhatsApp nunca pasa: al otro lado puede haber cualquiera, no el equipo.</summary>
    public static async Task<string?> FaltaAsync(ITenantContext tenant, IRolesService roles, IHttpContextAccessor http, string modulo, AccionPermiso accion, CancellationToken ct)
        => tenant.CurrentTenantId is null ? "No hay copropiedad activa en el contexto."
            : AgentCallContextMiddleware.EsPrincipalDispatcher(http.HttpContext?.User) ? "Esta accion solo la hace el equipo dentro de PROPIA."
            : await PermisoMcp.FaltaAsync(http, roles, modulo, accion, ct);

    public static string Norm(string? s) => new((s ?? "").Normalize(NormalizationForm.FormD).ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
    private static string[] Palabras(string? s) => (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Norm).Where(p => p.Length > 0).ToArray();

    /// <summary>Todas las palabras dichas estan en el nombre: "Alex Suarez" es "Alex Alvis Suarez".</summary>
    public static bool Coincide(string nombre, string? dicho)
    {
        var q = Palabras(dicho);
        var n = Palabras(nombre);
        return q.Length > 0 && q.All(p => n.Any(x => x.StartsWith(p, StringComparison.Ordinal)));
    }

    /// <summary>El unico elemento con ese nombre (sin tildes ni mayusculas). Null si no hay o si es ambiguo.</summary>
    public static T? Uno<T>(IReadOnlyCollection<T> items, Func<T, string> nombre, string? dicho) where T : class
    {
        var q = Norm(dicho);
        if (q.Length == 0) return null;
        if (items.FirstOrDefault(x => Norm(nombre(x)) == q) is { } exacto) return exacto;
        var parecidos = items.Where(x => Norm(nombre(x)).Contains(q)).ToList();
        return parecidos.Count == 1 ? parecidos[0] : null;
    }

    /// <summary>yyyy-MM-dd o dd/MM/yyyy (como la escribe el usuario).</summary>
    public static bool TryFecha(string s, out DateOnly f)
        => DateOnly.TryParseExact(s.Trim(), new[] { "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out f);

    public static string FechaMal(string s) => $"No entendi la fecha '{s}'. Usa el formato yyyy-MM-dd.";

    /// <summary>Personas que se pueden poner de responsable: las del Directorio y los usuarios activos de ESTA copropiedad
    /// (personas es global; es el mismo criterio con el que valida el modulo de Tareas).</summary>
    public static async Task<List<(Guid Id, string Nombre)>> PersonasAsync(PropiaDbContext db, string dicho, CancellationToken ct)
    {
        var ids = await db.DirectorioVinculos.AsNoTracking().Where(v => v.EntidadTipo == EntidadDirectorio.Persona && v.Estado == EstadoVinculo.Activo).Select(v => v.EntidadId)
            .Union(db.UsuariosTenant.AsNoTracking().Where(u => u.Estado == EstadoUsuarioTenant.Activo).Select(u => u.PersonaId)).ToListAsync(ct);
        var q = Norm(dicho);
        var todas = (await db.Personas.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Nombres, p.Apellidos }).ToListAsync(ct))
            .Select(p => (p.Id, Nombre: $"{p.Nombres} {p.Apellidos}".Trim())).ToList();
        var exactas = todas.Where(p => Norm(p.Nombre) == q).ToList();
        return exactas.Count > 0 ? exactas : todas.Where(p => Coincide(p.Nombre, dicho) || (q.Length > 3 && Norm(p.Nombre).Contains(q))).ToList();
    }

    /// <summary>Una sola persona por su nombre, o "yo" para quien pregunta.</summary>
    public static async Task<(Guid? Id, string? Nombre, string? Error)> PersonaAsync(PropiaDbContext db, IHttpContextAccessor http, string dicho, CancellationToken ct)
    {
        if (Norm(dicho) is "yo" or "mi" or "ami" && Guid.TryParse(http.HttpContext?.User.FindFirst("persona_id")?.Value, out var yo))
            return (yo, await db.Personas.AsNoTracking().Where(p => p.Id == yo).Select(p => (p.Nombres + " " + p.Apellidos).Trim()).FirstOrDefaultAsync(ct), null);
        var l = await PersonasAsync(db, dicho, ct);
        return l.Count == 1 ? (l[0].Id, l[0].Nombre, null)
            : (null, null, l.Count == 0 ? $"No encontre a '{dicho}' en el directorio ni entre los usuarios de la copropiedad. Confirma el nombre."
                : $"'{dicho}' corresponde a varias personas: {string.Join(", ", l.Take(8).Select(p => p.Nombre))}. Pregunta cual es.");
    }

    public static ResultadoCreacionMcp Fail(bool dryRun, string mensaje) => new(dryRun, false, mensaje, null);
    public static ResultadoCreacionMcp Hecho(string mensaje, object recurso) => new(false, true, mensaje, recurso);
    public static ResultadoCreacionMcp Propuesta(string mensaje, string? aviso, object recurso)
        => new(true, true, mensaje + (aviso is null ? "" : $" DILE al usuario antes del boton: {aviso}") + " Vuelve a llamar con dryRun=false para confirmar.", recurso);
}
