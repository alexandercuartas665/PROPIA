using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Canales;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 4: puente de WhatsApp. ENTRADA: lo llama ChatIngestService antes de la bandeja de Conversaciones
/// (cubre Evolution, Meta y YCloud): si el telefono es de un externo de un canal abierto, el mensaje se guarda en el canal
/// (hilo de su registro en un Inteligente) y no va a Conversaciones ni al agente IA. SALIDA: los mensajes "pendiente"
/// (lo que escribe el equipo y los cambios de estado del registro) salen por la linea de la copropiedad: texto libre
/// dentro de la ventana de 24 h de WhatsApp (o siempre en Evolution, que no la tiene) y fuera de ella con la plantilla
/// aprobada propia_canal_mensaje. Sin linea / sin ventana y sin plantilla = fallido con el motivo; errores de envio se
/// reintentan hasta 3 veces (job CanalesPuenteSalida).
/// </summary>
public class CanalPuenteService : ICanalPuenteService
{
    public const string PlantillaMensaje = "propia_canal_mensaje";
    public const int MaxIntentos = 3;
    private static readonly TimeSpan Ventana = TimeSpan.FromHours(24);

    private readonly PropiaDbContext _db;
    private readonly IWhatsAppConnectorService _wa;
    private readonly ILogger<CanalPuenteService> _log;

    public CanalPuenteService(PropiaDbContext db, IWhatsAppConnectorService wa, ILogger<CanalPuenteService> log)
    {
        _db = db; _wa = wa; _log = log;
    }

    // =============================== Entrada ===============================

