using Microsoft.EntityFrameworkCore;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.MiCopropiedad;

/// <summary>
/// Helpers COMPARTIDOS de los tipos de campo avanzados (Fase 2): Formula, Usuario y Directorio. La logica
/// es identica en las 8 superficies del Selector de Campos, asi que vive aqui para que cada servicio solo
/// la invoque (validacion del valor) y solo aporte lo que ES propio de su superficie (el resolver de campos
/// de sistema para las Formulas). El computo de la Formula en si es <see cref="Propia.Application.MiCopropiedad.CampoFormulaConfig.ComputarTexto"/>.
/// </summary>
public static class CamposAvanzados
{
    /// <summary>
    /// Valida el valor que se intenta guardar en un campo segun su tipo:
    /// - Formula: es calculado y de SOLO LECTURA -> no admite valor.
    /// - Usuario: el valor es el Guid de una persona que debe ser USUARIO del tenant.
    /// - Directorio: el valor es el Guid de una persona que debe estar en el DIRECTORIO del tenant.
    /// Las dos consultas van acotadas por RLS al tenant activo (usuarios_tenant / directorio_vinculos son
    /// TenantEntity), asi que un id de OTRO tenant NO valida -> rechazo CROSS-TENANT con mensaje explicito
    /// (no un "0 filas" mudo). Celda vacia = no se valida (permite limpiar el campo).
    /// </summary>
    public static async Task ValidarValorAsync(PropiaDbContext db, TipoCampoTablero tipo, string? valor, CancellationToken ct)
    {
        if (tipo == TipoCampoTablero.Formula)
            throw new InvalidOperationException("Un campo Formula es calculado y de solo lectura; no admite valor.");
        if (string.IsNullOrWhiteSpace(valor)) return;

        // R15: el valor de la celda/ficha debe ser del tipo del campo (antes un campo Numero aceptaba
        // "Sura hogar 456" en la celda aunque la carga por Excel si lo rechazaba). Si/No queda fuera:
        // cada superficie usa su propia convencion (Si/No, true/false, on).
        if (tipo != TipoCampoTablero.Booleano
            && Propia.Application.MiCopropiedad.CampoValorTipado.ErrorValor(tipo, valor) is string err)
            throw new InvalidOperationException(err);

        if (tipo == TipoCampoTablero.Usuario)
        {
            if (!Guid.TryParse(valor, out var personaId))
                throw new InvalidOperationException("El valor de un campo Usuario debe ser el id de un usuario del tenant.");
            if (!await db.UsuariosTenant.AnyAsync(u => u.PersonaId == personaId, ct))
                throw new InvalidOperationException("El usuario seleccionado no pertenece a esta copropiedad.");
        }
        else if (tipo == TipoCampoTablero.Directorio)
        {
            // 2026-11-24: un tercero del Directorio = persona natural O empresa con vinculo activo en el tenant.
            if (!Guid.TryParse(valor, out var entidadId))
                throw new InvalidOperationException("El valor de un campo Directorio debe ser el id de un tercero del directorio.");
            if (!await db.DirectorioVinculos.AnyAsync(v =>
                    (v.EntidadTipo == EntidadDirectorio.Persona || v.EntidadTipo == EntidadDirectorio.Empresa)
                    && v.EntidadId == entidadId && v.Estado == EstadoVinculo.Activo, ct))
                throw new InvalidOperationException("El tercero seleccionado no esta en el directorio de esta copropiedad.");
        }
    }

    /// <summary>
    /// Resuelve el texto de una celda de Excel a la persona/empresa de un campo Usuario o Directorio. Acepta
    /// el id, el correo, el documento (o NIT) o el nombre completo (sin importar mayusculas ni tildes). Solo
    /// busca entre los usuarios / terceros del directorio del tenant activo (RLS). Devuelve (id, null) o
    /// (null, error) con un mensaje para el usuario; un nombre repetido pide usar el correo o el documento.
    /// </summary>
    public static async Task<(string? Id, string? Error)> ResolverRelacionAsync(
        PropiaDbContext db, TipoCampoTablero tipo, string texto, CancellationToken ct)
    {
        var t = (texto ?? "").Trim();
        if (t.Length == 0) return (null, null);
        var clave = CampoValorTipado.Clave(t);
        var esUsuario = tipo == TipoCampoTablero.Usuario;
        var quien = esUsuario ? "usuario de la copropiedad" : "tercero del directorio";

        List<(Guid Id, string Nombre, string? Email, string? Doc)> cand;
        if (esUsuario)
        {
            cand = (await db.UsuariosTenant.AsNoTracking()
                    .Select(u => new { u.PersonaId, u.Persona!.Nombres, u.Persona.Apellidos, u.Persona.Email, u.Persona.Documento })
                    .ToListAsync(ct))
                .Select(p => (p.PersonaId, (p.Nombres + " " + p.Apellidos).Trim(), p.Email, (string?)p.Documento)).ToList();
        }
        else
        {
            var vinc = await db.DirectorioVinculos.AsNoTracking()
                .Where(v => (v.EntidadTipo == EntidadDirectorio.Persona || v.EntidadTipo == EntidadDirectorio.Empresa)
                            && v.Estado == EstadoVinculo.Activo)
                .Select(v => new { v.EntidadTipo, v.EntidadId }).ToListAsync(ct);
            var idsPer = vinc.Where(v => v.EntidadTipo == EntidadDirectorio.Persona).Select(v => v.EntidadId).ToList();
            var idsEmp = vinc.Where(v => v.EntidadTipo == EntidadDirectorio.Empresa).Select(v => v.EntidadId).ToList();
            cand = (await db.Personas.AsNoTracking().Where(p => idsPer.Contains(p.Id))
                    .Select(p => new { p.Id, p.Nombres, p.Apellidos, p.Email, p.Documento }).ToListAsync(ct))
                .Select(p => (p.Id, (p.Nombres + " " + p.Apellidos).Trim(), p.Email, (string?)p.Documento)).ToList();
            cand.AddRange((await db.Empresas.AsNoTracking().Where(e => idsEmp.Contains(e.Id))
                    .Select(e => new { e.Id, e.RazonSocial, e.NombreComercial, e.Email, e.Nit }).ToListAsync(ct))
                .SelectMany(e => new[]
                {
                    (e.Id, e.RazonSocial, e.Email, (string?)e.Nit),
                    (e.Id, e.NombreComercial ?? "", (string?)null, (string?)null),
                }));
        }

        if (Guid.TryParse(t, out var gid))
            return cand.Any(c => c.Id == gid) ? (gid.ToString(), null) : (null, $"El id \u00ab{t}\u00bb no es de un {quien}.");

        var hits = cand.Where(c =>
                (!string.IsNullOrWhiteSpace(c.Email) && string.Equals(c.Email.Trim(), t, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(c.Doc) && string.Equals(c.Doc.Trim(), t, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(c.Nombre) && CampoValorTipado.Clave(c.Nombre) == clave))
            .Select(c => c.Id).Distinct().ToList();
        return hits.Count switch
        {
            1 => (hits[0].ToString(), null),
            0 => (null, $"\u00ab{t}\u00bb no es un {quien} (escribe su nombre completo, correo o documento)."),
            _ => (null, $"Hay {hits.Count} con el nombre \u00ab{t}\u00bb; usa el correo o el documento."),
        };
    }
}
