using Microsoft.EntityFrameworkCore;
using Propia.Application.Directorio;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Directorio;

/// <summary>
/// T1/T2 (manual de Terceros): pestanas "Vinculos" e "Historial" de la ficha del tercero. Antes eran texto fijo.
/// Todo sale de datos que ya existen (sin tablas nuevas) y con el filtro de la copropiedad activa: las tablas
/// consultadas son TenantEntity (filtro + RLS); la persona es global, por eso primero se exige su vinculo aqui.
/// </summary>
public partial class DirectorioService
{
    public async Task<TerceroRelacionesDto?> GetRelacionesAsync(EntidadDirectorio tipo, Guid id, CancellationToken ct)
    {
        if (!await TieneVinculoEnTenantAsync(tipo, id, ct)) return null;
        var esPersona = tipo == EntidadDirectorio.Persona;
        var vinculos = new List<TerceroVinculoItemDto>();
        var historial = new List<TerceroHistorialItemDto>();

        // ---- Unidades (propietario, residente, apoderado...) ----
        var unidades = await (from up in _db.UnidadPersonas
                              join u in _db.UnidadesPrivadas on up.UnidadId equals u.Id
                              where esPersona ? up.PersonaId == id : up.EmpresaId == id
                              orderby u.Numero
                              select new { up.UnidadId, u.Numero, up.Rol, up.Habita, up.Activo, up.CreatedAt, up.UpdatedAt })
            .ToListAsync(ct);
        foreach (var x in unidades)
        {
            var rol = RolTexto(x.Rol);
            vinculos.Add(new("Unidad", $"Unidad {x.Numero}", rol + (x.Habita ? " \u00b7 habita" : ""),
                $"/distribucion?abrir={x.UnidadId}", x.Activo));
            historial.Add(new(x.CreatedAt, "Unidad", $"Vinculado a la unidad {x.Numero} como {rol.ToLowerInvariant()}."));
            if (!x.Activo && x.UpdatedAt is DateTimeOffset fin)
                historial.Add(new(fin, "Unidad", $"Retirado de la unidad {x.Numero}."));
        }

        // ---- Empresa <-> personas (equipo de la empresa / donde trabaja la persona) ----
        if (esPersona)
        {
            var empresas = await _db.PersonaEmpresas.Where(pe => pe.PersonaId == id)
                .Select(pe => new { pe.EmpresaId, pe.Empresa!.RazonSocial, pe.Cargo, pe.EsRepresentanteLegal, pe.Estado })
                .ToListAsync(ct);
            foreach (var e in empresas)
                vinculos.Add(new("Empresa", e.RazonSocial,
                    e.EsRepresentanteLegal ? "Representante legal" : (string.IsNullOrWhiteSpace(e.Cargo) ? "Integrante" : e.Cargo),
                    $"/directorio?empresa={e.EmpresaId}", e.Estado == EstadoDirectorio.Activo));
        }
        else
        {
            var personas = await _db.PersonaEmpresas.Where(pe => pe.EmpresaId == id)
                .Select(pe => new { pe.PersonaId, pe.Persona!.Nombres, pe.Persona.Apellidos, pe.Cargo, pe.EsRepresentanteLegal, pe.Estado })
                .ToListAsync(ct);
            foreach (var p in personas)
                vinculos.Add(new("Persona", $"{p.Nombres} {p.Apellidos}".Trim(),
                    p.EsRepresentanteLegal ? "Representante legal" : (string.IsNullOrWhiteSpace(p.Cargo) ? "Integrante" : p.Cargo),
                    $"/directorio?persona={p.PersonaId}", p.Estado == EstadoDirectorio.Activo));
        }

        // ---- Contratos (proveedor o contacto) ----
        var contratos = await _db.ContratosServicio
            .Where(c => esPersona ? (c.ProveedorPersonaId == id || c.ContactoPersonaId == id) : c.ProveedorEmpresaId == id)
            .Select(c => new { c.Id, c.NumeroContrato, c.Tipo, c.FechaFin, c.ContactoPersonaId, c.CreatedAt })
            .ToListAsync(ct);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var c in contratos)
        {
            var titulo = string.IsNullOrWhiteSpace(c.NumeroContrato) ? $"Contrato de {c.Tipo}" : $"Contrato {c.NumeroContrato}";
            var papel = esPersona && c.ContactoPersonaId == id ? "Contacto" : "Proveedor";
            vinculos.Add(new("Contrato", titulo, papel + (c.FechaFin is DateOnly f ? $" \u00b7 hasta {f:dd/MM/yyyy}" : ""),
                $"/contratos?abrir={c.Id}", c.FechaFin is null || c.FechaFin >= hoy));
            historial.Add(new(c.CreatedAt, "Contrato", $"{titulo} registrado ({papel.ToLowerInvariant()})."));
        }

