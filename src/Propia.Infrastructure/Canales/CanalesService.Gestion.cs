using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Menu "Mas opciones" del canal (2026-12-15): renombrar (nombre e icono), editar los filtros del Inteligente,
/// archivar / restaurar, silenciar y salir. Renombrar, filtros y archivar exigen CANALES Editar (en el controller);
/// silenciar y salir son de cada integrante. Cada cambio visible deja un hito en la conversacion general.
/// </summary>
public partial class CanalesService
{
    public async Task<CanalDetalleDto?> EditarAsync(Guid canalId, EditarCanalRequest req, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null || yo.Clase != ClaseMiembroCanal.Interno) return null;
        var canal = await _db.Canales.FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return null;
        if (canal.Archivado) throw new InvalidOperationException("El canal est\u00e1 archivado: rest\u00e1uralo para editarlo.");

        var a = await ActorAsync(ct);
        var hitos = new List<CanalMensaje>();

        // PUT es MERGE: solo cambia lo que llega.
        if (req.Nombre is not null)
        {
            var nombre = req.Nombre.Trim();
            if (nombre.Length == 0) throw new InvalidOperationException("Ponle un nombre al canal.");
            if (nombre.Length > 160) throw new InvalidOperationException("El nombre del canal admite hasta 160 caracteres.");
            if (nombre != canal.Nombre)
            {
                hitos.Add(Hito(canalId, $"{a.Nombre} cambi\u00f3 el nombre del canal: \u00ab{canal.Nombre}\u00bb \u2192 \u00ab{nombre}\u00bb", "fi-rr-pencil"));
                canal.Nombre = nombre;
            }
        }
        if (req.Icono is not null)
        {
            if (!CanalIconos.Permitidos.Contains(req.Icono)) throw new InvalidOperationException("\u00cdcono no v\u00e1lido.");
            canal.Icono = req.Icono;
        }
        if (req.Reglas is not null)
        {
            if (canal.Tipo != TipoCanal.Consulta)
                throw new InvalidOperationException("Solo el canal Inteligente tiene filtros. Un canal de Caso queda anclado a su registro.");
            var nueva = await ValidarFuenteAsync(canal.AnclaModulo, req.Reglas, ct);
            var antes = LeerFuentes(canal.Fuentes).FirstOrDefault()?.Etiqueta;
            if (nueva.Etiqueta != antes)
            {
                canal.Fuentes = System.Text.Json.JsonSerializer.Serialize(new[] { nueva }, Json);
                hitos.Add(Hito(canalId, $"{a.Nombre} cambi\u00f3 los filtros: ahora trae los registros de {nueva.Modulo} con {nueva.Etiqueta}", "fi-rr-filter"));
            }
        }

        await PublicarHitosAsync(canal, yo, hitos, ct);
        return await ObtenerAsync(canalId, ct);
    }

    public async Task<bool> ArchivarAsync(Guid canalId, bool archivar, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null || yo.Clase != ClaseMiembroCanal.Interno) return false;
        var canal = await _db.Canales.FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return false;
        if (canal.Archivado == archivar) return true;
        var a = await ActorAsync(ct);
        // El hito se escribe con el canal aun abierto (archivar) o ya abierto (restaurar): queda como ultimo mensaje.
        canal.Archivado = archivar;
        var hito = archivar
            ? Hito(canalId, $"{a.Nombre} archiv\u00f3 el canal: queda de solo lectura, sin avisos ni enlaces para externos", "fi-rr-archive")
            : Hito(canalId, $"{a.Nombre} restaur\u00f3 el canal", "fi-rr-box-open");
        await PublicarHitosAsync(canal, yo, new() { hito }, ct);
        return true;
    }

    public async Task<bool> SilenciarAsync(Guid canalId, bool silenciar, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return false;
        if (yo.Silenciado != silenciar)
        {
            yo.Silenciado = silenciar;
            await _db.SaveChangesAsync(ct);
        }
        return true;
    }

    public async Task<bool> SalirAsync(Guid canalId, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return false;
        var canal = await _db.Canales.FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return false;
        var otrosInternos = await _db.CanalMiembros.CountAsync(m => m.CanalId == canalId && m.Id != yo.Id && m.Clase == ClaseMiembroCanal.Interno, ct);
        if (otrosInternos == 0)
            throw new InvalidOperationException("Eres el \u00fanico integrante del equipo en este canal. Si ya no se usa, arch\u00edvalo: as\u00ed la conversaci\u00f3n no se pierde.");
        _db.CanalMiembros.Remove(yo);   // sus lecturas por hilo caen en cascada; sus mensajes quedan en el historial
        var hito = Hito(canalId, $"{yo.Nombre} sali\u00f3 del canal", "fi-rr-exit");
        _db.CanalMensajes.Add(hito);
        await _db.SaveChangesAsync(ct);
        canal.UltimoMensajeAt = hito.CreatedAt;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Guarda los cambios y los hitos; quien hizo el cambio ya los vio (no le cuentan como no leidos).</summary>
    private async Task PublicarHitosAsync(Canal canal, CanalMiembro yo, List<CanalMensaje> hitos, CancellationToken ct)
    {
        foreach (var h in hitos) _db.CanalMensajes.Add(h);
        await _db.SaveChangesAsync(ct);
        if (hitos.Count == 0) return;
        var ultimo = hitos.Max(h => h.CreatedAt);
        canal.UltimoMensajeAt = ultimo;
        if (yo.UltimaLecturaAt is null || yo.UltimaLecturaAt < ultimo) yo.UltimaLecturaAt = ultimo;
        await _db.SaveChangesAsync(ct);
    }
}
