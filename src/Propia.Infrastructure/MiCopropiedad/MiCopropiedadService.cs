using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.MiCopropiedad;

public partial class MiCopropiedadService : IMiCopropiedadService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly Storage.IBlobStorage _blob;
    private readonly Application.Directorio.IDirectorioService _dir;
    public MiCopropiedadService(PropiaDbContext db, ITenantContext tenant, Storage.IBlobStorage blob,
        Application.UsuariosAccesos.ISeedUsuarioRolService seed,
        Application.Directorio.IDirectorioService dir)
    {
        _db = db;
        _tenant = tenant;
        _blob = blob;
        // R5 (manual Residentes): agregar un residente ya no crea usuario por debajo; el acceso se da
        // desde la ficha. El parametro se conserva para no romper el registro en DI ni las pruebas.
        _ = seed;
        _dir = dir;
    }

}
