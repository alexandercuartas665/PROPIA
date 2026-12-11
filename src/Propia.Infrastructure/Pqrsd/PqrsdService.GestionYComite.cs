using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

// Particion de PqrsdService por area (clase parcial: comparte _db/_tenantContext/_http/_noti/_tareas/_membrete
// y los helpers transversales del archivo principal). Mismo comportamiento.
public partial class PqrsdService
{
    // Vista residente, ciclo de gestion, tutela, prorroga y comite.
    // ===================== Vista residente =====================

    public async Task<IReadOnlyList<PqrsdBandejaItemDto>> ListarMisPqrsdAsync(CancellationToken ct)
    {
        var personaId = await GetPersonaActualIdAsync(ct);
        if (personaId is null) return new List<PqrsdBandejaItemDto>();

        var rows = await _db.PqrsdExpedientes.AsNoTracking()
            .Include(x => x.Categoria)
            .Where(x => x.RadicadorPersonaId == personaId.Value)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);

        var sesionesActivas = await _db.PqrsdComiteSesiones.AsNoTracking()
            .Where(s => s.Resultado == null && rows.Select(r => r.Id).Contains(s.ExpedienteId))
            .Select(s => s.ExpedienteId).ToHashSetAsync(ct);

        var hoy = HoyColombia();
        var plazos = await _db.PqrsdConfiguracionPlazos.AsNoTracking().ToDictionaryAsync(p => p.Tipo, ct);
        var festivos = await _calendario.FestivosAsync(ct);