    public async Task<bool> TryIngresarAsync(Guid tenantId, string telefono, IngestMessageRequest payload, Guid? lineId, CancellationToken ct)
    {
        var cola = CanalTelefono.Cola(telefono);
        if (cola.Length < 7 || string.IsNullOrWhiteSpace(payload.ExternalId)) return false;

        var miembro = await _db.CanalMiembros.Include(m => m.Canal)
            .Where(m => m.TenantId == tenantId && m.Telefono != null && m.Telefono.EndsWith(cola)
                && m.Clase != ClaseMiembroCanal.Interno && m.Via == ViaCanal.WhatsApp
                && m.Canal != null && !m.Canal.Archivado)
            .OrderByDescending(m => m.Canal!.UltimoMensajeAt)
            .FirstOrDefaultAsync(ct);
        if (miembro?.Canal is not { } canal) return false;

        // Idempotencia: el proveedor reintenta el webhook; el mismo id no se guarda dos veces.
        if (await _db.CanalMensajes.AnyAsync(m => m.TenantId == tenantId && m.ExternalId == payload.ExternalId, ct)) return true;

        var texto = string.IsNullOrWhiteSpace(payload.Body) ? $"[{payload.MessageType}]" : payload.Body.Trim();
        if (texto.Length > 4000) texto = texto[..4000];
        var msg = new CanalMensaje
        {
            TenantId = tenantId,
            CanalId = canal.Id,
            Hilo = canal.Tipo == TipoCanal.Consulta && !string.IsNullOrEmpty(miembro.RegistroScope) ? miembro.RegistroScope : CanalMensaje.HiloGeneral,
            Tipo = TipoMensajeCanal.Normal,
            AutorPersonaId = miembro.PersonaId,
            AutorNombre = miembro.Nombre,
            AutorClase = miembro.Clase,
            AutorMiembroId = miembro.Id,
            Via = ViaCanal.WhatsApp,
            Texto = texto,
            ExternalId = payload.ExternalId,
            VisibleExternos = true,
        };
        _db.CanalMensajes.Add(msg);
        miembro.UltimoEntranteAt = payload.SentAt ?? DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        canal.UltimoMensajeAt = msg.CreatedAt;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // =============================== Salida ===============================

    public async Task<int> EnviarPendientesAsync(Guid? canalId, CancellationToken ct)
    {
        var q = _db.CanalMensajes.Where(m => m.EstadoEnvio == "pendiente");
        if (canalId is Guid cid) q = q.Where(m => m.CanalId == cid);
        var pendientes = await q.OrderBy(m => m.CreatedAt).Take(50).ToListAsync(ct);
        if (pendientes.Count == 0) return 0;

        var tenantId = pendientes[0].TenantId;
        var canalIds = pendientes.Select(m => m.CanalId).Distinct().ToList();
        var canales = await _db.Canales.AsNoTracking().Where(c => canalIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var externos = await _db.CanalMiembros.Where(m => canalIds.Contains(m.CanalId) && m.Clase != ClaseMiembroCanal.Interno
            && m.Via == ViaCanal.WhatsApp && m.Telefono != null).ToListAsync(ct);
        var copropiedad = await _db.Tenants.AsNoTracking().Where(t => t.Id == tenantId).Select(t => t.Nombre).FirstOrDefaultAsync(ct) ?? "PROPIA";
        var linea = await _db.WhatsAppLines.AsNoTracking().Where(l => l.Status == WhatsAppLineStatus.Connected)
            .OrderBy(l => l.CreatedAt).Select(l => new { l.Id, l.Provider }).FirstOrDefaultAsync(ct);
        var plantilla = await _db.PlantillasWhatsApp.AsNoTracking()
            .Where(p => p.Name == PlantillaMensaje && p.Activa && p.Estado == PlantillaWaEstado.Approved)
            .OrderByDescending(p => p.Language == "es").Select(p => new { p.WhatsAppLineId, p.Language }).FirstOrDefaultAsync(ct);

        var enviados = 0;
        foreach (var m in pendientes)
        {
            if (!canales.TryGetValue(m.CanalId, out var canal)) { m.EstadoEnvio = null; continue; }
            var destinos = externos.Where(x => x.CanalId == m.CanalId && x.Id != m.AutorMiembroId
                && (canal.Tipo != TipoCanal.Consulta || x.RegistroScope == m.Hilo)).ToList();
            if (destinos.Count == 0) { m.EstadoEnvio = null; continue; }   // ya no hay a quien enviarlo

            m.EnvioIntentos++;
            if (linea is null)
            {
                Fallo(m, "La copropiedad no tiene una l\u00ednea de WhatsApp conectada.", definitivo: true);
                continue;
            }
            var texto = m.Tipo == TipoMensajeCanal.Normal
                ? $"*{copropiedad}* \u00b7 {canal.Nombre}\n{m.AutorNombre}: {m.Texto}"
                : $"*{copropiedad}* \u00b7 {canal.Nombre}\n{m.Texto}";
            var errores = new List<string>();
            var definitivo = false;
            foreach (var d in destinos)
            {
                try
                {
                    LineSendResult r;
                    if (linea.Provider == WhatsAppProvider.Evolution || await DentroDeVentanaAsync(d, ct))
                        r = await _wa.SendTestAsync(linea.Id, d.Telefono!, texto, ct);
                    else if (plantilla is not null)
                        r = await _wa.SendTemplateAsync(plantilla.WhatsAppLineId, d.Telefono!, PlantillaMensaje, plantilla.Language,
                            new[] { canal.Nombre, m.Tipo == TipoMensajeCanal.Normal ? m.AutorNombre ?? "Administraci\u00f3n" : "Actualizaci\u00f3n", m.Texto }, texto, ct);
                    else
                    {
                        errores.Add($"{d.Nombre}: fuera de la ventana de 24 h de WhatsApp y sin la plantilla aprobada {PlantillaMensaje}.");
                        definitivo = true;
                        continue;
                    }
                    if (!r.Ok) errores.Add($"{d.Nombre}: {r.Error ?? "el proveedor no acept\u00f3 el mensaje"}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "[Canales] Fallo el envio por WhatsApp del mensaje {MensajeId}", m.Id);
                    errores.Add($"{d.Nombre}: no se pudo enviar ({ex.Message}).");
                }
            }
            if (errores.Count == 0) { m.EstadoEnvio = "enviado"; m.EnvioError = null; enviados++; }
            else Fallo(m, string.Join(" ", errores), definitivo);
        }
        await _db.SaveChangesAsync(ct);
        return enviados;
    }

    private static void Fallo(CanalMensaje m, string error, bool definitivo)
    {
        m.EnvioError = error.Length > 300 ? error[..299] + "\u2026" : error;
        m.EstadoEnvio = definitivo || m.EnvioIntentos >= MaxIntentos ? "fallido" : "pendiente";
    }

    /// <summary>El externo escribio en las ultimas 24 h (al canal o a la bandeja de Conversaciones de esa linea).</summary>
    private async Task<bool> DentroDeVentanaAsync(CanalMiembro d, CancellationToken ct)
    {
        var desde = DateTimeOffset.UtcNow - Ventana;
        if (d.UltimoEntranteAt is { } u && u > desde) return true;
        var cola = CanalTelefono.Cola(d.Telefono!);
        return await _db.Messages.AsNoTracking().AnyAsync(x => x.Direction == MessageDirection.Inbound && x.SentAt > desde
            && x.Conversation != null && x.Conversation.ContactPhone.EndsWith(cola), ct);
    }
}
