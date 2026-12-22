using System.ComponentModel;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Api.Authorization;
using Propia.Application.Cartera;
using Propia.Application.Common;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Mcp;

/// <summary>
/// Cartera para el asistente Paty, SOLO LECTURA. A diferencia de las demas consultas, exige el permiso Cartera > Ver de
/// quien pregunta: son saldos de personas con nombre propio.
/// </summary>
[McpServerToolType]
public sealed class AsistenteCarteraTools
{
    private const int MaxItems = 60;

    [McpServerTool(Name = "cartera_en_mora")]
    [Description("Unidades en mora con su propietario, saldo (capital, intereses, total) y dias de mora, de mayor a menor saldo, y el total por rango de dias (0-30, 31-60, 61-90, mas de 90). Filtro opcional por dias minimos de mora (ej. 90). Usala para 'quien debe?', 'unidades en mora', y SIEMPRE antes de redactar cartas de cobro: los saldos y nombres salen de aqui, no se inventan.")]
    public static async Task<CarteraEnMoraResultado> CarteraEnMora(
        ICarteraService cartera, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Opcional: solo unidades con al menos estos dias de mora. Por defecto 0 (todas).")] int diasMinimos = 0,
        CancellationToken ct = default)
    {
        static CarteraEnMoraResultado Error(string m) => new(false, m, 0, 0, new(), new());
        if (tenant.CurrentTenantId is null) return Error("No hay copropiedad activa en el contexto.");
        if (!await PuedeAsync(http, roles, ModuloCodigo.Cartera, AccionPermiso.Ver, ct))
            return Error("El usuario que pregunta no tiene permiso para ver la Cartera. Dile que lo pida al administrador; no des cifras.");

        var tablero = await cartera.GetTableroAsync(ct);
        var filas = tablero.UnidadesEnMora.Where(u => u.DiasMora >= Math.Max(0, diasMinimos)).ToList();
        var ids = filas.Take(MaxItems).Select(u => u.UnidadPrivadaId).ToList();
        var personas = await db.UnidadPersonas.AsNoTracking()
            .Where(p => ids.Contains(p.UnidadId) && p.Activo && p.Rol == RolUnidadPersona.Propietario && p.PersonaId != null)
            .Join(db.Personas.AsNoTracking(), p => p.PersonaId, x => x.Id, (p, x) => new { p.UnidadId, p.CreatedAt, Nombre = (x.Nombres + " " + x.Apellidos).Trim() }).ToListAsync(ct);
        var empresas = await db.UnidadPersonas.AsNoTracking()
            .Where(p => ids.Contains(p.UnidadId) && p.Activo && p.Rol == RolUnidadPersona.Propietario && p.EmpresaId != null)
            .Join(db.Empresas.IgnoreQueryFilters().AsNoTracking(), p => p.EmpresaId, x => x.Id, (p, x) => new { p.UnidadId, p.CreatedAt, Nombre = x.RazonSocial }).ToListAsync(ct);
        var duenos = personas.Concat(empresas).OrderBy(x => x.CreatedAt).GroupBy(x => x.UnidadId).ToDictionary(g => g.Key, g => string.Join(" y ", g.Select(x => x.Nombre).Distinct()));

        var k = tablero.Kpis;
        var items = filas.Take(MaxItems).Select(u => new UnidadEnMoraItem(u.UnidadNumero, duenos.GetValueOrDefault(u.UnidadPrivadaId), u.SaldoCapital, u.SaldoIntereses,
            u.SaldoTotal, u.DiasMora, u.EstadoGestionNombre, u.TieneAcuerdoVigente)).ToList();
        return new CarteraEnMoraResultado(true,
            filas.Count == 0 ? "No hay unidades en mora con ese filtro." : filas.Count > MaxItems ? $"Se muestran {MaxItems} de {filas.Count}." : $"{filas.Count} unidad(es).",
            filas.Count, filas.Sum(u => u.SaldoTotal),
            filas.GroupBy(u => u.DiasMora <= 30 ? 0 : u.DiasMora <= 60 ? 1 : u.DiasMora <= 90 ? 2 : 3).OrderBy(g => g.Key)
                .Select(g => new RangoMoraItem(new[] { "0 a 30 dias", "31 a 60 dias", "61 a 90 dias", "Mas de 90 dias" }[g.Key], g.Count(), g.Sum(x => x.SaldoTotal))).ToList(), items);
    }

    /// <summary>Mismo criterio que RequierePermiso: el Administrador activo pasa; los demas, segun la matriz de su rol.</summary>
    public static async Task<bool> PuedeAsync(IHttpContextAccessor http, IRolesService roles, string modulo, AccionPermiso accion, CancellationToken ct)
    {
        var user = http.HttpContext?.User;
        if (user is null || !Guid.TryParse(user.FindFirstValue("persona_id"), out var personaId)) return false;
        var activo = RequiereRolFilter.RolActivo(user);
        if (string.Equals(await roles.GetRolActorAsync(personaId, ct, activo), "Administrador", StringComparison.OrdinalIgnoreCase)) return true;
        return (await roles.GetPermisosEfectivosAsync(personaId, ct, activo)).Any(p => p.ModuloCodigo == modulo && p.Accion == accion && p.Habilitado);
    }
}

public sealed record UnidadEnMoraItem(string Unidad, string? Propietario, decimal Capital, decimal Intereses, decimal Total, int DiasMora, string? EstadoGestion, bool TieneAcuerdoDePago);
public sealed record RangoMoraItem(string Rango, int Unidades, decimal Total);
public sealed record CarteraEnMoraResultado(bool Exito, string Mensaje, int TotalUnidades, decimal SaldoTotal, List<RangoMoraItem> PorRango, List<UnidadEnMoraItem> Unidades);