        return rows.Select(x =>
        {
            var fechaCreacion = InicioPlazo(x);
            var semaforo = CalcularSemaforo(x.Estado, x.TutelaActiva, fechaCreacion, x.FechaVencimiento, hoy, festivos);
            var diasHasta = ContarDiasHabilesEntre(hoy, x.FechaVencimiento, festivos);
            var urgencia = plazos.TryGetValue(x.Tipo, out var pl) ? pl.NivelUrgencia : NivelUrgenciaPqrsd.Media;
            var resumen = x.Descripcion.Length > 100 ? x.Descripcion[..100] + "..." : x.Descripcion;
            return new PqrsdBandejaItemDto(
                x.Id, x.NumeroRadicado, x.Tipo, x.Categoria!.Nombre, resumen, x.Estado,
                semaforo, null, null, x.IdentidadReservada, x.TutelaActiva,
                x.FechaVencimiento, diasHasta, urgencia,
                sesionesActivas.Contains(x.Id), x.CreatedAt);
        }).ToList();
    }

    // ===================== Ciclo de gestion =====================

    public async Task<bool> TomarExpedienteAsync(Guid id, TomarExpedienteRequest req, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        if (x.Estado != EstadoPqrsd.Recibida) return true;
        var anterior = x.Estado;
        x.Estado = EstadoPqrsd.EnGestion;
        await SincronizarColumnaLegalAsync(x, EstadoPqrsd.EnGestion, ct);
        x.UpdatedAt = DateTimeOffset.UtcNow;
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = id,
            EstadoAnterior = anterior,
            EstadoNuevo = EstadoPqrsd.EnGestion,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = string.IsNullOrWhiteSpace(req.Nota) ? "Tom\u00f3 el caso" : req.Nota
        });
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ResponderAsync(Guid id, ResponderExpedienteRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Texto) || req.Texto.Trim().Length < 20)
            throw new InvalidOperationException("La respuesta debe tener al menos 20 caracteres.");
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        if (x.Estado == EstadoPqrsd.Cerrada || x.Estado == EstadoPqrsd.ViaInternaAgotada)
            throw new InvalidOperationException("El caso est\u00e1 cerrado. Re\u00e1brelo para responder.");

        // Doble clic: la misma respuesta, ya registrada hace un momento, no se repite (ni se vuelve a avisar).
        var ultima = x.RespuestaDefinitiva ?? x.RespuestaAdmin;
        if (x.Estado == EstadoPqrsd.Respondida && ultima == req.Texto.Trim() && x.UpdatedAt > DateTimeOffset.UtcNow.AddMinutes(-1)) return true;

        var esRespuestaDefinitiva = x.InconformidadTexto != null;
        await AplicarRespuestaOficialAsync(x, req.Texto.Trim(), esRespuestaDefinitiva, ct);

        // Enviar la respuesta al radicador por los canales elegidos (correo / celular).
        var canales = new List<Domain.Enums.CanalNotificacion>();
        if (req.Correo) canales.Add(Domain.Enums.CanalNotificacion.Email);
        if (req.Celular) canales.Add(Domain.Enums.CanalNotificacion.WhatsApp);
        var tenantIdResp = _tenantContext.CurrentTenantId;
        if (canales.Count > 0 && tenantIdResp is not null && x.RadicadorPersonaId != Guid.Empty)
        {
            var cuerpo = $"Respuesta a tu PQR {x.NumeroRadicado}:\n\n{req.Texto.Trim()}";
            var lote = canales.Select(canal => new Propia.Application.Notificaciones.EnviarNotificacionRequest(
                Canal: canal,
                Cuerpo: cuerpo,
                TenantId: tenantIdResp,
                PersonaDestinatariaId: x.RadicadorPersonaId,
                Asunto: $"Respuesta a tu PQR {x.NumeroRadicado}",
                Prioridad: Domain.Enums.PrioridadNotificacion.Normal,
                ModuloOrigenCodigo: "2.9",
                EntidadOrigenId: x.Id));
            await _noti.EnviarLoteAsync(lote, ct);
        }

        return true;
    }

    // G-07: nucleo compartido de la respuesta oficial (transicion de estado + columna legal + historial +
    // aviso a la administracion). NO reenvia al radicador: cada caller decide como se entrega la respuesta
    // (ResponderAsync por el motor de notificaciones; el envio real de correo/WhatsApp lo hace el endpoint).
    private async Task AplicarRespuestaOficialAsync(
        PqrsdExpediente x, string texto, bool esRespuestaDefinitiva, CancellationToken ct)
    {
        var anterior = x.Estado;
        if (esRespuestaDefinitiva)
        {
            // Segunda respuesta tras inconformidad -> cierra definitivamente (y archiva: desaparece del tablero)
            x.RespuestaDefinitiva = texto;
            x.RespuestaDefinitivaAt = DateTimeOffset.UtcNow;
            x.Estado = EstadoPqrsd.Cerrada;
            x.FechaCierre = DateTimeOffset.UtcNow;
            x.CerradoPorUsuarioId = GetUsuarioActualId();
            x.Archivado = true;
            x.ArchivadoAt = DateTimeOffset.UtcNow;
            x.ArchivadoPorUsuarioId = GetUsuarioActualId();
        }
        else
        {
            x.RespuestaAdmin = texto;
            x.RespuestaAdminAt = DateTimeOffset.UtcNow;
            x.RespuestaAdminPorUsuarioId = GetUsuarioActualId();
            x.Estado = EstadoPqrsd.Respondida;
        }
        await SincronizarColumnaLegalAsync(x, x.Estado, ct);
        x.UpdatedAt = DateTimeOffset.UtcNow;

        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = x.Id,
            EstadoAnterior = anterior,
            EstadoNuevo = x.Estado,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = esRespuestaDefinitiva ? "Respuesta definitiva" : "Respuesta enviada"
        });
        await _db.SaveChangesAsync(ct);

        var asunto = esRespuestaDefinitiva
            ? $"PQRSD cerrado: {x.NumeroRadicado}"
            : $"PQRSD respondido: {x.NumeroRadicado}";
        await NotificarAdminsTenantAsync("2.9", x.Id, asunto,
            esRespuestaDefinitiva
                ? "El caso qued\u00f3 cerrado con la respuesta definitiva."
                : "Ya se respondi\u00f3 el caso. Si el solicitante no queda conforme, puede decirlo una vez.",
            Domain.Enums.PrioridadNotificacion.Normal, ct);
    }

    // G-07: la invoca el endpoint de ENVIAR respuesta. Antes, enviar solo marcaba la respuesta como Enviada
    // y el expediente se quedaba En gestion: la ventana de inconformidad nunca arrancaba y el cierre nocturno
    // (que exige Estado==Respondida && RespuestaAdminAt != null) no veia el caso. Aqui se hace la transicion.
    public async Task<bool> MarcarRespondidaAsync(Guid id, string texto, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        // Reenvio de un expediente ya cerrado: no hay transicion que hacer.
        if (x.Estado == EstadoPqrsd.Cerrada || x.Estado == EstadoPqrsd.ViaInternaAgotada) return true;

        var esRespuestaDefinitiva = x.InconformidadTexto != null;
        // Idempotente: si ya esta Respondida (sin inconformidad de por medio), reenviar la respuesta no
        // vuelve a transicionar ni duplica historial/aviso.
        if (!esRespuestaDefinitiva && x.Estado == EstadoPqrsd.Respondida && x.RespuestaAdminAt != null)
            return true;

        // H-1: RespuestaAdmin/RespuestaDefinitiva son varchar(4000) y el cuerpo llega como HTML de TinyMCE
        // (sin tope). Se guarda solo el texto plano recortado; el HTML oficial completo vive en
        // pqrsd_respuestas y en el PDF.
        await AplicarRespuestaOficialAsync(x, ResumenPlano(texto), esRespuestaDefinitiva, ct);
        return true;
    }

    // H-1: convierte el HTML de la respuesta a texto plano (sin etiquetas, entidades decodificadas, espacios
    // colapsados) y lo recorta a 4000 CARACTERES, el ancho de RespuestaAdmin/RespuestaDefinitiva. Sin esto,
    // una respuesta larga desbordaba la columna (PostgreSQL 22001) y reventaba el envio con un 500 despues de
    // que el correo ya habia salido. varchar(4000) cuenta caracteres, no bytes.
    private static string ResumenPlano(string? html, int maxChars = 4000)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        var texto = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ");
        texto = System.Net.WebUtility.HtmlDecode(texto);
        texto = System.Text.RegularExpressions.Regex.Replace(texto, "\\s+", " ").Trim();
        if (texto.Length <= maxChars) return texto;
        // No cortar en medio de un par sustituto: un emoji justo en la frontera dejaria una mitad alta
        // suelta (UTF-16 invalido) que Npgsql rechaza al codificar. Si el ultimo char es mitad alta, se
        // retrocede uno.
        if (char.IsHighSurrogate(texto[maxChars - 1])) maxChars--;
        return texto.Substring(0, maxChars);
    }

    public async Task<bool> ManifestarInconformidadAsync(Guid id, ManifestarInconformidadRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Texto))
            throw new InvalidOperationException("Texto de inconformidad obligatorio.");
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        if (x.Estado != EstadoPqrsd.Respondida)
            throw new InvalidOperationException("La inconformidad solo se registra cuando el caso ya fue respondido.");
        if (x.InconformidadTexto != null)
            throw new InvalidOperationException("El solicitante ya manifest\u00f3 inconformidad una vez: solo se permite una por caso.");

        var anterior = x.Estado;
        x.InconformidadTexto = req.Texto.Trim();
        x.InconformidadAt = DateTimeOffset.UtcNow;
        x.Estado = EstadoPqrsd.EnGestion;
        await SincronizarColumnaLegalAsync(x, EstadoPqrsd.EnGestion, ct);
        x.UpdatedAt = DateTimeOffset.UtcNow;
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = id,
            EstadoAnterior = anterior,
            EstadoNuevo = EstadoPqrsd.EnGestion,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = "El solicitante manifest\u00f3 inconformidad"
        });
        await _db.SaveChangesAsync(ct);

        // G-02: avisar a la administracion que el radicador manifesto inconformidad (reabre gestion).
        await NotificarAdminsTenantAsync("2.9", id,
            $"Inconformidad en PQRSD {x.NumeroRadicado}",
            $"El solicitante manifest\u00f3 inconformidad con la respuesta de {x.NumeroRadicado}. El caso volvi\u00f3 a En gesti\u00f3n; revisa y responde.",
            Domain.Enums.PrioridadNotificacion.Alta, ct);
        return true;
    }

    public async Task<bool> CerrarDefinitivoAsync(Guid id, CerrarDefinitivoRequest req, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        if (x.Estado == EstadoPqrsd.Cerrada || x.Estado == EstadoPqrsd.ViaInternaAgotada) return true;
        if (string.IsNullOrWhiteSpace(req.RespuestaDefinitiva))
            throw new InvalidOperationException("Escribe la respuesta definitiva para cerrar el caso.");
        if (req.MotivoCierreId is not Guid motivoId)
            throw new InvalidOperationException("Debes elegir un motivo de cierre.");
        var motivo = await _db.MotivosCierre.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == motivoId && m.Modulo == "pqrsd", ct)
            ?? throw new InvalidOperationException("El motivo de cierre no es v\u00e1lido.");

        // La clasificacion del motivo define el estado legal terminal.
        var estadoDestino = motivo.Clasificacion == ClasificacionCierre.ViaInternaAgotada
            ? EstadoPqrsd.ViaInternaAgotada : EstadoPqrsd.Cerrada;

        var anterior = x.Estado;
        x.RespuestaDefinitiva = req.RespuestaDefinitiva.Trim();
        x.RespuestaDefinitivaAt = DateTimeOffset.UtcNow;
        x.Estado = estadoDestino;
        x.MotivoCierreId = motivoId;
        await SincronizarColumnaLegalAsync(x, estadoDestino, ct);
        x.FechaCierre = DateTimeOffset.UtcNow;
        x.CerradoPorUsuarioId = GetUsuarioActualId();
        // Cerrar = archivar: la tarjeta desaparece del tablero activo y queda en "Cerrados".
        x.Archivado = true;
        x.ArchivadoAt = DateTimeOffset.UtcNow;
        x.ArchivadoPorUsuarioId = GetUsuarioActualId();
        x.UpdatedAt = DateTimeOffset.UtcNow;
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = id,
            EstadoAnterior = anterior,
            EstadoNuevo = estadoDestino,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = $"Motivo de cierre: {motivo.Nombre}"
        });
        await _db.SaveChangesAsync(ct);

        // G-02: avisar al radicador que su PQRSD fue cerrada.
        if (x.RadicadorPersonaId != Guid.Empty)
        {
            try
            {
                await _noti.EnviarEventoUsuarioAsync(x.RadicadorPersonaId,
                    $"Tu PQRSD {x.NumeroRadicado} fue cerrada",
                    $"Tu solicitud {x.NumeroRadicado} fue cerrada. Puedes consultar la respuesta y el detalle desde el seguimiento.",
                    "2.9", x.Id, _tenantContext.CurrentTenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);
            }
            catch { /* no bloquear el cierre */ }
        }
        return true;
    }

    // ===================== Tutela =====================

    public async Task<bool> ActivarTutelaAsync(Guid id, ActivarTutelaRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Justificacion))
            throw new InvalidOperationException("Escribe la justificaci\u00f3n para activar la tutela.");
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        if (x.TutelaActiva) return true;
        x.TutelaActiva = true;
        x.TutelaActivadaAt = DateTimeOffset.UtcNow;
        x.TutelaActivadaPorUsuarioId = GetUsuarioActualId();
        x.UpdatedAt = DateTimeOffset.UtcNow;
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = id,
            EstadoAnterior = x.Estado,
            EstadoNuevo = x.Estado,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = $"Tutela activada: {req.Justificacion}"
        });
        await _db.SaveChangesAsync(ct);

        // G-11 (privacidad): la justificacion literal NO va en el cuerpo del aviso; queda en la traza del
        // historial (arriba) para auditoria.
        await NotificarAdminsTenantAsync("2.9", id,
            $"TUTELA marcada: {x.NumeroRadicado}",
            "Se marc\u00f3 tutela activa sobre el caso. Ati\u00e9ndelo con prioridad m\u00e1xima; el detalle est\u00e1 en su historial.",
            Domain.Enums.PrioridadNotificacion.Critica, ct);

        return true;
    }

    // ===================== Prorroga (ampliacion de plazo) =====================

    public async Task<bool> AmpliarPlazoAsync(Guid id, AmpliarPlazoRequest req, CancellationToken ct)
    {
        if (req.Dias < 1) throw new InvalidOperationException("La pr\u00f3rroga debe ser de al menos 1 d\u00eda h\u00e1bil.");
        if (req.Dias > 60) throw new InvalidOperationException("La pr\u00f3rroga no puede superar 60 d\u00edas h\u00e1biles.");
        if (string.IsNullOrWhiteSpace(req.Motivo))
            throw new InvalidOperationException("Escribe el motivo de la pr\u00f3rroga (queda en el historial).");

        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        if (x.Estado is EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada)
            throw new InvalidOperationException("El caso est\u00e1 cerrado: no se le puede ampliar el plazo.");

        // Doble clic: la misma prorroga, dada hace un momento, no se suma dos veces.
        var haceUnMomento = DateTimeOffset.UtcNow.AddSeconds(-30);
        var sufijo = $"Motivo: {req.Motivo.Trim()}";
        if (await _db.PqrsdHistorialEstados.AsNoTracking().AnyAsync(h => h.ExpedienteId == id && h.CreatedAt > haceUnMomento
            && h.Nota != null && h.Origen == OrigenCambioEstado.Prorroga && h.Nota.EndsWith(sufijo), ct)) return true;

        var anterior = x.FechaVencimiento;
        // La prorroga se suma en dias habiles a la fecha de vencimiento vigente (aumenta el tiempo de entrega).
        x.FechaVencimiento = await _calendario.SumarDiasHabilesAsync(x.FechaVencimiento, req.Dias, ct);
        x.ProrrogaDias += req.Dias;
        x.UpdatedAt = DateTimeOffset.UtcNow;

        var motivo = req.Motivo.Trim();
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = id,
            EstadoAnterior = x.Estado,
            EstadoNuevo = x.Estado,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Prorroga,
            Nota = $"Pr\u00f3rroga de {req.Dias} {(req.Dias == 1 ? "d\u00eda h\u00e1bil" : "d\u00edas h\u00e1biles")}. Venc\u00eda el {anterior:dd/MM/yyyy}, ahora vence el {x.FechaVencimiento:dd/MM/yyyy}. Motivo: {motivo}"
        });
        await _db.SaveChangesAsync(ct);

        // G-11 (privacidad): el motivo literal NO va en el cuerpo del aviso; queda en la traza del historial
        // (arriba). Los datos operativos (dias, nueva fecha) si son utiles en el aviso.
        await NotificarAdminsTenantAsync("2.9", id,
            $"Pr\u00f3rroga en {x.NumeroRadicado}",
            $"Se ampli\u00f3 el plazo {req.Dias} {(req.Dias == 1 ? "d\u00eda h\u00e1bil" : "d\u00edas h\u00e1biles")}. Ahora vence el {FechaTexto(x.FechaVencimiento)}. El motivo est\u00e1 en el historial del caso.",
            Domain.Enums.PrioridadNotificacion.Normal, ct);

        return true;
    }

    // ===================== Comite =====================

    public async Task<PqrsdComiteSesionDto> EscalarAComiteAsync(Guid expedienteId, EscalarAComiteRequest req, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == expedienteId, ct)
            ?? throw new InvalidOperationException("Expediente no encontrado.");
        if (x.Estado is EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada)
            throw new InvalidOperationException("El caso est\u00e1 cerrado: no se puede llevar al Comit\u00e9.");
        if (x.Tipo != TipoPqrsd.Denuncia)
            throw new InvalidOperationException("Al Comit\u00e9 de Convivencia solo se llevan las denuncias (Ley 675, Art. 58).");
        if (req.PersonaIds is null || req.PersonaIds.Count == 0)
            throw new InvalidOperationException("Debes seleccionar al menos un miembro del Comit\u00e9.");

        if (await _db.PqrsdComiteSesiones.AnyAsync(q => q.ExpedienteId == expedienteId && q.Resultado == null, ct))
            throw new InvalidOperationException("El caso ya est\u00e1 en el Comit\u00e9. Registra el resultado de esa sesi\u00f3n antes de citar otra.");

        // Validar que las personas existan Y pertenezcan a esta copropiedad (personas es global): vinculo de
        // directorio, unidad o usuario del tenant. Las tres tablas son TenantEntity (filtro + RLS del tenant actual).
        var pedidas = req.PersonaIds.Distinct().ToList();
        var existentes = await _db.Personas.AsNoTracking()
            .Where(p => pedidas.Contains(p.Id))
            .Select(p => p.Id).ToListAsync(ct);
        var delTenant = (await _db.DirectorioVinculos.AsNoTracking()
                .Where(v => v.EntidadTipo == EntidadDirectorio.Persona && pedidas.Contains(v.EntidadId)).Select(v => v.EntidadId).ToListAsync(ct))
            .Concat(await _db.UnidadPersonas.AsNoTracking().Where(u => u.PersonaId != null && pedidas.Contains(u.PersonaId.Value)).Select(u => u.PersonaId!.Value).ToListAsync(ct))
            .Concat(await _db.UsuariosTenant.AsNoTracking().Where(u => pedidas.Contains(u.PersonaId)).Select(u => u.PersonaId).ToListAsync(ct))
            .ToHashSet();
        var personasValidas = existentes.Where(delTenant.Contains).ToList();
        if (personasValidas.Count != pedidas.Count)
            throw new InvalidOperationException("Una o m\u00e1s de las personas elegidas no pertenecen a esta copropiedad.");

        var sesion = new PqrsdComiteSesion
        {
            ExpedienteId = expedienteId,
            // Npgsql solo escribe timestamptz en UTC: normalizar (el cliente puede mandar hora de Colombia, -05:00).
            FechaSesion = req.FechaPropuestaSesion?.ToUniversalTime(),
            Modalidad = req.Modalidad,
            EnlaceReunion = EnlaceSeguro(req.EnlaceReunion),
            ActivadaPorUsuarioId = GetUsuarioActualId()
        };
        _db.PqrsdComiteSesiones.Add(sesion);

        foreach (var pid in personasValidas.Distinct())
        {
            _db.PqrsdComiteMiembros.Add(new PqrsdComiteMiembroSesion
            {
                Sesion = sesion,
                PersonaId = pid
            });
        }

        // Un caso en Comite ya se esta atendiendo: si seguia en Recibida pasa a En gestion.
        var estadoAntes = x.Estado;
        if (x.Estado == EstadoPqrsd.Recibida)
        {
            x.Estado = EstadoPqrsd.EnGestion;
            await SincronizarColumnaLegalAsync(x, EstadoPqrsd.EnGestion, ct);
            x.UpdatedAt = DateTimeOffset.UtcNow;
        }

        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = expedienteId,
            EstadoAnterior = estadoAntes,
            EstadoNuevo = x.Estado,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = $"Escalado al Comit\u00e9 de Convivencia ({req.Modalidad}, {personasValidas.Count} miembros)"
        });

        await _db.SaveChangesAsync(ct);

        var personas = await _db.Personas.AsNoTracking()
            .Where(p => personasValidas.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => $"{p.Nombres} {p.Apellidos}".Trim(), ct);
        var miembrosDto = sesion.Miembros.Select(m => new PqrsdComiteMiembroDto(
            m.Id, m.PersonaId, personas.GetValueOrDefault(m.PersonaId, ""))).ToList();
        return new PqrsdComiteSesionDto(
            sesion.Id, sesion.FechaSesion, sesion.Modalidad, sesion.EnlaceReunion,
            sesion.Resultado, sesion.BorradorActa, sesion.ActaFinal,
            sesion.ActivadaPorUsuarioId, sesion.CreatedAt, miembrosDto);
    }

    // El enlace se abre con un clic en la ficha: solo direcciones web (nada de "javascript:" ni archivos locales).
    private static string? EnlaceSeguro(string? enlace)
    {
        if (string.IsNullOrWhiteSpace(enlace)) return null;
        var t = enlace.Trim();
        if (!t.Contains(':')) t = "https://" + t;
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            && u.Host.Contains('.')) return t;
        throw new InvalidOperationException("El enlace de la reuni\u00f3n no es una direcci\u00f3n web v\u00e1lida. Ejemplo: https://meet.google.com/abc");
    }

    public async Task<bool> RegistrarSesionComiteAsync(Guid sesionId, RegistrarSesionComiteRequest req, CancellationToken ct)
    {
        var s = await _db.PqrsdComiteSesiones.Include(x => x.Expediente).FirstOrDefaultAsync(x => x.Id == sesionId, ct);
        if (s is null) return false;
        if (s.Resultado != null)
            throw new InvalidOperationException("La sesi\u00f3n ya tiene su resultado registrado.");
        if (s.Expediente is { Estado: EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada })
            throw new InvalidOperationException("El caso ya est\u00e1 cerrado: no se puede registrar el resultado del Comit\u00e9.");

        s.FechaSesion = req.FechaSesion.ToUniversalTime();
        s.ActaFinal = req.Acta;
        s.Resultado = req.Resultado;
        s.UpdatedAt = DateTimeOffset.UtcNow;

        // Si el resultado es SinAcuerdo, marcar el expediente como ViaInternaAgotada
        if (req.Resultado == ResultadoComite.SinAcuerdo)
        {
            var x = s.Expediente!;
            var anterior = x.Estado;
            x.Estado = EstadoPqrsd.ViaInternaAgotada;
            await SincronizarColumnaLegalAsync(x, EstadoPqrsd.ViaInternaAgotada, ct);
            x.FechaCierre = DateTimeOffset.UtcNow;
            x.CerradoPorUsuarioId = GetUsuarioActualId();
            // Terminar = salir del tablero, igual que cualquier cierre.
            x.Archivado = true;
            x.ArchivadoAt = DateTimeOffset.UtcNow;
            x.ArchivadoPorUsuarioId = GetUsuarioActualId();
            x.UpdatedAt = DateTimeOffset.UtcNow;
            _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
            {
                ExpedienteId = x.Id,
                EstadoAnterior = anterior,
                EstadoNuevo = EstadoPqrsd.ViaInternaAgotada,
                ActorUsuarioId = GetUsuarioActualId(),
                Origen = OrigenCambioEstado.Sistema,
                Nota = "Comit\u00e9: sin acuerdo. V\u00eda interna agotada (Ley 675, Art. 58)"
            });
        }
        else
        {
            // Acuerdo: el admin debe cerrar manualmente con respuesta definitiva
            _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
            {
                ExpedienteId = s.ExpedienteId,
                EstadoAnterior = s.Expediente!.Estado,
                EstadoNuevo = s.Expediente.Estado,
                ActorUsuarioId = GetUsuarioActualId(),
                Origen = OrigenCambioEstado.Sistema,
                Nota = "Comit\u00e9: acuerdo alcanzado. Falta cerrar con la respuesta definitiva"
            });
        }
        await _db.SaveChangesAsync(ct);
        if (req.Resultado == ResultadoComite.SinAcuerdo && s.Expediente!.RadicadorPersonaId != Guid.Empty)
        {
            try
            {
                await _noti.EnviarEventoUsuarioAsync(s.Expediente.RadicadorPersonaId,
                    $"Tu PQRSD {s.Expediente.NumeroRadicado} fue cerrada",
                    $"El Comit\u00e9 de Convivencia no logr\u00f3 un acuerdo en tu caso {s.Expediente.NumeroRadicado}. Con esto termina el tr\u00e1mite dentro de la copropiedad.",
                    "2.9", s.ExpedienteId, _tenantContext.CurrentTenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);
            }
            catch { /* el aviso no bloquea el cierre */ }
        }
        return true;
    }

}
