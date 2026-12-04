using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.MiCopropiedad;

// Particion de MiCopropiedadService extraida por area tematica (mismo comportamiento,
// clase parcial: comparte _db/_tenant/_blob/_seed/_dir del constructor principal).
public partial class MiCopropiedadService
{
    // Seccion 4 Gobierno + Seccion 5 Servicios/Contratos (expedientes, campos EAV, etapas de flujo).
    // ----------------------------- Seccion 4: Gobierno -----------------------------

    public async Task<IReadOnlyList<MiembroConsejoDto>> ListMiembrosConsejoAsync(CancellationToken ct)
    {
        return await _db.MiembrosConsejo
            .AsNoTracking()
            .Include(m => m.Persona)
            .OrderBy(m => m.Cargo)
            .Select(m => new MiembroConsejoDto(
                m.Id, m.PersonaId,
                m.Persona != null ? $"{m.Persona.Nombres} {m.Persona.Apellidos}" : "Sin asignar",
                m.Cargo, m.FechaInicio, m.FechaFin, m.Activo))
            .ToListAsync(ct);
    }

    public async Task<MiembroConsejoDto> AgregarMiembroConsejoAsync(AgregarMiembroConsejoRequest req, CancellationToken ct)
    {
        var persona = await _db.Personas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == req.PersonaId, ct);
        if (persona is null) throw new InvalidOperationException("Persona no encontrada en el Directorio.");

        // Regla: solo puede haber 1 miembro activo por cargo (excepto Vocal y Suplente)
        if (req.Cargo != CargoConsejo.Vocal && req.Cargo != CargoConsejo.Suplente)
        {
            var existe = await _db.MiembrosConsejo.AnyAsync(m => m.Cargo == req.Cargo && m.Activo, ct);
            if (existe) throw new InvalidOperationException($"Ya existe un miembro activo con cargo {req.Cargo}. Desactivalo primero.");
        }

