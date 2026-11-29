using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Domain.Entities;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Documentos;

/// <summary>
/// Siembra el modelo "General" (ModeloDirectorioGeneral) cuando A&D aun no tiene ningun modelo de directorio. Tablas
/// globales; idempotente (si dos procesos siembran a la vez, el indice unico por nombre rechaza al segundo).
/// </summary>
public static class ModeloDirectorioSemilla
{
    public static async Task AsegurarAsync(PropiaDbContext db, CancellationToken ct)
    {
        if (await db.ModelosDirectorio.AnyAsync(ct)) return;
        var m = Construir(ModeloDirectorioGeneral.Nombre,
            "Estructura de Expedientes con la que nace cada copropiedad: una carpeta por m\u00f3dulo (PQRSD, Contratos, Seguros, Tareas, Equipos, Zonas comunes, Asambleas) m\u00e1s Financieros y Legal y constituci\u00f3n.",
            ModeloDirectorioGeneral.Definicion());
        m.EsPorDefecto = true;
        db.ModelosDirectorio.Add(m);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (!await db.ModelosDirectorio.AnyAsync(ct)) throw;
        }
    }

    /// <summary>Arma el modelo (sin guardar) a partir de una definicion en datos.</summary>
    public static ModeloDirectorio Construir(string nombre, string? descripcion, IReadOnlyList<ModeloCarpetaDef> def)
    {
        var m = new ModeloDirectorio { Nombre = nombre, Descripcion = descripcion };
        void Agregar(IReadOnlyList<ModeloCarpetaDef> lista, Guid? parentId)
        {
            var o = 0;
            foreach (var d in lista)
            {
                var c = new ModeloDirectorioCarpeta
                {
                    ModeloId = m.Id,
                    ParentId = parentId,
                    Nombre = d.Nombre,
                    Descripcion = d.Descripcion,
                    Orden = o++,
                    Sistema = parentId is null ? d.Sistema : null,
                    EsPlantillaRegistro = d.Plantilla,
                    RolVista = d.Plantilla ? d.Rol : null
                };
                var k = 0;
                foreach (var cf in d.Campos ?? Array.Empty<ModeloCampoDef>())
                    c.Campos.Add(new ModeloDirectorioCampo { CarpetaId = c.Id, Label = cf.Label, Tipo = cf.Tipo, Descripcion = cf.Descripcion, Opciones = cf.Opciones, Obligatorio = cf.Obligatorio, Orden = k++ });
                var j = 0;
                foreach (var dd in d.Documentos ?? Array.Empty<ModeloDocumentoDef>())
                    c.Documentos.Add(new ModeloDirectorioDocumento { CarpetaId = c.Id, Nombre = dd.Nombre, Obligatorio = dd.Obligatorio, Orden = j++ });
                m.Carpetas.Add(c);
                Agregar(d.Hijas ?? Array.Empty<ModeloCarpetaDef>(), c.Id);
            }
        }
        Agregar(def, null);
        return m;
    }
}
