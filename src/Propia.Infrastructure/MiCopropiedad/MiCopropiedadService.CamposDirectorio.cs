using Microsoft.EntityFrameworkCore;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.MiCopropiedad;

// Campos propios del Directorio de terceros (manual Terceros, hallazgo T21). Catalogo PROPIO, separado del de
// Residentes (personas de unidad): el valor cuelga de la persona o la empresa en la copropiedad, tenga o no
// unidad. Calcado de la seccion de PERSONAS de MiCopropiedadService.CamposVinculados.cs.
public partial class MiCopropiedadService
{
    public async Task<IReadOnlyList<DirectorioCampoDefinicionDto>> ListCamposDefDirectorioAsync(CancellationToken ct)
        => await _db.DirectorioCamposDefiniciones.AsNoTracking().OrderBy(d => d.Orden).ThenBy(d => d.Label)
            .Select(d => new DirectorioCampoDefinicionDto(d.Id, d.Label, d.Orden, d.Tipo, d.Opciones, d.Descripcion)).ToListAsync(ct);

    public async Task<DirectorioCampoDefinicionDto> CrearCampoDefDirectorioAsync(CrearCampoDefinicionRequest req, CancellationToken ct)
    {
        if (_tenant.CurrentTenantId is not Guid tid) throw new InvalidOperationException("Sin copropiedad activa.");
        var label = (req.Label ?? "").Trim();
        if (string.IsNullOrWhiteSpace(label)) throw new InvalidOperationException("El nombre del campo es obligatorio.");
        if (label.Length > 80) label = label[..80];
        var existente = await _db.DirectorioCamposDefiniciones.FirstOrDefaultAsync(d => d.Label.ToLower() == label.ToLower(), ct);
        if (existente is not null) return new DirectorioCampoDefinicionDto(existente.Id, existente.Label, existente.Orden, existente.Tipo, existente.Opciones, existente.Descripcion);
        var maxOrden = await _db.DirectorioCamposDefiniciones.AnyAsync(ct) ? await _db.DirectorioCamposDefiniciones.MaxAsync(d => d.Orden, ct) : 0;
        var def = new DirectorioCampoDefinicion
        {
            TenantId = tid, Label = label, Orden = maxOrden + 1, Tipo = req.Tipo,
            Opciones = await OpcionesDirectorioAsync(req.Tipo, req.Opciones, null, ct),
            Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim()
        };
        _db.DirectorioCamposDefiniciones.Add(def);
        await _db.SaveChangesAsync(ct);
        return new DirectorioCampoDefinicionDto(def.Id, def.Label, def.Orden, def.Tipo, def.Opciones, def.Descripcion);
    }

