using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Documentos;

/// <summary>
/// Lleva un modelo de directorio (Super Admin) a la copropiedad ACTIVA (el llamador fija el tenant). Solo AGREGA:
/// - carpeta del modelo ya copiada (folders.modelo_carpeta_id) -> se agregan los metadatos que le falten (por nombre);
/// - si no, se ADOPTA la carpeta existente equivalente (raiz del mismo modulo, o mismo nombre bajo el mismo padre,
///   sin tildes ni mayusculas) para no duplicar la estructura base vieja;
/// - si no existe, se crea con sus metadatos y documentos esperados (y su radicado RAD, como la siembra anterior).
/// Nunca renombra, mueve ni borra. Las hijas marcadas "plantilla por registro" no se crean como carpetas: alimentan la
/// plantilla del expediente por registro de la copropiedad (folder_plantilla_subcarpetas) solo si aun no tiene la suya.
/// </summary>
public sealed class ModeloDirectorioAplicador
{
    private readonly PropiaDbContext _db;

    public ModeloDirectorioAplicador(PropiaDbContext db) => _db = db;

    /// <summary>Modelo por defecto; si A&D aun no tiene ninguno, siembra "General" (idempotente).</summary>
    public static async Task<ModeloDirectorio?> ModeloPorDefectoAsync(PropiaDbContext db, CancellationToken ct)
    {
        await ModeloDirectorioSemilla.AsegurarAsync(db, ct);
        return await db.ModelosDirectorio.AsNoTracking().Where(m => m.Activo)
            .OrderByDescending(m => m.EsPorDefecto).ThenBy(m => m.CreatedAt).FirstOrDefaultAsync(ct);
    }

