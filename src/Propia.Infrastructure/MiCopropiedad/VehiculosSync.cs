using Microsoft.EntityFrameworkCore;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.MiCopropiedad;

/// <summary>
/// Espejo entre las dos listas de vehiculos de una copropiedad: las placas habilitadas de la unidad
/// (unidad_placas, pestana Vehiculos de Residentes y ficha de la unidad) y los vehiculos autorizados
/// de Porteria (vehiculos_autorizados, lo que consulta el portero). Se enlazan por (unidad, placa):
/// lo que se crea, cambia o quita en una se refleja en la otra. Todas las consultas quedan acotadas
/// al tenant por el filtro de EF y RLS.
/// </summary>
internal static class VehiculosSync
{
    /// <summary>Placa en mayusculas, solo letras y numeros (quita espacios y guiones).</summary>
    public static string Normalizar(string? placa)
        => new string((placa ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>Valida y normaliza la placa escrita: solo letras, numeros, espacios o guiones; 3 a 10
    /// caracteres utiles. Lanza InvalidOperationException con un mensaje para el usuario.</summary>
    public static string Validar(string? placaEscrita)
    {
        var raw = (placaEscrita ?? "").Trim();
        if (raw.Length == 0) throw new InvalidOperationException("La placa es obligatoria.");
        if (raw.Any(c => !char.IsLetterOrDigit(c) && c != ' ' && c != '-'))
            throw new InvalidOperationException("La placa solo puede tener letras y n\u00fameros (por ejemplo ABC123).");
        var p = Normalizar(raw);
        if (p.Length < 3 || p.Length > 10)
            throw new InvalidOperationException("La placa debe tener entre 3 y 10 letras o n\u00fameros.");
        return p;
    }

    /// <summary>Lanza si la placa ya esta en uso en la copropiedad (en cualquiera de las dos listas),
    /// excluyendo el propio registro que se esta editando.</summary>
    public static async Task ExigirLibreAsync(PropiaDbContext db, string placa, Guid? excluirPlacaId, Guid? excluirVehiculoId, CancellationToken ct)
    {
        var enPlacas = await db.UnidadPlacas.AsNoTracking()
            .Where(x => x.Placa == placa && (excluirPlacaId == null || x.Id != excluirPlacaId))
            .Select(x => x.UnidadId).FirstOrDefaultAsync(ct);
        var enPorteria = await db.VehiculosAutorizados.AsNoTracking()
            .Where(x => x.Placa == placa && x.Activo && (excluirVehiculoId == null || x.Id != excluirVehiculoId))
            .Select(x => x.UnidadPrivadaId).FirstOrDefaultAsync(ct);
        var unidadId = enPlacas != Guid.Empty ? enPlacas : enPorteria;
        if (unidadId == Guid.Empty) return;
        var num = await db.UnidadesPrivadas.AsNoTracking().Where(u => u.Id == unidadId).Select(u => u.Numero).FirstOrDefaultAsync(ct);
        throw new InvalidOperationException($"La placa {placa} ya est\u00e1 registrada en la unidad {num}.");
    }

    /// <summary>Vehiculo activo de Porteria que corresponde a la placa de la unidad.</summary>
    public static Task<VehiculoAutorizado?> VehiculoDeAsync(PropiaDbContext db, Guid unidadId, string placa, CancellationToken ct)
        => db.VehiculosAutorizados.FirstOrDefaultAsync(v => v.UnidadPrivadaId == unidadId && v.Placa == placa && v.Activo, ct);

    /// <summary>Placa habilitada de la unidad que corresponde al vehiculo de Porteria.</summary>
    public static Task<UnidadPlaca?> PlacaDeAsync(PropiaDbContext db, Guid unidadId, string placa, CancellationToken ct)
        => db.UnidadPlacas.FirstOrDefaultAsync(p => p.UnidadId == unidadId && p.Placa == placa, ct);

    /// <summary>Agrega a Porteria el vehiculo de una placa de unidad (sin guardar).</summary>
    public static void AgregarVehiculo(PropiaDbContext db, Guid tenantId, Guid unidadId, string placa, TipoVehiculo tipo)
        => db.VehiculosAutorizados.Add(new VehiculoAutorizado
        {
            TenantId = tenantId,
            UnidadPrivadaId = unidadId,
            Placa = placa,
            Tipo = tipo,
            Activo = true
        });

    /// <summary>Agrega la placa habilitada de la unidad para un vehiculo de Porteria (sin guardar).</summary>
    public static void AgregarPlaca(PropiaDbContext db, Guid tenantId, Guid unidadId, string placa, TipoVehiculo tipo)
        => db.UnidadPlacas.Add(new UnidadPlaca { TenantId = tenantId, UnidadId = unidadId, Placa = placa, TipoVehiculo = tipo });
}