        // ---- Polizas (aseguradora o corredor) ----
        var polizas = await _db.Polizas
            .Where(p => esPersona ? (p.AseguradoraPersonaId == id || p.CorredorPersonaId == id)
                                  : (p.AseguradoraEmpresaId == id || p.CorredorEmpresaId == id))
            .Select(p => new { p.Id, p.NumeroPoliza, p.FechaFin, p.AseguradoraPersonaId, p.AseguradoraEmpresaId, p.CreatedAt })
            .ToListAsync(ct);
        foreach (var p in polizas)
        {
            var titulo = string.IsNullOrWhiteSpace(p.NumeroPoliza) ? "P\u00f3liza" : $"P\u00f3liza {p.NumeroPoliza}";
            var papel = (esPersona ? p.AseguradoraPersonaId : p.AseguradoraEmpresaId) == id ? "Aseguradora" : "Corredor";
            vinculos.Add(new("P\u00f3liza", titulo, papel + (p.FechaFin is DateOnly f ? $" \u00b7 hasta {f:dd/MM/yyyy}" : ""),
                $"/seguros?abrir={p.Id}", p.FechaFin is null || p.FechaFin >= hoy));
        }

        // ---- Equipos (proveedor en sus facturas) ----
        var equipos = await (from f in _db.EquipoFacturas
                             join e in _db.EquiposActivos on f.EquipoActivoId equals e.Id
                             where esPersona ? f.ProveedorPersonaId == id : f.ProveedorEmpresaId == id
                             select new { e.Id, e.Nombre })
            .Distinct().ToListAsync(ct);
        foreach (var e in equipos)
            vinculos.Add(new("Equipo", e.Nombre, "Proveedor (facturas)", $"/equipos-activos?abrir={e.Id}", true));

        // ---- Historial: directorio, etiquetas, documentos, comentarios, autorizacion y bitacora ----
        var vinc = await _db.DirectorioVinculos.Where(v => v.EntidadTipo == tipo && v.EntidadId == id)
            .Select(v => new { v.Id, v.CreatedAt, v.FechaHasta, v.Estado, v.MotivoInactivacion, v.UpdatedAt }).ToListAsync(ct);
        foreach (var v in vinc)
        {
            historial.Add(new(v.CreatedAt, "Directorio", "Agregado al directorio de la copropiedad."));
            if (v.Estado == EstadoVinculo.Inactivo)
                historial.Add(new(v.UpdatedAt ?? v.CreatedAt, "Directorio",
                    "Quitado del directorio (queda Inactivo)" + (string.IsNullOrWhiteSpace(v.MotivoInactivacion) ? "." : $": {v.MotivoInactivacion}.")));
        }
        var vincIds = vinc.Select(v => v.Id).ToList();
        var etiquetas = await _db.DirectorioEtiquetas.Where(e => vincIds.Contains(e.VinculoId))
            .Select(e => new { e.Valor, e.CreatedAt }).ToListAsync(ct);
        foreach (var e in etiquetas) historial.Add(new(e.CreatedAt, "Etiqueta", $"Etiqueta asignada: {e.Valor}."));

        var docs = await _db.DirectorioAdjuntos.Where(a => a.EntidadTipo == tipo && a.EntidadId == id)
            .Select(a => new { a.Nombre, a.CreatedAt }).ToListAsync(ct);
        foreach (var d in docs) historial.Add(new(d.CreatedAt, "Documento", $"Documento subido: {d.Nombre}."));

        if (esPersona)
        {
            var com = await _db.PersonaComentarios.Where(c => c.PersonaId == id).Select(c => c.CreatedAt).ToListAsync(ct);
            foreach (var c in com) historial.Add(new(c, "Comentario", "Comentario agregado."));
            var per = await _db.Personas.IgnoreQueryFilters().Where(p => p.Id == id)
                .Select(p => new { p.AceptoTratamientoDatos, p.FechaAceptacionDatos, p.CanalAceptacion }).FirstOrDefaultAsync(ct);
            if (per is { AceptoTratamientoDatos: true, FechaAceptacionDatos: DateTimeOffset fa })
                historial.Add(new(fa, "Datos personales", $"Autoriz\u00f3 el tratamiento de sus datos ({CanalTexto(per.CanalAceptacion)})."));
        }

        var bit = await _db.BitacoraMiCopropiedad.Where(b => b.EntidadId == id)
            .Select(b => new { b.CreatedAt, b.Categoria, b.Descripcion, b.Autor }).ToListAsync(ct);
        foreach (var b in bit)
            historial.Add(new(b.CreatedAt, b.Categoria, b.Descripcion + (string.IsNullOrWhiteSpace(b.Autor) ? "" : $" ({b.Autor})")));

        return new TerceroRelacionesDto(
            vinculos.OrderByDescending(v => v.Activo).ThenBy(v => v.Tipo).ThenBy(v => v.Titulo).ToList(),
            historial.OrderByDescending(h => h.Fecha).ToList());
    }

    private static string RolTexto(RolUnidadPersona r) => r switch
    {
        RolUnidadPersona.Propietario => "Propietario",
        RolUnidadPersona.Residente => "Residente",
        RolUnidadPersona.Familiar => "Familiar",
        RolUnidadPersona.Arrendatario => "Arrendatario",
        RolUnidadPersona.Apoderado => "Apoderado",
        _ => r.ToString()
    };

    private static string CanalTexto(CanalAceptacionDatos? c) => c switch
    {
        CanalAceptacionDatos.FormularioWeb => "formulario web",
        CanalAceptacionDatos.Qr => "c\u00f3digo QR",
        CanalAceptacionDatos.Importacion => "carga masiva",
        CanalAceptacionDatos.Manual => "registro manual",
        _ => "sin canal"
    };
}