    /// <summary>Subcarpetas de la plantilla por registro de un modulo en el modelo por defecto (vacia si no hay).</summary>
    public static async Task<List<(string Nombre, RolVistaFolder Rol)>> PlantillaPorDefectoAsync(PropiaDbContext db, string sistema, CancellationToken ct)
    {
        var m = await ModeloPorDefectoAsync(db, ct);
        if (m is null) return new();
        var raiz = await db.ModeloDirectorioCarpetas.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ModeloId == m.Id && c.ParentId == null && c.Sistema == sistema, ct);
        if (raiz is null) return new();
        return (await db.ModeloDirectorioCarpetas.AsNoTracking()
                .Where(c => c.ParentId == raiz.Id && c.EsPlantillaRegistro).OrderBy(c => c.Orden).ToListAsync(ct))
            .Select(c => (c.Nombre, c.RolVista ?? RolVistaFolder.Escritura)).ToList();
    }

    /// <summary>Aplica el modelo (null = el por defecto) a la copropiedad activa y guarda. Devuelve lo agregado.</summary>
    public async Task<ModeloAplicacionDto> AplicarAsync(Guid tenantId, Guid? modeloId, CancellationToken ct)
    {
        var modelo = modeloId is { } mid
            ? await _db.ModelosDirectorio.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mid, ct)
            : await ModeloPorDefectoAsync(_db, ct);
        if (modelo is null) return new ModeloAplicacionDto(0, 0, 0, 0, 0);

        var carpetas = await _db.ModeloDirectorioCarpetas.AsNoTracking().Where(c => c.ModeloId == modelo.Id)
            .Include(c => c.Campos).Include(c => c.Documentos).ToListAsync(ct);
        var hijasDe = carpetas.GroupBy(c => c.ParentId ?? Guid.Empty).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Orden).ToList());
        var idsModelo = carpetas.Select(c => c.Id).ToHashSet();

        var folders = await _db.Folders.ToListAsync(ct);
        var labels = (await _db.FolderCampoDefiniciones.Where(c => c.FolderId != null).Select(c => new { c.FolderId, c.Label }).ToListAsync(ct))
            .GroupBy(c => c.FolderId!.Value).ToDictionary(g => g.Key, g => g.Select(x => Norm(x.Label)).ToHashSet());

        // Radicado RAD-AAAA-NNNN de las carpetas nuevas (consecutivo anual de la copropiedad, como la siembra anterior).
        var anio = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).Year;
        var pref = $"RAD-{anio}-";
        var rad = folders.Where(f => f.Radicado != null && f.Radicado.StartsWith(pref))
            .Select(f => int.TryParse(f.Radicado.AsSpan(pref.Length), out var n) ? n : 0).DefaultIfEmpty(0).Max();

        int creadas = 0, adoptadas = 0, campos = 0, docs = 0;

        void Procesar(ModeloDirectorioCarpeta c, Folder? padre)
        {
            if (c.EsPlantillaRegistro) return;
            var f = folders.FirstOrDefault(x => x.ModeloCarpetaId == c.Id);
            if (f is null)
            {
                // Adoptables: sin vinculo, o ligadas a una carpeta de OTRO modelo (se aplico otro modelo antes).
                var hermanas = folders.Where(x => x.ParentId == padre?.Id && !x.EsExpedienteRaiz
                    && (x.ModeloCarpetaId == null || !idsModelo.Contains(x.ModeloCarpetaId.Value))).ToList();
                f = (c.Sistema is not null ? hermanas.FirstOrDefault(x => x.Sistema == c.Sistema) : null)
                    ?? hermanas.FirstOrDefault(x => Norm(x.Nombre) == Norm(c.Nombre));
                if (f is not null)
                {
                    f.ModeloCarpetaId = c.Id;
                    if (c.Sistema is not null && f.Sistema is null) f.Sistema = c.Sistema;
                    adoptadas++;
                }
            }
            if (f is null)
            {
                f = new Folder
                {
                    TenantId = tenantId,
                    ParentId = padre?.Id,
                    Nombre = c.Nombre,
                    Descripcion = c.Descripcion,
                    Sistema = c.Sistema,
                    Codigo = c.Sistema == ExpedienteReglas.SistemaPqrsd ? "PQRSD" : null,
                    ModeloCarpetaId = c.Id,
                    Orden = (folders.Where(x => x.ParentId == padre?.Id).Select(x => (int?)x.Orden).Max() ?? -1) + 1,
                    Radicado = $"{pref}{++rad:D4}"
                };
                _db.Folders.Add(f);
                folders.Add(f);
                creadas++;
                var o = 0;
                foreach (var d in c.Documentos.OrderBy(d => d.Orden))
                {
                    _db.FolderDocumentos.Add(new FolderDocumento { TenantId = tenantId, FolderId = f.Id, Nombre = d.Nombre, Obligatorio = d.Obligatorio, Orden = o++ });
                    docs++;
                }
            }

            if (!labels.TryGetValue(f.Id, out var tiene)) labels[f.Id] = tiene = new HashSet<string>();
            var orden = tiene.Count;
            foreach (var k in c.Campos.OrderBy(k => k.Orden))
            {
                if (!tiene.Add(Norm(k.Label))) continue;
                _db.FolderCampoDefiniciones.Add(new FolderCampoDefinicion
                {
                    TenantId = tenantId,
                    FolderId = f.Id,
                    Label = k.Label,
                    Tipo = k.Tipo,
                    Opciones = k.Opciones,
                    Descripcion = k.Descripcion,
                    Obligatorio = k.Obligatorio,
                    Orden = orden++,
                    Decimales = k.Decimales
                });
                campos++;
            }

            if (hijasDe.TryGetValue(c.Id, out var hijas)) foreach (var h in hijas) Procesar(h, f);
        }

        if (hijasDe.TryGetValue(Guid.Empty, out var raices)) foreach (var r in raices) Procesar(r, null);

        // Plantilla del expediente por registro de cada modulo: solo se SIEMBRA si la copropiedad aun no tiene la suya.
        // Desde la Ola 2 la copropiedad la edita (renombra, quita, cambia permisos): reponer "lo que falta por nombre"
        // le desharia esos cambios en cada propagacion.
        var plantillas = 0;
        var actuales = await _db.FolderPlantillaSubcarpetas.ToListAsync(ct);
        foreach (var r in (raices ?? new()).Where(r => r.Sistema is not null))
        {
            var propias = actuales.Where(p => p.Sistema == r.Sistema).ToList();
            if (propias.Count > 0) continue;
            var orden = propias.Select(p => (int?)p.Orden).Max() ?? -1;
            foreach (var h in (hijasDe.TryGetValue(r.Id, out var hs) ? hs : new()).Where(h => h.EsPlantillaRegistro))
            {
                if (propias.Any(p => Norm(p.Nombre) == Norm(h.Nombre))) continue;
                var fila = new FolderPlantillaSubcarpeta { TenantId = tenantId, Sistema = r.Sistema!, Nombre = h.Nombre, RolVista = h.RolVista ?? RolVistaFolder.Escritura, Orden = ++orden };
                _db.FolderPlantillaSubcarpetas.Add(fila);
                propias.Add(fila);
                plantillas++;
            }
        }

        await _db.SaveChangesAsync(ct);
        return new ModeloAplicacionDto(creadas, adoptadas, campos, docs, plantillas);
    }

    /// <summary>Comparacion de nombres sin mayusculas, tildes ni espacios sobrantes.</summary>
    public static string Norm(string? s)
    {
        var t = (s ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(t.Length);
        foreach (var ch in t) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