    public async Task<bool> ActualizarCampoDefDirectorioAsync(Guid definicionId, ActualizarCampoDefinicionRequest req, CancellationToken ct)
    {
        var def = await _db.DirectorioCamposDefiniciones.FirstOrDefaultAsync(d => d.Id == definicionId, ct);
        if (def is null) return false;
        var label = (req.Label ?? "").Trim();
        if (string.IsNullOrWhiteSpace(label)) throw new InvalidOperationException("El nombre del campo es obligatorio.");
        if (label.Length > 80) label = label[..80];
        def.Label = label; def.Tipo = req.Tipo; def.Orden = req.Orden;
        def.Opciones = await OpcionesDirectorioAsync(req.Tipo, req.Opciones, def.Id, ct);
        def.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCampoDefDirectorioAsync(Guid definicionId, CancellationToken ct)
    {
        var def = await _db.DirectorioCamposDefiniciones.FirstOrDefaultAsync(d => d.Id == definicionId, ct);
        if (def is null) return false;
        _db.DirectorioCamposDefiniciones.Remove(def);   // los valores caen por FK en cascada
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<DirectorioCampoValorFlatDto>> ListTodosCamposValoresDirectorioAsync(CancellationToken ct)
    {
        var valores = await _db.DirectorioCamposValores.AsNoTracking().Where(v => v.Valor != null && v.Valor != "")
            .Select(v => new { v.EntidadId, v.DefinicionId, v.Valor }).ToListAsync(ct);
        var res = valores.Select(v => new DirectorioCampoValorFlatDto(v.EntidadId, v.DefinicionId, v.Valor)).ToList();
        var defs = await _db.DirectorioCamposDefiniciones.AsNoTracking().Select(d => new { d.Id, d.Tipo, d.Opciones }).ToListAsync(ct);
        if (defs.Any(d => d.Tipo == TipoCampoTablero.Formula))
        {
            // Formulas: se calculan para todas las personas/empresas del directorio de la copropiedad.
            var ids = await _db.DirectorioVinculos.AsNoTracking().Select(v => v.EntidadId).Distinct().ToListAsync(ct);
            var calc = ComputarFormulasPropiasFlat(
                defs.Select(d => (d.Id, d.Tipo, d.Opciones)).ToList(),
                valores.Select(v => (v.EntidadId, v.DefinicionId, v.Valor)).ToList(), ids);
            res.AddRange(calc.Select(c => new DirectorioCampoValorFlatDto(c.RegistroId, c.DefId, c.Valor)));
        }
        return res;
    }

    public async Task<bool> SetCampoValorDirectorioAsync(Guid entidadId, Guid definicionId, SetCampoValorRequest req, CancellationToken ct)
    {
        if (_tenant.CurrentTenantId is not Guid tid) throw new InvalidOperationException("Sin copropiedad activa.");
        var def = await _db.DirectorioCamposDefiniciones.AsNoTracking().FirstOrDefaultAsync(d => d.Id == definicionId, ct);
        if (def is null) return false;
        // personas/empresas son globales: el valor solo se guarda si la entidad pertenece a ESTA copropiedad
        // (vinculo de directorio o vinculo a una unidad; ambas tablas filtradas por tenant).
        var tipo = await TipoEntidadDirectorioAsync(entidadId, ct);
        if (tipo is null) return false;
        var valor = string.IsNullOrWhiteSpace(req.Valor) ? null : req.Valor.Trim();
        await CamposAvanzados.ValidarValorAsync(_db, def.Tipo, valor, ct);
        var existente = await _db.DirectorioCamposValores.FirstOrDefaultAsync(v => v.DefinicionId == definicionId && v.EntidadId == entidadId, ct);
        if (existente is null)
            _db.DirectorioCamposValores.Add(new DirectorioCampoValor
            { TenantId = tid, DefinicionId = definicionId, EntidadTipo = tipo.Value, EntidadId = entidadId, Valor = valor });
        else existente.Valor = valor;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<EntidadDirectorio?> TipoEntidadDirectorioAsync(Guid entidadId, CancellationToken ct)
    {
        var v = await _db.DirectorioVinculos.AsNoTracking().Where(x => x.EntidadId == entidadId)
            .Select(x => (EntidadDirectorio?)x.EntidadTipo).FirstOrDefaultAsync(ct);
        if (v is not null) return v;
        if (await _db.UnidadPersonas.AnyAsync(up => up.PersonaId == entidadId, ct)) return EntidadDirectorio.Persona;
        if (await _db.UnidadPersonas.AnyAsync(up => up.EmpresaId == entidadId, ct)) return EntidadDirectorio.Empresa;
        return null;
    }

    private async Task<string?> OpcionesDirectorioAsync(TipoCampoTablero tipo, string? opciones, Guid? excluirId, CancellationToken ct)
    {
        if (tipo != TipoCampoTablero.Formula) return NormalizarOpcionesCampo(tipo, opciones);
        var defs = (await _db.DirectorioCamposDefiniciones.AsNoTracking().Where(d => excluirId == null || d.Id != excluirId)
            .Select(d => new { d.Id, d.Tipo }).ToListAsync(ct)).ToDictionary(d => d.Id, d => d.Tipo);
        return PrepararOpcionesFormulaPropios(tipo, opciones, defs);
    }
}
