using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.Documentos.Expedientes;

/// <summary>Ver <see cref="IUnidadExpedienteDocumentos"/>. Refleja unidad_documentos.</summary>
public sealed class UnidadExpedienteDocumentosService : RegistroExpedienteDocumentosBase, IUnidadExpedienteDocumentos
{
    public UnidadExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaUnidad;
    protected override string OrigenTipo => ExpedienteReglas.OrigenUnidad;

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        var u = await Db.UnidadesPrivadas.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Numero }).FirstOrDefaultAsync(ct);
        if (u is null) return null;
        // La cantidad de unidades hace util el nombre "Unidad 1-0101" tambien fuera de su carpeta (Archivo central).
        return ("Unidad " + u.Numero, u.Numero is { Length: > 40 } ? u.Numero[..40] : u.Numero, "de la unidad " + u.Numero);
    }

    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
        => await Db.UnidadDocumentos.AsNoTracking().Where(d => d.UnidadId == id)
            .Select(d => new ArchivoAReflejar(d.Url, d.Nombre, null, d.Tamano, d.CreatedBy, d.CreatedAt)).ToListAsync(ct);
}

/// <summary>
/// Registros cuyo id es una persona o empresa del Directorio: reflejan directorio_adjuntos. Personas y empresas son
/// GLOBALES: <see cref="PerteneceAsync"/> exige el vinculo con la copropiedad actual (si no, otra copropiedad podria
/// crear el expediente de alguien ajeno y ver su nombre).
/// </summary>
public abstract class DirectorioExpedienteDocumentosBase : RegistroExpedienteDocumentosBase
{
    protected DirectorioExpedienteDocumentosBase(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected abstract string Singular { get; }

    /// <summary>La persona/empresa es de este modulo en la copropiedad actual. Null = no pertenece.</summary>
    protected abstract Task<EntidadDirectorio?> PerteneceAsync(Guid id, CancellationToken ct);

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        if (await PerteneceAsync(id, ct) is not { } tipo) return null;
        string? nombre, doc;
        if (tipo == EntidadDirectorio.Empresa)
        {
            var e = await Db.Empresas.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.RazonSocial, x.NombreComercial, x.Nit }).FirstOrDefaultAsync(ct);
            if (e is null) return null;
            nombre = string.IsNullOrWhiteSpace(e.NombreComercial) ? e.RazonSocial : e.NombreComercial; doc = e.Nit;
        }
        else
        {
            var p = await Db.Personas.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.Nombres, x.Apellidos, x.Documento }).FirstOrDefaultAsync(ct);
            if (p is null) return null;
            nombre = (p.Nombres + " " + p.Apellidos).Trim(); doc = p.Documento;
        }
        // Sin codigo a proposito: el documento de identidad no se publica en el arbol de Documentos.
        var nom = string.IsNullOrWhiteSpace(nombre) ? Singular + " " + doc : nombre.Trim();
        return (nom, null, "de " + nom);
    }

    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
        => await Db.DirectorioAdjuntos.AsNoTracking().Where(a => a.EntidadId == id)
            .Select(a => new ArchivoAReflejar(a.Url, a.Nombre, a.ContentType, a.TamanoBytes, a.CreatedBy, a.CreatedAt)).ToListAsync(ct);
}

/// <summary>Ver <see cref="IResidenteExpedienteDocumentos"/>: persona o empresa vinculada a una unidad, o persona del Directorio de la copropiedad.</summary>
public sealed class ResidenteExpedienteDocumentosService : DirectorioExpedienteDocumentosBase, IResidenteExpedienteDocumentos
{
    public ResidenteExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaResidente;
    protected override string OrigenTipo => ExpedienteReglas.OrigenResidente;
    protected override string Singular => "Residente";

    protected override async Task<EntidadDirectorio?> PerteneceAsync(Guid id, CancellationToken ct)
    {
        // Un residente puede ser persona o empresa (dueno juridico): lo dice su vinculo con la unidad.
        if (await Db.UnidadPersonas.AnyAsync(x => x.EmpresaId == id, ct)) return EntidadDirectorio.Empresa;
        if (await Db.UnidadPersonas.AnyAsync(x => x.PersonaId == id, ct)) return EntidadDirectorio.Persona;
        return await Db.DirectorioVinculos.AnyAsync(v => v.EntidadTipo == EntidadDirectorio.Persona && v.EntidadId == id, ct)
            ? EntidadDirectorio.Persona : null;
    }
}

/// <summary>Ver <see cref="ITerceroExpedienteDocumentos"/>: persona o empresa con vinculo en el Directorio de la copropiedad.</summary>
public sealed class TerceroExpedienteDocumentosService : DirectorioExpedienteDocumentosBase, ITerceroExpedienteDocumentos
{
    public TerceroExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaTercero;
    protected override string OrigenTipo => ExpedienteReglas.OrigenTercero;
    protected override string Singular => "Tercero";

    protected override async Task<EntidadDirectorio?> PerteneceAsync(Guid id, CancellationToken ct)
        => await Db.DirectorioVinculos.AsNoTracking().Where(v => v.EntidadId == id)
            .Select(v => (EntidadDirectorio?)v.EntidadTipo).FirstOrDefaultAsync(ct);
}

/// <summary>Ver <see cref="IUsuarioExpedienteDocumentos"/>: persona con usuario en la copropiedad.</summary>
public sealed class UsuarioExpedienteDocumentosService : DirectorioExpedienteDocumentosBase, IUsuarioExpedienteDocumentos
{
    public UsuarioExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaUsuario;
    protected override string OrigenTipo => ExpedienteReglas.OrigenUsuario;
    protected override string Singular => "Usuario";

    protected override async Task<EntidadDirectorio?> PerteneceAsync(Guid id, CancellationToken ct)
        => await Db.UsuariosTenant.AnyAsync(x => x.PersonaId == id, ct) ? EntidadDirectorio.Persona : null;
}
