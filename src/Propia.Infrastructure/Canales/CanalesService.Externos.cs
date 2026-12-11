using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 4: externos (residentes y proveedores). Regla de privacidad FIJA en el servidor: un externo solo
/// entra a un canal acotado a SUS registros (decision de Alex 2026-12-06: radicador del PQRSD; proveedor del contrato o
/// del equipo) y queda acotado a ese registro (RegistroScope). En un Inteligente solo ve el hilo de su registro.
/// </summary>
public partial class CanalesService
{
    public const string EntidadPersona = "persona";
    public const string EntidadEmpresa = "empresa";

    private sealed record Externo(string Tipo, Guid Id, ClaseMiembroCanal Clase, string Rol, Guid RegistroId, string Codigo);

    public async Task<IReadOnlyList<CanalCandidatoExternoDto>?> CandidatosExternosAsync(Guid canalId, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is null) return null;
        var canal = await _db.Canales.AsNoTracking().FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return null;
        var externos = await ExternosDelCanalAsync(canal, ct);
        if (externos.Count == 0) return Array.Empty<CanalCandidatoExternoDto>();

        var datos = await DatosEntidadesAsync(externos.Select(e => (e.Tipo, e.Id)).Distinct().ToList(), ct);
        var miembros = await _db.CanalMiembros.AsNoTracking().Where(m => m.CanalId == canalId && m.Clase != ClaseMiembroCanal.Interno)
            .Select(m => new { m.EntidadTipo, m.PersonaId, m.TerceroId, m.RegistroScope }).ToListAsync(ct);
        return externos
            .Where(e => datos.ContainsKey((e.Tipo, e.Id)))
            .Select(e =>
            {
                var d = datos[(e.Tipo, e.Id)];
                var ya = miembros.Any(m => m.RegistroScope == e.RegistroId.ToString()
                    && (e.Tipo == EntidadPersona ? m.PersonaId == e.Id : m.TerceroId == e.Id));
                return new CanalCandidatoExternoDto(e.Tipo, e.Id, d.Nombre, e.Rol, e.Clase, d.Telefono, e.RegistroId, e.Codigo, ya);
            })
            .OrderBy(c => c.YaEsMiembro).ThenBy(c => c.RegistroCodigo).ThenBy(c => c.Nombre)
            .ToList();
    }

    public async Task<CanalInvitacionExternaDto?> InvitarExternoAsync(Guid canalId, InvitarExternoRequest req, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return null;
        var canal = await _db.Canales.FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return null;
        if (canal.Archivado) throw new InvalidOperationException("El canal est\u00e1 archivado.");
        if (canal.Tipo == TipoCanal.Tema)
            throw new InvalidOperationException("Regla de privacidad: no puedes invitar externos a un canal de tipo Tema, porque no est\u00e1 acotado a registros suyos. Crea un canal de Caso o Inteligente con una fuente de sus propios registros.");
        if (req.Via != ViaCanal.WhatsApp && req.Via != ViaCanal.Enlace)
            throw new InvalidOperationException("Elige c\u00f3mo entra el externo: por WhatsApp o por enlace.");

        // Regla de privacidad: solo un externo ligado a un registro de la fuente, y queda acotado a ese registro.
        var ext = (await ExternosDelCanalAsync(canal, ct))
            .FirstOrDefault(e => e.Tipo == req.EntidadTipo && e.Id == req.EntidadId && e.RegistroId == req.RegistroId)
            ?? throw new InvalidOperationException("Regla de privacidad: esa persona o empresa no est\u00e1 ligada a un registro de este canal.");
        var d = (await DatosEntidadesAsync(new List<(string, Guid)> { (ext.Tipo, ext.Id) }, ct)).GetValueOrDefault((ext.Tipo, ext.Id))
            ?? throw new InvalidOperationException("No se encontr\u00f3 la persona o empresa en el directorio.");
        if (req.Via == ViaCanal.WhatsApp && d.Telefono is null)
            throw new InvalidOperationException("No tiene un tel\u00e9fono registrado en el directorio: inv\u00edtalo por enlace o agrega su WhatsApp.");

        var scope = ext.RegistroId.ToString();
        var ya = await _db.CanalMiembros.AnyAsync(m => m.CanalId == canalId && m.RegistroScope == scope
            && (ext.Tipo == EntidadPersona ? m.PersonaId == ext.Id : m.TerceroId == ext.Id), ct);
        if (ya) throw new InvalidOperationException("Ya es integrante de este canal.");

        var m = new CanalMiembro
        {
            TenantId = canal.TenantId,
            CanalId = canalId,
            Clase = ext.Clase,
            EntidadTipo = ext.Tipo,
            PersonaId = ext.Tipo == EntidadPersona ? ext.Id : null,
            TerceroId = ext.Tipo == EntidadEmpresa ? ext.Id : null,
            Nombre = d.Nombre,
            Rol = ext.Rol,
            Via = req.Via,
            Telefono = req.Via == ViaCanal.WhatsApp ? d.Telefono : null,
            RegistroScope = scope,
        };
        _db.CanalMiembros.Add(m);
        if (canal.Puente == PuenteCanal.Ninguno || (req.Via == ViaCanal.WhatsApp && canal.Puente == PuenteCanal.Enlace))
            canal.Puente = req.Via == ViaCanal.WhatsApp ? PuenteCanal.WhatsApp : PuenteCanal.Enlace;
        var hito = Hito(canalId, $"{d.Nombre} ({(ext.Clase == ClaseMiembroCanal.Residente ? "residente" : "proveedor")}) se uni\u00f3 al canal por {(req.Via == ViaCanal.WhatsApp ? "WhatsApp" : "enlace")}, acotado a {ext.Codigo}",
            "fi-rr-user-add");
        hito.Hilo = canal.Tipo == TipoCanal.Consulta ? scope : CanalMensaje.HiloGeneral;
        _db.CanalMensajes.Add(hito);
        await _db.SaveChangesAsync(ct);
        canal.UltimoMensajeAt = hito.CreatedAt;
        await _db.SaveChangesAsync(ct);

        string? enlace = req.Via == ViaCanal.Enlace ? EnlaceDe(canal.TenantId, canalId, m.Id) : null;
        return new CanalInvitacionExternaDto(MapMiembro(m), enlace);
    }

    public async Task<string?> EnlaceExternoAsync(Guid canalId, Guid miembroId, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is null) return null;
        var m = await _db.CanalMiembros.AsNoTracking().FirstOrDefaultAsync(x => x.Id == miembroId && x.CanalId == canalId, ct);
        if (m is null || m.Clase == ClaseMiembroCanal.Interno) return null;
        return EnlaceDe(m.TenantId, canalId, m.Id);
    }

    public async Task<bool> QuitarExternoAsync(Guid canalId, Guid miembroId, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is null) return false;
        var m = await _db.CanalMiembros.FirstOrDefaultAsync(x => x.Id == miembroId && x.CanalId == canalId, ct);
        if (m is null) return false;
        if (m.Clase == ClaseMiembroCanal.Interno) throw new InvalidOperationException("Solo se pueden quitar residentes y proveedores.");
        var canal = await _db.Canales.FirstAsync(c => c.Id == canalId, ct);
        _db.CanalMiembros.Remove(m);   // las lecturas por hilo caen en cascada; su enlace deja de abrir (el token busca al miembro)
        var hito = Hito(canalId, $"{m.Nombre} sali\u00f3 del canal (ya no recibe ni escribe por {(m.Via == ViaCanal.WhatsApp ? "WhatsApp" : "enlace")})", "fi-rr-user-remove");
        hito.Hilo = canal.Tipo == TipoCanal.Consulta && !string.IsNullOrEmpty(m.RegistroScope) ? m.RegistroScope : CanalMensaje.HiloGeneral;
        _db.CanalMensajes.Add(hito);
        if (!await _db.CanalMiembros.AnyAsync(x => x.CanalId == canalId && x.Id != m.Id && x.Clase != ClaseMiembroCanal.Interno, ct))
            canal.Puente = PuenteCanal.Ninguno;
        await _db.SaveChangesAsync(ct);
        canal.UltimoMensajeAt = hito.CreatedAt;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private string EnlaceDe(Guid tenantId, Guid canalId, Guid miembroId)
    {
        if (_enlace is null) throw new InvalidOperationException("El enlace personal no est\u00e1 disponible.");
        return $"/publico/canal/{tenantId}/{_enlace.Emitir(tenantId, canalId, miembroId)}";
    }

    /// <summary>Hay externos por WhatsApp que deben recibir un mensaje de este hilo (Caso: todos; Inteligente: los del registro).</summary>
    internal static async Task<bool> HayExternosWhatsAppAsync(Propia.Infrastructure.Persistence.PropiaDbContext db, Canal canal, string hilo, CancellationToken ct)
    {
        if (canal.Tipo == TipoCanal.Tema) return false;
        if (canal.Tipo == TipoCanal.Consulta && hilo == CanalMensaje.HiloGeneral) return false;
        return await db.CanalMiembros.AnyAsync(m => m.CanalId == canal.Id && m.Clase != ClaseMiembroCanal.Interno
            && m.Via == ViaCanal.WhatsApp && m.Telefono != null
            && (canal.Tipo != TipoCanal.Consulta || m.RegistroScope == hilo), ct);
    }

    // =============================== Externos ligados a los registros ===============================

    private async Task<List<Externo>> ExternosDelCanalAsync(Canal canal, CancellationToken ct)
    {
        List<(Guid Id, string Codigo)> regs;
        if (canal.Tipo == TipoCanal.Caso && canal.AnclaModulo is { } am && canal.AnclaRegistroId is { } ar)
            regs = (await RegistrosAsync(am, null, ar, ct)).Select(r => (r.Id, r.Codigo)).ToList();
        else if (canal.Tipo == TipoCanal.Consulta)
            regs = (await RegistrosFuenteAsync(canal, null, ct)).Select(r => (r.Id, r.Codigo)).ToList();
        else return new List<Externo>();
        if (regs.Count == 0) return new List<Externo>();

        var ids = regs.Select(r => r.Id).ToList();
        var codigo = regs.ToDictionary(r => r.Id, r => r.Codigo);
        var r = new List<Externo>();
        switch (canal.AnclaModulo)
        {
            case CanalModuloAncla.Pqrsd:
                foreach (var x in await _db.PqrsdExpedientes.AsNoTracking().Where(e => ids.Contains(e.Id) && e.RadicadorPersonaId != Guid.Empty && !e.IdentidadReservada)
                             .Select(e => new { e.Id, e.RadicadorPersonaId }).ToListAsync(ct))
                    r.Add(new Externo(EntidadPersona, x.RadicadorPersonaId, ClaseMiembroCanal.Residente, $"Radic\u00f3 {codigo[x.Id]}", x.Id, codigo[x.Id]));
                break;
            case CanalModuloAncla.Contrato:
                foreach (var x in await _db.ContratosServicio.AsNoTracking().Where(c => ids.Contains(c.Id))
                             .Select(c => new { c.Id, c.ProveedorPersonaId, c.ProveedorEmpresaId }).ToListAsync(ct))
                {
                    if (x.ProveedorPersonaId is Guid p) r.Add(new Externo(EntidadPersona, p, ClaseMiembroCanal.Proveedor, $"Proveedor \u00b7 contrato {codigo[x.Id]}", x.Id, codigo[x.Id]));
                    if (x.ProveedorEmpresaId is Guid e) r.Add(new Externo(EntidadEmpresa, e, ClaseMiembroCanal.Proveedor, $"Proveedor \u00b7 contrato {codigo[x.Id]}", x.Id, codigo[x.Id]));
                }
                break;
            case CanalModuloAncla.Equipo:
                {
                    var interv = await _db.MantenimientoIntervenciones.AsNoTracking()
                        .Where(i => i.ActivoTipo == TipoActivoMantenimiento.Equipo && ids.Contains(i.ActivoId) && i.ProveedorId != null)
                        .Select(i => new { i.ActivoId, Prov = i.ProveedorId!.Value }).Distinct().ToListAsync(ct);
                    foreach (var x in interv)
                        r.Add(new Externo(EntidadPersona, x.Prov, ClaseMiembroCanal.Proveedor, $"Proveedor \u00b7 {codigo[x.ActivoId]}", x.ActivoId, codigo[x.ActivoId]));
                    var fact = await _db.EquipoFacturas.AsNoTracking().Where(f => ids.Contains(f.EquipoActivoId))
                        .Select(f => new { f.EquipoActivoId, f.ProveedorPersonaId, f.ProveedorEmpresaId }).Distinct().ToListAsync(ct);
                    foreach (var x in fact)
                    {
                        if (x.ProveedorPersonaId is Guid p) r.Add(new Externo(EntidadPersona, p, ClaseMiembroCanal.Proveedor, $"Proveedor \u00b7 {codigo[x.EquipoActivoId]}", x.EquipoActivoId, codigo[x.EquipoActivoId]));
                        if (x.ProveedorEmpresaId is Guid e) r.Add(new Externo(EntidadEmpresa, e, ClaseMiembroCanal.Proveedor, $"Proveedor \u00b7 {codigo[x.EquipoActivoId]}", x.EquipoActivoId, codigo[x.EquipoActivoId]));
                    }
                    // Programaciones del equipo: ProveedorId puede ser persona o empresa del directorio.
                    var prog = await _db.ProgramacionTareas.AsNoTracking()
                        .Where(p => p.ModuloOrigenCodigo == "equipo" && p.EntidadOrigenId != null && ids.Contains(p.EntidadOrigenId.Value) && p.ProveedorId != null)
                        .Select(p => new { Equipo = p.EntidadOrigenId!.Value, Prov = p.ProveedorId!.Value }).Distinct().ToListAsync(ct);
                    if (prog.Count > 0)
                    {
                        var provIds = prog.Select(p => p.Prov).Distinct().ToList();
                        var esPersona = (await _db.Personas.AsNoTracking().Where(p => provIds.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct)).ToHashSet();
                        foreach (var x in prog)
                            r.Add(new Externo(esPersona.Contains(x.Prov) ? EntidadPersona : EntidadEmpresa, x.Prov, ClaseMiembroCanal.Proveedor,
                                $"Proveedor \u00b7 {codigo[x.Equipo]}", x.Equipo, codigo[x.Equipo]));
                    }
                    break;
                }
        }
        return r.GroupBy(e => (e.Tipo, e.Id, e.RegistroId)).Select(g => g.First()).ToList();
    }

    private sealed record DatosEntidad(string Nombre, string? Telefono);

    /// <summary>Nombre y telefono (de la ficha o, si falta, del contacto WhatsApp/Telefono activo del directorio).</summary>
    private async Task<Dictionary<(string, Guid), DatosEntidad>> DatosEntidadesAsync(IReadOnlyList<(string Tipo, Guid Id)> ents, CancellationToken ct)
    {
        var r = new Dictionary<(string, Guid), DatosEntidad>();
        var pIds = ents.Where(e => e.Tipo == EntidadPersona).Select(e => e.Id).ToList();
        var eIds = ents.Where(e => e.Tipo == EntidadEmpresa).Select(e => e.Id).ToList();
        var todos = pIds.Concat(eIds).ToList();
        var contactos = (await _db.DirectorioContactos.AsNoTracking()
                .Where(c => todos.Contains(c.EntidadId) && c.Activo && (c.Tipo == TipoContacto.Whatsapp || c.Tipo == TipoContacto.Telefono))
                .Select(c => new { c.EntidadId, c.Tipo, c.EsPrincipal, c.Valor }).ToListAsync(ct))
            .GroupBy(c => c.EntidadId)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Tipo == TipoContacto.Whatsapp ? 0 : 1).ThenByDescending(c => c.EsPrincipal)
                .Select(c => CanalTelefono.Normalizar(c.Valor)).FirstOrDefault(t => t != null));
        foreach (var p in await _db.Personas.AsNoTracking().Where(p => pIds.Contains(p.Id)).Select(p => new { p.Id, p.Nombres, p.Apellidos, p.Telefono }).ToListAsync(ct))
            r[(EntidadPersona, p.Id)] = new DatosEntidad($"{p.Nombres} {p.Apellidos}".Trim(),
                contactos.GetValueOrDefault(p.Id) ?? CanalTelefono.Normalizar(p.Telefono));
        foreach (var e in await _db.Empresas.AsNoTracking().Where(e => eIds.Contains(e.Id)).Select(e => new { e.Id, e.RazonSocial, e.NombreComercial, e.Telefono }).ToListAsync(ct))
            r[(EntidadEmpresa, e.Id)] = new DatosEntidad(string.IsNullOrWhiteSpace(e.NombreComercial) ? e.RazonSocial : e.NombreComercial!,
                contactos.GetValueOrDefault(e.Id) ?? CanalTelefono.Normalizar(e.Telefono));
        return r;
    }
}