        var m = new MiembroConsejo
        {
            PersonaId = req.PersonaId,
            Cargo = req.Cargo,
            FechaInicio = req.FechaInicio,
            FechaFin = req.FechaFin,
            Activo = true
        };
        _db.MiembrosConsejo.Add(m);
        await _db.SaveChangesAsync(ct);
        return new MiembroConsejoDto(m.Id, m.PersonaId,
            $"{persona.Nombres} {persona.Apellidos}",
            m.Cargo, m.FechaInicio, m.FechaFin, m.Activo);
    }

    public async Task<bool> DesactivarMiembroConsejoAsync(Guid miembroId, CancellationToken ct)
    {
        var m = await _db.MiembrosConsejo.FirstOrDefaultAsync(x => x.Id == miembroId, ct);
        if (m is null) return false;
        m.Activo = false;
        m.FechaFin = DateOnly.FromDateTime(DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ----------------------------- Seccion 5: Servicios -----------------------------

    public async Task<IReadOnlyList<ContratoServicioDto>> ListContratosAsync(CancellationToken ct)
    {
        await AsegurarEtapasBaseAsync(ct);
        await AnclarContratosSinEtapaAsync(ct);
        var contratos = await _db.ContratosServicio
            .AsNoTracking()
            .Include(x => x.Adjuntos)
            .OrderBy(c => c.Tipo)
            .ToListAsync(ct);
        var ids = contratos.Select(c => c.Id).ToList();
        var valores = await _db.ContratoCampoValores.AsNoTracking()
            .Where(v => ids.Contains(v.ContratoId))
            .ToListAsync(ct);
        var porContrato = valores.GroupBy(v => v.ContratoId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ContratoCampoValorDto>)g
                .Select(v => new ContratoCampoValorDto(v.ContratoCampoId, v.Valor)).ToList());
        // Campos Formula: se calculan por contrato (cd: de sus valores + sistema inicio/fin/valortotal/valor/
        // cuotas/dias) y se agregan a CamposValores (de ahi los lee la tabla).
        var formulaDefsContrato = await _db.ContratoCampos.AsNoTracking().Where(d => d.Activo && d.Tipo == TipoCampoTablero.Formula)
            .Select(d => new { d.Id, d.Opciones }).ToListAsync(ct);
        if (formulaDefsContrato.Count > 0)
        {
            porContrato = contratos.ToDictionary(c => c.Id, c =>
            {
                var lista = porContrato.TryGetValue(c.Id, out var bv) ? bv.ToList() : new List<ContratoCampoValorDto>();
                var cd = (IReadOnlyDictionary<Guid, string?>)lista.ToDictionary(v => v.CampoId, v => v.Valor);
                var sistema = (IReadOnlyDictionary<string, decimal?>)new Dictionary<string, decimal?>(StringComparer.Ordinal)
                {
                    ["inicio"] = c.FechaInicio.DayNumber,
                    ["fin"] = c.FechaFin?.DayNumber,
                    ["valortotal"] = c.ValorTotal,
                    ["valor"] = c.ValorMensual,
                    ["cuotas"] = c.FormaPagoCuotas,
                    ["dias"] = c.DiasAnticipacionAlerta,
                };
                foreach (var fd in formulaDefsContrato)
                {
                    var txt = ComputarFormulaPropiaUno(fd.Opciones, cd, sistema);
                    if (txt is not null) lista.Add(new ContratoCampoValorDto(fd.Id, txt));
                }
                return (IReadOnlyList<ContratoCampoValorDto>)lista;
            });
        }

        // "Asociado a": resolver nombres de equipos/zonas referenciados, en batch.
        var equipoIds = contratos.Where(c => c.AsociadoTipo == TipoActivoMantenimiento.Equipo && c.AsociadoId.HasValue).Select(c => c.AsociadoId!.Value).Distinct().ToList();
        var zonaIds = contratos.Where(c => c.AsociadoTipo == TipoActivoMantenimiento.ZonaComun && c.AsociadoId.HasValue).Select(c => c.AsociadoId!.Value).Distinct().ToList();
        var equipoNombres = equipoIds.Count == 0 ? new() : await _db.EquiposActivos.AsNoTracking().Where(e => equipoIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Nombre, ct);
        var zonaNombres = zonaIds.Count == 0 ? new() : await _db.ZonasComunes.AsNoTracking().Where(z => zonaIds.Contains(z.Id)).ToDictionaryAsync(z => z.Id, z => z.Nombre, ct);
        string? AsocNombre(ContratoServicio c) => c.AsociadoId is not { } id ? null
            : c.AsociadoTipo == TipoActivoMantenimiento.Equipo ? equipoNombres.GetValueOrDefault(id)
            : c.AsociadoTipo == TipoActivoMantenimiento.ZonaComun ? zonaNombres.GetValueOrDefault(id)
            : null;

        // Contratista vivo (spec 2.3 secc. 5): si el contrato esta amarrado a un tercero del Directorio, nombre,
        // NIT y contacto se leen de ahi (el snapshot solo queda para los contratos viejos cargados a mano).
        var vivos = await TercerosVivosAsync(
            contratos.Where(c => c.ProveedorPersonaId.HasValue).Select(c => c.ProveedorPersonaId!.Value),
            contratos.Where(c => c.ProveedorEmpresaId.HasValue).Select(c => c.ProveedorEmpresaId!.Value), ct);

        return contratos.Select(c => ToContratoDto(c, porContrato.GetValueOrDefault(c.Id), AsocNombre(c),
            vivos.GetValueOrDefault(c.ProveedorEmpresaId ?? c.ProveedorPersonaId ?? Guid.Empty))).ToList();
    }

    // ---- Contratista vivo: datos del tercero del Directorio (solo si esta vinculado a ESTA copropiedad) ----
    private sealed record TerceroVivo(string Nombre, string? Documento, string? Telefono, string? Correo, string? Direccion);

    private async Task<Dictionary<Guid, TerceroVivo>> TercerosVivosAsync(
        IEnumerable<Guid> personaIds, IEnumerable<Guid> empresaIds, CancellationToken ct)
    {
        var res = new Dictionary<Guid, TerceroVivo>();
        var pids = personaIds.Distinct().ToList();
        var eids = empresaIds.Distinct().ToList();
        // Persona y Empresa son GLOBALES: el vinculo del Directorio (query filter de tenant) dice si el
        // tercero pertenece a la copropiedad; sin vinculo no se exponen sus datos.
        if (pids.Count > 0)
        {
            var ok = await _db.DirectorioVinculos.AsNoTracking()
                .Where(v => v.EntidadTipo == EntidadDirectorio.Persona && pids.Contains(v.EntidadId))
                .Select(v => v.EntidadId).Distinct().ToListAsync(ct);
            var ps = await _db.Personas.AsNoTracking().Where(x => ok.Contains(x.Id))
                .Select(x => new { x.Id, x.Nombres, x.Apellidos, x.Documento, x.Telefono, x.Email }).ToListAsync(ct);
            foreach (var x in ps)
                res[x.Id] = new TerceroVivo((x.Nombres + " " + x.Apellidos).Trim(), x.Documento, x.Telefono, x.Email, null);
        }
        if (eids.Count > 0)
        {
            var ok = await _db.DirectorioVinculos.AsNoTracking()
                .Where(v => v.EntidadTipo == EntidadDirectorio.Empresa && eids.Contains(v.EntidadId))
                .Select(v => v.EntidadId).Distinct().ToListAsync(ct);
            var es = await _db.Empresas.AsNoTracking().Where(x => ok.Contains(x.Id))
                .Select(x => new { x.Id, x.RazonSocial, x.Nit, x.DigitoVerificacion, x.Telefono, x.Email, x.Direccion }).ToListAsync(ct);
            foreach (var x in es)
                res[x.Id] = new TerceroVivo(x.RazonSocial,
                    string.IsNullOrWhiteSpace(x.Nit) ? null : string.IsNullOrWhiteSpace(x.DigitoVerificacion) ? x.Nit : x.Nit + "-" + x.DigitoVerificacion,
                    x.Telefono, x.Email, x.Direccion);
        }
        return res;
    }

    private async Task<TerceroVivo?> TerceroVivoAsync(Guid? personaId, Guid? empresaId, CancellationToken ct)
    {
        if (personaId is null && empresaId is null) return null;
        var d = await TercerosVivosAsync(personaId is { } p ? new[] { p } : Array.Empty<Guid>(),
            empresaId is { } e ? new[] { e } : Array.Empty<Guid>(), ct);
        return d.GetValueOrDefault(empresaId ?? personaId!.Value);
    }

    // NIT que llega del cliente: el buscador del Directorio entrega el documento ENMASCARADO (****1234) por
    // privacidad; eso no es un NIT, se trata como "no enviado" y se resuelve con el tercero.
    private static bool NitEnmascarado(string? nit) => nit is not null && nit.Contains('*');

    // Contratos sin etapa (creados antes de que el formulario y la IA la asignaran): a "Activo" si existe,
    // si no a la primera etapa. Idempotente y barato (solo escribe si hay alguno).
    private async Task AnclarContratosSinEtapaAsync(CancellationToken ct)
    {
        if (!await _db.ContratosServicio.AnyAsync(c => c.EtapaId == null, ct)) return;
        var etapas = await _db.ContratoEtapas.AsNoTracking().OrderBy(e => e.Orden).Select(e => new { e.Id, e.Nombre }).ToListAsync(ct);
        if (etapas.Count == 0) return;
        var destino = (etapas.FirstOrDefault(e => e.Nombre == "Activo") ?? etapas[0]).Id;
        await _db.ContratosServicio.Where(c => c.EtapaId == null)
            .ExecuteUpdateAsync(x => x.SetProperty(c => c.EtapaId, destino), ct);
    }

    /// <summary>RN-15: el contrato entra en aviso cuando faltan <paramref name="diasAnticipacion"/> dias o menos
    /// para la fecha de finalizacion, o ya vencio. 0 dias = el usuario apago el aviso anticipado (solo avisa al
    /// vencer). Un contrato Cancelado nunca alerta. El semaforo (color) sigue por % de vigencia.</summary>
    public static bool ContratoEnAviso(EstadoContrato estado, DateOnly? fin, int diasAnticipacion, DateOnly hoy)
    {
        if (estado == EstadoContrato.Cancelado || fin is not { } f) return false;
        var dias = f.DayNumber - hoy.DayNumber;
        return dias < 0 || (diasAnticipacion > 0 && dias <= diasAnticipacion);
    }

    // ----------------------------- K-01: validacion de contrato -----------------------------

    /// <summary>
    /// K-01: reglas de negocio de un contrato, compartidas por crear y actualizar. Antes la unica
    /// validacion era "proveedor obligatorio", asi que el API aceptaba y guardaba contratos
    /// imposibles: fecha fin anterior al inicio, valores negativos, NIT con letras, cuotas en cero.
    ///
    /// Se valida el ESTADO RESULTANTE (no el request suelto): al actualizar, el PUT es un MERGE, asi
    /// que una fecha fin que llega sola tiene que compararse contra la fecha inicio YA guardada.
    /// Lanza InvalidOperationException con mensaje en espanol; el controller lo mapea a 400.
    /// </summary>
    private async Task ValidarContratoAsync(
        string? proveedor, DateOnly fechaInicio, DateOnly? fechaFin,
        decimal? valorMensual, decimal? valorTotal, int? formaPagoCuotas, bool pagoMensual,
        int diasAnticipacionAlerta, string? nitProveedor, string? numeroContrato,
        Guid? contratoIdActual, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(proveedor))
            throw new InvalidOperationException("El proveedor es obligatorio.");

        if (fechaFin is { } fin && fin < fechaInicio)
            throw new InvalidOperationException(
                $"La fecha de fin ({fin:dd/MM/yyyy}) no puede ser anterior a la de inicio ({fechaInicio:dd/MM/yyyy}).");

        if (valorMensual is { } vm && vm < 0)
            throw new InvalidOperationException("El valor mensual no puede ser negativo.");

        if (valorTotal is { } vt && vt < 0)
            throw new InvalidOperationException("El valor total no puede ser negativo.");

        // Si no se paga mes a mes, el contrato se reparte en cuotas: al menos una.
        if (!pagoMensual && formaPagoCuotas is { } cuotas && cuotas < 1)
            throw new InvalidOperationException("El numero de cuotas debe ser al menos 1.");

        // 0 = aviso anticipado apagado ("Avisar antes del vencimiento" sin marcar).
        if (diasAnticipacionAlerta < 0 || diasAnticipacionAlerta > 365)
            throw new InvalidOperationException("Los dias de anticipacion de la alerta deben estar entre 1 y 365.");

        // Misma regla que el Directorio para el NIT de una empresa: se admiten puntos y guiones
        // como separadores, pero el resto tienen que ser digitos. Aqui es opcional.
        if (!string.IsNullOrWhiteSpace(nitProveedor) && !NitEnmascarado(nitProveedor))
        {
            var nitN = nitProveedor.Trim().Replace(".", "").Replace("-", "").Replace(" ", "");
            if (nitN.Length == 0 || !nitN.All(char.IsDigit))
                throw new InvalidOperationException("El NIT del proveedor debe contener solo digitos.");
        }

        // El numero de contrato, si se usa, identifica al contrato dentro de la copropiedad.
        // El filtro de tenant de EF ya acota la consulta a la copropiedad activa.
        var numero = string.IsNullOrWhiteSpace(numeroContrato) ? null : numeroContrato.Trim();
        if (numero is not null)
        {
            var repetido = await _db.ContratosServicio
                .AnyAsync(x => x.NumeroContrato == numero
                               && (contratoIdActual == null || x.Id != contratoIdActual), ct);
            if (repetido)
                throw new InvalidOperationException($"Ya existe un contrato con el numero '{numero}' en esta copropiedad.");
        }
    }

    public async Task<ContratoServicioDto> CrearContratoAsync(CrearContratoServicioRequest req, CancellationToken ct)
    {
        var diasAlta = req.AvisarVencimiento == false ? 0 : req.DiasAnticipacionAlerta <= 0 ? 30 : req.DiasAnticipacionAlerta;
        // Contratista del Directorio: el NIT y el contacto salen del tercero (el buscador los trae enmascarados).
        var vivo = await TerceroVivoAsync(req.ProveedorPersonaId, req.ProveedorEmpresaId, ct);
        var nitAlta = NitEnmascarado(req.NitProveedor) || string.IsNullOrWhiteSpace(req.NitProveedor) ? vivo?.Documento : req.NitProveedor;
        var provAlta = string.IsNullOrWhiteSpace(req.Proveedor) ? vivo?.Nombre ?? "" : req.Proveedor.Trim();
        await ValidarContratoAsync(
            provAlta, req.FechaInicio, req.FechaFin, req.ValorMensual, req.ValorTotal,
            req.FormaPagoCuotas, req.PagoMensual, diasAlta,
            nitAlta, req.NumeroContrato, null, ct);
        // Etapa: la pedida (si existe) o la primera activa; sin esto el contrato no aparecia en Tarjetas.
        await AsegurarEtapasBaseAsync(ct);
        Guid? etapaAlta = req.EtapaId is { } eid && await _db.ContratoEtapas.AnyAsync(e => e.Id == eid, ct) ? eid
            : await _db.ContratoEtapas.Where(e => e.Activo).OrderBy(e => e.Orden).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        var tipoTxt = string.IsNullOrWhiteSpace(req.TipoServicioTexto) ? null : req.TipoServicioTexto.Trim();
        var c = new ContratoServicio
        {
            // El enum sigue al texto elegido (antes el formulario mandaba "Seguridad" sin que nadie lo eligiera).
            Tipo = tipoTxt is null ? req.Tipo : ContratoCamposSistema.TipoServicioDesdeTexto(tipoTxt),
            EtapaId = etapaAlta,
            ProveedorPersonaId = req.ProveedorPersonaId,
            ProveedorEmpresaId = req.ProveedorEmpresaId,
            Proveedor = provAlta,
            // NIT siempre sin puntos ni espacios (a mano o desde el Agente Documental): "900.456.789-1" -> "900456789-1".
            NitProveedor = Application.Documentos.NormalizadorDocumental.Nit(nitAlta),
            ContactoPersonaId = req.ContactoPersonaId,
            Contacto = req.Contacto,
            TelefonoContratista = string.IsNullOrWhiteSpace(req.TelefonoContratista) ? vivo?.Telefono : req.TelefonoContratista,
            CorreoContratista = string.IsNullOrWhiteSpace(req.CorreoContratista) ? vivo?.Correo : req.CorreoContratista,
            DireccionContratista = string.IsNullOrWhiteSpace(req.DireccionContratista) ? vivo?.Direccion : req.DireccionContratista,
            RepresentanteLegal = string.IsNullOrWhiteSpace(req.RepresentanteLegal) ? null : req.RepresentanteLegal.Trim(),
            Ciudad = string.IsNullOrWhiteSpace(req.Ciudad) ? null : req.Ciudad.Trim(),
            FechaInicio = req.FechaInicio,
            FechaFin = req.FechaFin,
            ValorMensual = req.ValorMensual,
            Observaciones = req.Observaciones,
            DiasAnticipacionAlerta = diasAlta,
            RenovacionAutomatica = req.RenovacionAutomatica,
            ServicioId = req.ServicioId,
            CuentaServicioPublicoId = await CuentaServicioPublicoValidaAsync(req.CuentaServicioPublicoId, ct),
            ExpedienteId = req.ExpedienteId,
            ProyectoTareaId = req.ProyectoTareaId,
            // ----- Campos del pedido de Contratos (Ola 1) -----
            NumeroContrato = string.IsNullOrWhiteSpace(req.NumeroContrato) ? null : req.NumeroContrato.Trim(),
            TipoContrato = string.IsNullOrWhiteSpace(req.TipoContrato) ? null : req.TipoContrato.Trim(),
            Categoria = string.IsNullOrWhiteSpace(req.Categoria) ? null : req.Categoria.Trim(),
            ValorTotal = req.ValorTotal,
            FormaPago = string.IsNullOrWhiteSpace(req.FormaPago) ? null : req.FormaPago.Trim(),
            FormaPagoCuotas = req.FormaPagoCuotas,
            PagoMensual = req.PagoMensual,
            TipoServicioTexto = tipoTxt,
            AsociadoTipo = req.AsociadoTipo,
            AsociadoId = req.AsociadoId
        };
        // Estado inicial declarado (Vigente por defecto; Vencido se deriva por fecha).
        c.Estado = EstadoContrato.Vigente;
        _db.ContratosServicio.Add(c);
        await _db.SaveChangesAsync(ct);
        // La columna tiene HasDefaultValue(30): en el INSERT EF no envia el 0 (es el valor CLR por defecto) y la
        // base pone 30. Con el aviso apagado (0) se fija con un UPDATE (sin tocar el modelo ni migrar).
        if (diasAlta == 0 && c.DiasAnticipacionAlerta != 0)
        {
            c.DiasAnticipacionAlerta = 0;
            await _db.SaveChangesAsync(ct);
        }
        // K-04: bitacora con los datos clave del alta, no solo "creado".
        var altaNum = string.IsNullOrWhiteSpace(c.NumeroContrato) ? "" : $" (n\u00famero {c.NumeroContrato})";
        var altaFin = c.FechaFin.HasValue ? $" a {FfFecha(c.FechaFin)}" : "";
        await RegistrarBitacoraAsync("Contrato",
            $"Contrato con '{c.Proveedor}'{altaNum} creado, vigencia {FfFecha(c.FechaInicio)}{altaFin}.", ct, c.Id);
        return ToContratoDto(c, null, null, vivo);
    }

    public async Task<bool> ActualizarContratoAsync(Guid contratoId, ActualizarContratoRequest req, CancellationToken ct)
    {
        var c = await _db.ContratosServicio.FirstOrDefaultAsync(x => x.Id == contratoId, ct);
        if (c is null) return false;

        // K-08/K-04: snapshot antes del MERGE, para detectar una prorroga (K-08) y registrar el
        // diff campo -> antes -> despues en la bitacora (K-04).
        var fechaInicioAntes = c.FechaInicio;
        var fechaFinAntes = c.FechaFin;
        var provAntes = c.Proveedor;
        var numAntes = c.NumeroContrato;
        var nitAntes = c.NitProveedor;
        var vmAntes = c.ValorMensual;
        var vtAntes = c.ValorTotal;
        var cuotasAntes = c.FormaPagoCuotas;
        var pagoAntes = c.PagoMensual;
        var estadoAntes = c.Estado;
        var catAntes = c.Categoria;
        var tcAntes = c.TipoContrato;
        var tipoAntes = c.Tipo;
        var renovAntes = c.RenovacionAutomatica;
        var obsAntes = c.Observaciones;
        var asocTipoAntes = c.AsociadoTipo;
        var asocIdAntes = c.AsociadoId;
        var diasAntes = c.DiasAnticipacionAlerta;
        var tsTxtAntes = c.TipoServicioTexto;
        var fpAntes = c.FormaPago;
        var repAntes = c.RepresentanteLegal;
        var ciudadAntes = c.Ciudad;

        // K-01: el PUT es un MERGE, asi que se valida el ESTADO RESULTANTE (lo que llega o, si no
        // llega, lo que ya estaba guardado). Validar solo el request dejaria pasar, por ejemplo,
        // una fecha fin suelta anterior a la fecha inicio que ya tiene el contrato.
        // Aviso anticipado: false = apagado (0 dias); true/null con dias > 0 = esos dias; null con dias <= 0 =
        // se conserva lo guardado (la tabla y la tool MCP reenvian el valor actual, que puede ser 0).
        var diasResultante = req.AvisarVencimiento == false ? 0
            : req.DiasAnticipacionAlerta > 0 ? req.DiasAnticipacionAlerta
            : req.AvisarVencimiento == true ? 30
            : c.DiasAnticipacionAlerta;
        var limpiar = new HashSet<string>(req.Limpiar ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        // Cambio de contratista desde la tabla: nombre, NIT y contacto salen del tercero nuevo.
        var vivoNuevo = req.ActualizarTercero ? await TerceroVivoAsync(req.ProveedorPersonaId, req.ProveedorEmpresaId, ct) : null;
        var nitPedido = req.NitProveedor is null || NitEnmascarado(req.NitProveedor) ? null : req.NitProveedor;
        var nitResultante = req.ActualizarTercero && vivoNuevo is not null ? vivoNuevo.Documento
            : nitPedido ?? c.NitProveedor;
        await ValidarContratoAsync(
            req.ActualizarTercero && vivoNuevo is not null ? vivoNuevo.Nombre
                : string.IsNullOrWhiteSpace(req.Proveedor) ? c.Proveedor : req.Proveedor,
            req.FechaInicio ?? c.FechaInicio,
            limpiar.Contains("fin") ? null : req.FechaFin ?? c.FechaFin,
            limpiar.Contains("valor") ? null : req.ValorMensual ?? c.ValorMensual,
            limpiar.Contains("valortotal") ? null : req.ValorTotal ?? c.ValorTotal,
            limpiar.Contains("cuotas") ? null : req.FormaPagoCuotas ?? c.FormaPagoCuotas,
            req.PagoMensual ?? c.PagoMensual,
            diasResultante,
            nitResultante,
            req.NumeroContrato is null ? c.NumeroContrato : req.NumeroContrato,
            c.Id, ct);

        // "Vencido" se deriva por fecha; el admin declara Vigente, En renovacion o Cancelado.
        c.Estado = req.Estado == EstadoContrato.Vencido ? EstadoContrato.Vigente : req.Estado;
        c.DiasAnticipacionAlerta = diasResultante;
        // MERGE de datos del contrato (solo lo provisto; conserva el resto). La tool MCP no manda estos.
        if (req.Tipo.HasValue) c.Tipo = req.Tipo.Value;
        if (!string.IsNullOrWhiteSpace(req.Proveedor)) c.Proveedor = req.Proveedor.Trim();
        if (nitPedido is not null) c.NitProveedor = Application.Documentos.NormalizadorDocumental.Nit(nitPedido);
        if (req.ActualizarTercero)
        {
            c.ProveedorPersonaId = req.ProveedorPersonaId;
            c.ProveedorEmpresaId = req.ProveedorEmpresaId;
            if (vivoNuevo is not null)
            {
                // Tercero nuevo: el snapshot se rehace con sus datos (antes quedaba el NIT del anterior).
                c.Proveedor = vivoNuevo.Nombre;
                c.NitProveedor = Application.Documentos.NormalizadorDocumental.Nit(vivoNuevo.Documento);
                c.TelefonoContratista = vivoNuevo.Telefono;
                c.CorreoContratista = vivoNuevo.Correo;
                c.DireccionContratista = vivoNuevo.Direccion;
            }
        }
        if (req.RepresentanteLegal is not null) c.RepresentanteLegal = string.IsNullOrWhiteSpace(req.RepresentanteLegal) ? null : req.RepresentanteLegal.Trim();
        if (req.Ciudad is not null) c.Ciudad = string.IsNullOrWhiteSpace(req.Ciudad) ? null : req.Ciudad.Trim();
        if (req.Contacto is not null) c.Contacto = string.IsNullOrWhiteSpace(req.Contacto) ? null : req.Contacto.Trim();
        if (req.TelefonoContratista is not null) c.TelefonoContratista = string.IsNullOrWhiteSpace(req.TelefonoContratista) ? null : req.TelefonoContratista.Trim();
        if (req.CorreoContratista is not null) c.CorreoContratista = string.IsNullOrWhiteSpace(req.CorreoContratista) ? null : req.CorreoContratista.Trim();
        if (req.DireccionContratista is not null) c.DireccionContratista = string.IsNullOrWhiteSpace(req.DireccionContratista) ? null : req.DireccionContratista.Trim();
        if (req.FechaInicio.HasValue) c.FechaInicio = req.FechaInicio.Value;
        if (req.FechaFin.HasValue) c.FechaFin = req.FechaFin.Value;
        if (limpiar.Contains("fin")) c.FechaFin = null;
        if (req.ValorMensual.HasValue) c.ValorMensual = req.ValorMensual.Value;
        if (limpiar.Contains("valor")) c.ValorMensual = null;
        if (req.Observaciones is not null) c.Observaciones = string.IsNullOrWhiteSpace(req.Observaciones) ? null : req.Observaciones.Trim();
        // ----- Campos del pedido de Contratos (Ola 1). MERGE: se aplican si vienen. -----
        if (req.NumeroContrato is not null) c.NumeroContrato = string.IsNullOrWhiteSpace(req.NumeroContrato) ? null : req.NumeroContrato.Trim();
        if (req.TipoContrato is not null) c.TipoContrato = string.IsNullOrWhiteSpace(req.TipoContrato) ? null : req.TipoContrato.Trim();
        if (req.Categoria is not null) c.Categoria = string.IsNullOrWhiteSpace(req.Categoria) ? null : req.Categoria.Trim();
        if (req.ValorTotal.HasValue) c.ValorTotal = req.ValorTotal.Value;
        if (limpiar.Contains("valortotal")) c.ValorTotal = null;
        if (req.FormaPago is not null) c.FormaPago = string.IsNullOrWhiteSpace(req.FormaPago) ? null : req.FormaPago.Trim();
        if (req.FormaPagoCuotas.HasValue) c.FormaPagoCuotas = req.FormaPagoCuotas.Value;
        if (limpiar.Contains("cuotas")) c.FormaPagoCuotas = null;
        if (req.PagoMensual.HasValue) c.PagoMensual = req.PagoMensual.Value;
        if (req.TipoServicioTexto is not null)
        {
            c.TipoServicioTexto = string.IsNullOrWhiteSpace(req.TipoServicioTexto) ? null : req.TipoServicioTexto.Trim();
            if (c.TipoServicioTexto is not null) c.Tipo = ContratoCamposSistema.TipoServicioDesdeTexto(c.TipoServicioTexto);
        }
        if (req.LimpiarAsociado) { c.AsociadoTipo = null; c.AsociadoId = null; }
        else if (req.AsociadoTipo.HasValue && req.AsociadoId.HasValue) { c.AsociadoTipo = req.AsociadoTipo.Value; c.AsociadoId = req.AsociadoId.Value; }
        // Vinculos: solo el editor de la pagina los toca (ActualizarVinculos=true). La tool MCP no.
        if (req.ActualizarVinculos)
        {
            c.RenovacionAutomatica = req.RenovacionAutomatica;
            c.ServicioId = req.ServicioId;
            c.CuentaServicioPublicoId = await CuentaServicioPublicoValidaAsync(req.CuentaServicioPublicoId, ct);
            c.ExpedienteId = req.ExpedienteId;
            c.ProyectoTareaId = req.ProyectoTareaId;
            // Tercero del Directorio (contratista): se persisten los FK del selector.
            c.ProveedorPersonaId = req.ProveedorPersonaId;
            c.ProveedorEmpresaId = req.ProveedorEmpresaId;
            c.ContactoPersonaId = req.ContactoPersonaId;
            // NIT vacio o enmascarado con tercero elegido: se toma el documento real del Directorio.
            if ((nitPedido is null || string.IsNullOrWhiteSpace(c.NitProveedor) || NitEnmascarado(c.NitProveedor))
                && await TerceroVivoAsync(c.ProveedorPersonaId, c.ProveedorEmpresaId, ct) is { Documento: { } docV })
                c.NitProveedor = Application.Documentos.NormalizadorDocumental.Nit(docV);
        }
        // K-08: si cambia la vigencia, reinicia el control de alerta para que el job vuelva a evaluar.
        // Sin esto un contrato en rojo que se prorroga a amarillo nunca vuelve a avisar (el job solo
        // resetea el contador al pasar a verde). Las polizas ya lo hacian (SegurosService.cs).
        if (c.FechaInicio != fechaInicioAntes || c.FechaFin != fechaFinAntes || c.DiasAnticipacionAlerta != diasAntes)
            c.AlertaVencimientoPctNotificado = null;

        // K-04: diff campo -> antes -> despues comparando el estado post-MERGE con el snapshot.
        var cambios = new List<string>();
        if (c.Proveedor != provAntes) cambios.Add($"proveedor: '{provAntes}' -> '{c.Proveedor}'");
        if (c.NumeroContrato != numAntes) cambios.Add($"n\u00famero: {FfTxt(numAntes)} -> {FfTxt(c.NumeroContrato)}");
        if (c.NitProveedor != nitAntes) cambios.Add($"NIT: {FfTxt(nitAntes)} -> {FfTxt(c.NitProveedor)}");
        if (c.FechaInicio != fechaInicioAntes) cambios.Add($"inicio: {FfFecha(fechaInicioAntes)} -> {FfFecha(c.FechaInicio)}");
        if (c.FechaFin != fechaFinAntes) cambios.Add($"fin: {FfFecha(fechaFinAntes)} -> {FfFecha(c.FechaFin)}");
        if (c.ValorMensual != vmAntes) cambios.Add($"valor mensual: {FfVal(vmAntes)} -> {FfVal(c.ValorMensual)}");
        if (c.ValorTotal != vtAntes) cambios.Add($"valor total: {FfVal(vtAntes)} -> {FfVal(c.ValorTotal)}");
        if (c.FormaPagoCuotas != cuotasAntes) cambios.Add($"cuotas: {FfEnum(cuotasAntes)} -> {FfEnum(c.FormaPagoCuotas)}");
        if (c.PagoMensual != pagoAntes) cambios.Add($"pago mensual: {FfBool(pagoAntes)} -> {FfBool(c.PagoMensual)}");
        if (c.Estado != estadoAntes) cambios.Add($"vigencia: {FfEstado(estadoAntes)} -> {FfEstado(c.Estado)}");
        if (!Equals(c.Categoria, catAntes)) cambios.Add($"categor\u00eda: {FfTxt(catAntes)} -> {FfTxt(c.Categoria)}");
        if (!Equals(c.TipoContrato, tcAntes)) cambios.Add($"tipo de contrato: {FfTxt(tcAntes)} -> {FfTxt(c.TipoContrato)}");
        if (c.Tipo != tipoAntes && Equals(c.TipoServicioTexto, tsTxtAntes)) cambios.Add($"tipo de servicio: {tipoAntes} -> {c.Tipo}");
        if (c.RenovacionAutomatica != renovAntes) cambios.Add($"renovaci\u00f3n autom\u00e1tica: {FfBool(renovAntes)} -> {FfBool(c.RenovacionAutomatica)}");
        if (c.AsociadoTipo != asocTipoAntes || c.AsociadoId != asocIdAntes) cambios.Add("asociado actualizado");
        if (c.Observaciones != obsAntes) cambios.Add("observaciones actualizadas");
        if (c.DiasAnticipacionAlerta != diasAntes) cambios.Add($"aviso de vencimiento: {FfDias(diasAntes)} -> {FfDias(c.DiasAnticipacionAlerta)}");
        if (!Equals(c.TipoServicioTexto, tsTxtAntes)) cambios.Add($"tipo de servicio: {FfTxt(tsTxtAntes)} -> {FfTxt(c.TipoServicioTexto)}");
        if (!Equals(c.FormaPago, fpAntes)) cambios.Add($"forma de pago: {FfTxt(fpAntes)} -> {FfTxt(c.FormaPago)}");
        if (!Equals(c.RepresentanteLegal, repAntes)) cambios.Add($"representante legal: {FfTxt(repAntes)} -> {FfTxt(c.RepresentanteLegal)}");
        if (!Equals(c.Ciudad, ciudadAntes)) cambios.Add($"ciudad: {FfTxt(ciudadAntes)} -> {FfTxt(c.Ciudad)}");

        await _db.SaveChangesAsync(ct);
        var detalle = cambios.Count == 0
            ? $"Contrato con '{c.Proveedor}' actualizado (sin cambios de datos)."
            : $"Contrato con '{c.Proveedor}' actualizado: {string.Join("; ", cambios)}.";
        await RegistrarBitacoraAsync("Contrato", detalle, ct, c.Id);
        return true;
    }

    /// <summary>Semaforo de vencimiento por % de dias totales (Ola 3): sin fecha fin = Ninguno;
    /// vencido = Rojo; &lt;=10% restante = Rojo; &lt;=20% = Amarillo; resto = Verde.</summary>
    public static SemaforoContrato CalcularSemaforoContrato(DateOnly inicio, DateOnly? fin, DateOnly hoy)
    {
        if (fin is not { } f) return SemaforoContrato.Ninguno;
        var restante = f.DayNumber - hoy.DayNumber;
        if (restante < 0) return SemaforoContrato.Rojo;                 // vencido
        var total = f.DayNumber - inicio.DayNumber;
        if (total <= 0) return SemaforoContrato.Rojo;                   // fin <= inicio: critico
        var pct = (double)restante / total;
        return pct <= 0.10 ? SemaforoContrato.Rojo
             : pct <= 0.20 ? SemaforoContrato.Amarillo
             : SemaforoContrato.Verde;
    }

    // K-04: helpers de formato para las lineas de bitacora (ASCII, cultura invariante).
    private static string FfFecha(DateOnly? d) => d.HasValue ? d.Value.ToString("dd/MM/yyyy") : "(sin fecha)";
    private static string FfVal(decimal? v) => v.HasValue ? v.Value.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) : "(vacio)";
    private static string FfTxt(string? t) => string.IsNullOrWhiteSpace(t) ? "(vacio)" : t;
    private static string FfBool(bool b) => b ? "s\u00ed" : "no";
    private static string FfEnum(object? e) => e?.ToString() ?? "(vacio)";
    private static string FfDias(int d) => d <= 0 ? "sin aviso anticipado" : $"{d} d\u00edas antes";
    // Vigencia en palabras para la bitacora (antes salia el nombre del enum: "EnRenovacion").
    private static string FfEstado(EstadoContrato e) => e switch
    {
        EstadoContrato.EnRenovacion => "En renovaci\u00f3n",
        EstadoContrato.Vencido => "Vencido",
        EstadoContrato.Cancelado => "Cancelado",
        _ => "Vigente"
    };

    private static ContratoServicioDto ToContratoDto(ContratoServicio c, IReadOnlyList<ContratoCampoValorDto>? valores = null,
        string? asociadoNombre = null, TerceroVivo? vivo = null)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        int? dias = c.FechaFin.HasValue ? c.FechaFin.Value.DayNumber - hoy.DayNumber : null;
        var cancelado = c.Estado == EstadoContrato.Cancelado;
        var estado = !cancelado && c.FechaFin.HasValue && c.FechaFin.Value < hoy ? EstadoContrato.Vencido : c.Estado;
        // Semaforo (color) por % de dias totales del contrato (Ola 3): 20% -> amarillo, 10% o vencido -> rojo.
        // La ALERTA sigue los dias de anticipacion del contrato (RN-15). Un cancelado no tiene ninguno.
        var semaforo = cancelado ? SemaforoContrato.Ninguno : CalcularSemaforoContrato(c.FechaInicio, c.FechaFin, hoy);
        var alerta = ContratoEnAviso(c.Estado, c.FechaFin, c.DiasAnticipacionAlerta, hoy);
        static string? Vivo(string? v, string? snap) => string.IsNullOrWhiteSpace(v) ? snap : v;
        return new ContratoServicioDto(c.Id, c.Tipo, Vivo(vivo?.Nombre, c.Proveedor)!,
            Vivo(Application.Documentos.NormalizadorDocumental.Nit(vivo?.Documento), c.NitProveedor), c.Contacto,
            c.FechaInicio, c.FechaFin, c.ValorMensual, c.Observaciones,
            estado, c.DiasAnticipacionAlerta, dias, alerta,
            c.RenovacionAutomatica, c.ServicioId, c.ExpedienteId, c.ProyectoTareaId,
            c.Adjuntos?.Count ?? 0, valores, c.EtapaId,
            c.NumeroContrato, c.TipoContrato, c.Categoria, c.ValorTotal, c.FormaPagoCuotas, c.PagoMensual,
            c.AsociadoTipo, c.AsociadoId, asociadoNombre,
            c.ProveedorPersonaId, c.ProveedorEmpresaId, c.ContactoPersonaId, semaforo,
            Vivo(vivo?.Telefono, c.TelefonoContratista), Vivo(vivo?.Correo, c.CorreoContratista), Vivo(vivo?.Direccion, c.DireccionContratista),
            c.FormaPago, c.TipoServicioTexto, c.RepresentanteLegal, c.Ciudad,
            c.CuentaServicioPublicoId);
    }

    // El servicio publico del contrato debe ser de la copropiedad actual (query filter); si no, se ignora.
    private async Task<Guid?> CuentaServicioPublicoValidaAsync(Guid? id, CancellationToken ct)
        => id is { } g && await _db.CuentasServicioPublico.AnyAsync(x => x.Id == g, ct) ? g : null;

    public async Task<bool> EliminarContratoAsync(Guid contratoId, CancellationToken ct)
    {
        var c = await _db.ContratosServicio.FirstOrDefaultAsync(x => x.Id == contratoId, ct);
        if (c is null) return false;
        // Limpiar los valores EAV del contrato (no hay cascade configurado).
        var valores = await _db.ContratoCampoValores.Where(v => v.ContratoId == contratoId).ToListAsync(ct);
        if (valores.Count > 0) _db.ContratoCampoValores.RemoveRange(valores);
        var vincs = await _db.ContratoExpedientes.Where(v => v.ContratoId == contratoId).ToListAsync(ct);
        if (vincs.Count > 0) _db.ContratoExpedientes.RemoveRange(vincs);
        var provElim = c.Proveedor;
        var numElim = c.NumeroContrato;
        var idElim = c.Id;
        _db.ContratosServicio.Remove(c);
        await _db.SaveChangesAsync(ct);
        // K-04: dejar rastro del borrado (antes no registraba nada).
        var elimNum = string.IsNullOrWhiteSpace(numElim) ? "" : $" (n\u00famero {numElim})";
        await RegistrarBitacoraAsync("Contrato", $"Contrato con '{provElim}'{elimNum} eliminado.", ct, idElim);
        return true;
    }

    // ---- Expedientes vinculados a un contrato (Ola 2: pestana Documentos) ----
    public async Task<IReadOnlyList<ContratoExpedienteDto>> ListExpedientesContratoAsync(Guid contratoId, CancellationToken ct)
    {
        // Dos queries (evita el Join entre DbSets con HasQueryFilter, que EF no traduce).
        var ids = await _db.ContratoExpedientes.AsNoTracking()
            .Where(v => v.ContratoId == contratoId)
            .Select(v => v.ExpedienteId)
            .ToListAsync(ct);
        if (ids.Count == 0) return Array.Empty<ContratoExpedienteDto>();
        return await _db.Folders.AsNoTracking()
            .Where(e => ids.Contains(e.Id))
            .OrderBy(e => e.Codigo).ThenBy(e => e.Nombre)
            .Select(e => new ContratoExpedienteDto(e.Id, e.Codigo ?? "", e.Nombre))
            .ToListAsync(ct);
    }

    public async Task<bool> VincularExpedienteContratoAsync(Guid contratoId, Guid expedienteId, CancellationToken ct)
    {
        if (!await _db.ContratosServicio.AnyAsync(c => c.Id == contratoId, ct)) return false;
        if (!await _db.Folders.AnyAsync(e => e.Id == expedienteId, ct)) return false;
        if (await _db.ContratoExpedientes.AnyAsync(v => v.ContratoId == contratoId && v.ExpedienteId == expedienteId, ct))
            return true;   // ya vinculado, idempotente
        _db.ContratoExpedientes.Add(new ContratoExpediente { ContratoId = contratoId, ExpedienteId = expedienteId });
        await _db.SaveChangesAsync(ct);
        var nom = await _db.Folders.Where(e => e.Id == expedienteId).Select(e => (e.Codigo ?? "") + " " + e.Nombre).FirstOrDefaultAsync(ct);
        await RegistrarBitacoraAsync("Contrato", $"Folder '{nom?.Trim()}' conectado al contrato.", ct, contratoId);
        return true;
    }

    public async Task<bool> DesvincularExpedienteContratoAsync(Guid contratoId, Guid expedienteId, CancellationToken ct)
    {
        var v = await _db.ContratoExpedientes.FirstOrDefaultAsync(x => x.ContratoId == contratoId && x.ExpedienteId == expedienteId, ct);
        if (v is null) return false;
        _db.ContratoExpedientes.Remove(v);
        await _db.SaveChangesAsync(ct);
        await RegistrarBitacoraAsync("Contrato", "Expediente desconectado del contrato.", ct, contratoId);
        return true;
    }

    // ---- Campos personalizados (EAV) de contratos ----
    public async Task<IReadOnlyList<ContratoCampoDto>> ListContratoCamposAsync(CancellationToken ct)
    {
        // Selector de Campos (Fase 1): solo definiciones ACTIVAS, igual que polizas (ListCamposAsync). El
        // componente compartido no distingue Activo; un campo soft-borrado (Activo=false) no debe reaparecer.
        return await _db.ContratoCampos.AsNoTracking()
            .Where(c => c.Activo)
            .OrderBy(c => c.Orden).ThenBy(c => c.Label)
            .Select(c => new ContratoCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.Descripcion, c.Activo))
            .ToListAsync(ct);
    }

    // ---- Fuentes de SISTEMA para las Formulas de contratos (estilo Equipos/Zonas; fechas -> DayNumber) ----
    private static readonly IReadOnlyDictionary<string, TipoCampoTablero> FuentesSistemaContrato =
        new Dictionary<string, TipoCampoTablero>(StringComparer.Ordinal)
        {
            ["inicio"] = TipoCampoTablero.Fecha,
            ["fin"] = TipoCampoTablero.Fecha,
            ["valortotal"] = TipoCampoTablero.Moneda,
            ["valor"] = TipoCampoTablero.Moneda,
            ["cuotas"] = TipoCampoTablero.Numero,
            ["dias"] = TipoCampoTablero.Numero,
        };

    // Opciones polimorfica: Formula (JSON validado contra campos propios cd: + sistema) o, para el resto, el
    // texto tal cual (Seleccion = lineas). Reusa el helper compartido de los partials de campos.
    private async Task<string?> OpcionesContratoAsync(TipoCampoTablero tipo, string? opciones, Guid? excluirId, CancellationToken ct)
    {
        if (tipo != TipoCampoTablero.Formula)
            return string.IsNullOrWhiteSpace(opciones) ? null : opciones.Trim();
        var defs = (await _db.ContratoCampos.AsNoTracking().Where(c => c.Activo && (excluirId == null || c.Id != excluirId))
            .Select(c => new { c.Id, c.Tipo }).ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Tipo);
        return PrepararOpcionesFormulaPropios(tipo, opciones, defs, FuentesSistemaContrato);
    }

    // Selector de Campos (Fase 1): valores en la forma estandar (espejo de ListTodosCamposValoresEquipoAsync
    // / ListCamposDinEquipoAsync). Proyecciones finas; la logica de campos no se duplica.
    public async Task<IReadOnlyList<ContratoCampoValorFlatDto>> ListTodosCamposValoresContratoAsync(CancellationToken ct)
    {
        var valores = await _db.ContratoCampoValores.AsNoTracking().Where(v => v.Valor != null && v.Valor != "")
            .Select(v => new { v.ContratoId, v.ContratoCampoId, v.Valor }).ToListAsync(ct);
        var res = valores.Select(v => new ContratoCampoValorFlatDto(v.ContratoId, v.ContratoCampoId, v.Valor)).ToList();
        var defs = await _db.ContratoCampos.AsNoTracking().Where(c => c.Activo).Select(d => new { d.Id, d.Tipo, d.Opciones }).ToListAsync(ct);
        if (defs.Any(d => d.Tipo == TipoCampoTablero.Formula))
        {
            var cs = await _db.ContratosServicio.AsNoTracking().Select(c => new
            {
                c.Id,
                c.FechaInicio,
                c.FechaFin,
                c.ValorTotal,
                c.ValorMensual,
                c.FormaPagoCuotas,
                c.DiasAnticipacionAlerta
            }).ToListAsync(ct);
            var ids = cs.Select(c => c.Id).ToList();
            var sistema = cs.ToDictionary(c => c.Id, c => (IReadOnlyDictionary<string, decimal?>)new Dictionary<string, decimal?>(StringComparer.Ordinal)
            {
                ["inicio"] = c.FechaInicio.DayNumber,
                ["fin"] = c.FechaFin?.DayNumber,
                ["valortotal"] = c.ValorTotal,
                ["valor"] = c.ValorMensual,
                ["cuotas"] = c.FormaPagoCuotas,
                ["dias"] = c.DiasAnticipacionAlerta,
            });
            var calc = ComputarFormulasPropiasFlat(
                defs.Select(d => (d.Id, d.Tipo, d.Opciones)).ToList(),
                valores.Select(v => (v.ContratoId, v.ContratoCampoId, v.Valor)).ToList(), ids, sistema);
            res.AddRange(calc.Select(c => new ContratoCampoValorFlatDto(c.RegistroId, c.DefId, c.Valor)));
        }
        return res;
    }

    public async Task<IReadOnlyList<ContratoCampoDinDto>> ListCamposDinContratoAsync(Guid contratoId, CancellationToken ct)
    {
        var defs = await _db.ContratoCampos.AsNoTracking().Where(c => c.Activo).OrderBy(d => d.Orden).ThenBy(d => d.Label).ToListAsync(ct);
        var vals = await _db.ContratoCampoValores.AsNoTracking().Where(v => v.ContratoId == contratoId).ToListAsync(ct);
        var dict = (IReadOnlyDictionary<Guid, string?>)vals.GroupBy(v => v.ContratoCampoId).ToDictionary(g => g.Key, g => g.First().Valor);
        IReadOnlyDictionary<string, decimal?>? sistema = null;
        if (defs.Any(d => d.Tipo == TipoCampoTablero.Formula))
        {
            var c = await _db.ContratosServicio.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contratoId, ct);
            if (c is not null) sistema = new Dictionary<string, decimal?>(StringComparer.Ordinal)
            {
                ["inicio"] = c.FechaInicio.DayNumber,
                ["fin"] = c.FechaFin?.DayNumber,
                ["valortotal"] = c.ValorTotal,
                ["valor"] = c.ValorMensual,
                ["cuotas"] = c.FormaPagoCuotas,
                ["dias"] = c.DiasAnticipacionAlerta,
            };
        }
        return defs.Select(d => new ContratoCampoDinDto(d.Id, d.Label, d.Orden,
            d.Tipo == TipoCampoTablero.Formula ? ComputarFormulaPropiaUno(d.Opciones, dict, sistema) : vals.FirstOrDefault(v => v.ContratoCampoId == d.Id)?.Valor,
            d.Tipo, d.Opciones)).ToList();
    }

    public async Task<ContratoCampoDto> CrearContratoCampoAsync(CrearContratoCampoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Label))
            throw new InvalidOperationException("El nombre del campo es obligatorio.");
        var maxOrden = await _db.ContratoCampos.AnyAsync(ct) ? await _db.ContratoCampos.MaxAsync(c => (int?)c.Orden, ct) ?? 0 : 0;
        var campo = new ContratoCampo
        {
            Label = req.Label.Trim(),
            Tipo = req.Tipo,
            Opciones = await OpcionesContratoAsync(req.Tipo, req.Opciones, null, ct),
            Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim(),
            Orden = maxOrden + 1,
            Activo = true
        };
        _db.ContratoCampos.Add(campo);
        await _db.SaveChangesAsync(ct);
        return new ContratoCampoDto(campo.Id, campo.Label, campo.Orden, campo.Tipo, campo.Opciones, campo.Descripcion, campo.Activo);
    }

    public async Task<bool> ActualizarContratoCampoAsync(Guid campoId, ActualizarContratoCampoRequest req, CancellationToken ct)
    {
        var campo = await _db.ContratoCampos.FirstOrDefaultAsync(c => c.Id == campoId, ct);
        if (campo is null) return false;
        // MERGE (PUT es MERGE, CLAUDE.md): el gestor propio manda la forma completa; el componente compartido
        // solo manda Label/Tipo/Opciones/Orden. Descripcion y Activo en null = "no enviado" -> se conservan
        // (asi el edit del componente no borra la descripcion ni oculta el campo con Activo=false).
        if (!string.IsNullOrWhiteSpace(req.Label)) campo.Label = req.Label.Trim();
        campo.Tipo = req.Tipo;
        campo.Opciones = await OpcionesContratoAsync(req.Tipo, req.Opciones, campoId, ct);
        campo.Orden = req.Orden;
        if (req.Descripcion is not null)
            campo.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        if (req.Activo is not null) campo.Activo = req.Activo.Value;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarContratoCampoAsync(Guid campoId, CancellationToken ct)
    {
        var campo = await _db.ContratoCampos.FirstOrDefaultAsync(c => c.Id == campoId, ct);
        if (campo is null) return false;
        // Borrado REAL (decision de Alex 2026-12-03): el aviso de doble confirmacion promete borrar la definicion
        // y todos sus valores de forma irreversible; antes solo se ocultaba (Activo=false) y los valores quedaban.
        var valores = await _db.ContratoCampoValores.Where(v => v.ContratoCampoId == campoId).ToListAsync(ct);
        if (valores.Count > 0) _db.ContratoCampoValores.RemoveRange(valores);
        _db.ContratoCampos.Remove(campo);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> GuardarContratoCampoValorAsync(Guid contratoId, Guid campoId, GuardarContratoCampoValorRequest req, CancellationToken ct)
    {
        var contrato = await _db.ContratosServicio.AnyAsync(c => c.Id == contratoId, ct);
        if (!contrato) return false;
        var campo = await _db.ContratoCampos.AnyAsync(c => c.Id == campoId, ct);
        if (!campo) return false;
        var val = string.IsNullOrWhiteSpace(req.Valor) ? null : req.Valor.Trim();
        var existente = await _db.ContratoCampoValores
            .FirstOrDefaultAsync(v => v.ContratoId == contratoId && v.ContratoCampoId == campoId, ct);
        if (existente is null)
        {
            if (val is null) return true;   // nada que guardar
            _db.ContratoCampoValores.Add(new ContratoCampoValor { ContratoId = contratoId, ContratoCampoId = campoId, Valor = val });
        }
        else if (val is null)
        {
            _db.ContratoCampoValores.Remove(existente);
        }
        else
        {
            existente.Valor = val;
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ---- Etapas de flujo (Kanban) de contratos ----
    // Siembra las 4 etapas base por copropiedad si no existen y ancla los contratos sin etapa a "Activo".
    private async Task AsegurarEtapasBaseAsync(CancellationToken ct)
    {
        if (await _db.ContratoEtapas.AnyAsync(ct)) return;
        var baseEtapas = new (string Nombre, string Color)[]
        {
            ("En tr\u00e1mite", "#3B82F6"),
            ("Pendiente aprobaci\u00f3n asamblea", "#F59E0B"),
            ("Activo", "#22C55E"),
            ("Terminado", "#6B7280"),
        };
        var creadas = new List<ContratoEtapa>();
        for (int i = 0; i < baseEtapas.Length; i++)
        {
            var e = new ContratoEtapa { Nombre = baseEtapas[i].Nombre, Color = baseEtapas[i].Color, Orden = i + 1 };
            _db.ContratoEtapas.Add(e);
            creadas.Add(e);
        }
        await _db.SaveChangesAsync(ct);
        // Contratos existentes sin etapa -> "Activo" (la tercera).
        var activo = creadas[2];
        await _db.ContratosServicio.Where(c => c.EtapaId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.EtapaId, activo.Id), ct);
    }

    public async Task<IReadOnlyList<ContratoEtapaDto>> ListContratoEtapasAsync(CancellationToken ct)
    {
        await AsegurarEtapasBaseAsync(ct);
        return await _db.ContratoEtapas.AsNoTracking()
            .OrderBy(e => e.Orden).ThenBy(e => e.Nombre)
            .Select(e => new ContratoEtapaDto(e.Id, e.Nombre, e.Orden, e.Color, e.Activo))
            .ToListAsync(ct);
    }

    public async Task<ContratoEtapaDto> CrearContratoEtapaAsync(CrearContratoEtapaRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre))
            throw new InvalidOperationException("El nombre de la etapa es obligatorio.");
        await AsegurarEtapasBaseAsync(ct);
        var maxOrden = await _db.ContratoEtapas.AnyAsync(ct) ? await _db.ContratoEtapas.MaxAsync(e => (int?)e.Orden, ct) ?? 0 : 0;
        var etapa = new ContratoEtapa { Nombre = req.Nombre.Trim(), Color = string.IsNullOrWhiteSpace(req.Color) ? null : req.Color.Trim(), Orden = maxOrden + 1 };
        _db.ContratoEtapas.Add(etapa);
        await _db.SaveChangesAsync(ct);
        return new ContratoEtapaDto(etapa.Id, etapa.Nombre, etapa.Orden, etapa.Color, etapa.Activo);
    }

    public async Task<bool> ActualizarContratoEtapaAsync(Guid etapaId, ActualizarContratoEtapaRequest req, CancellationToken ct)
    {
        var etapa = await _db.ContratoEtapas.FirstOrDefaultAsync(e => e.Id == etapaId, ct);
        if (etapa is null) return false;
        if (!string.IsNullOrWhiteSpace(req.Nombre)) etapa.Nombre = req.Nombre.Trim();
        etapa.Color = string.IsNullOrWhiteSpace(req.Color) ? null : req.Color.Trim();
        etapa.Activo = req.Activo;   // inactivar = ocultar de altas + atenuar en kanban (no borra)
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarContratoEtapaAsync(Guid etapaId, CancellationToken ct)
    {
        var etapa = await _db.ContratoEtapas.FirstOrDefaultAsync(e => e.Id == etapaId, ct);
        if (etapa is null) return false;
        // No permitir borrar la ultima etapa; reasignar los contratos a otra etapa antes de borrar.
        var otras = await _db.ContratoEtapas.Where(e => e.Id != etapaId).OrderBy(e => e.Orden).ToListAsync(ct);
        if (otras.Count == 0) return false;
        var destino = otras.First().Id;
        await _db.ContratosServicio.Where(c => c.EtapaId == etapaId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.EtapaId, destino), ct);
        _db.ContratoEtapas.Remove(etapa);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task ReordenarContratoEtapasAsync(ReordenarContratoEtapasRequest req, CancellationToken ct)
    {
        if (req.Orden is null || req.Orden.Count == 0) return;
        var etapas = await _db.ContratoEtapas.ToListAsync(ct);
        for (int i = 0; i < req.Orden.Count; i++)
        {
            var e = etapas.FirstOrDefault(x => x.Id == req.Orden[i]);
            if (e is not null) e.Orden = i + 1;
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<bool> CambiarEtapaContratoAsync(Guid contratoId, CambiarEtapaContratoRequest req, CancellationToken ct)
    {
        var c = await _db.ContratosServicio.FirstOrDefaultAsync(x => x.Id == contratoId, ct);
        if (c is null) return false;
        if (req.EtapaId is { } eid && !await _db.ContratoEtapas.AnyAsync(e => e.Id == eid, ct)) return false;
        var etapaAntesId = c.EtapaId;
        c.EtapaId = req.EtapaId;
        await _db.SaveChangesAsync(ct);
        // K-04: el cambio de etapa (drag & drop del kanban) antes no dejaba rastro.
        if (etapaAntesId != c.EtapaId)
            await RegistrarBitacoraAsync("Contrato",
                $"Contrato con '{c.Proveedor}' movido de etapa: {await NombreEtapaAsync(etapaAntesId, ct)} -> {await NombreEtapaAsync(c.EtapaId, ct)}.",
                ct, c.Id);
        return true;
    }

    private async Task<string> NombreEtapaAsync(Guid? etapaId, CancellationToken ct)
        => etapaId is { } id
            ? (await _db.ContratoEtapas.AsNoTracking().Where(e => e.Id == id).Select(e => e.Nombre).FirstOrDefaultAsync(ct)) ?? "(desconocida)"
            : "(ninguna)";

}
