using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.MiCopropiedad;
using Propia.Application.Presupuesto;
using Propia.Application.Cartera;
using Propia.Domain.Enums;
using Propia.Infrastructure.Storage;

namespace Propia.Api.Controllers;

/// <summary>
/// Endpoints del modulo 2.3 Mi Copropiedad - ficha viva de la PH.
/// Toda accion opera sobre el tenant activo del JWT (TenantMiddleware lo setea).
/// RLS garantiza aislamiento entre copropiedades.
/// </summary>
[ApiController]
[Route("api/mi-copropiedad")]

[Authorize]
public class MiCopropiedadController : ControllerBase
{
    private readonly IMiCopropiedadService _svc;
    private readonly IPresupuestoService _presupuesto;
    private readonly ICarteraService _cartera;
    private readonly IBlobStorage _storage;
    private readonly IDistribucionImportService _import;
    private readonly IPlantillasService _plantillas;
    private readonly IUnidadesPlantillaService _plantillaCarga;
    private readonly IUnidadesCargaImportService _cargaImport;

    public MiCopropiedadController(IMiCopropiedadService svc, IPresupuestoService presupuesto, ICarteraService cartera, IBlobStorage storage, IDistribucionImportService import, IPlantillasService plantillas, IUnidadesPlantillaService plantillaCarga, IUnidadesCargaImportService cargaImport)
    {
        _svc = svc;
        _presupuesto = presupuesto;
        _cartera = cartera;
        _storage = storage;
        _import = import;
        _plantillas = plantillas;
        _plantillaCarga = plantillaCarga;
        _cargaImport = cargaImport;
    }

    private const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    // ---------- Resumen ----------
    [HttpGet("resumen")]
    public async Task<IActionResult> GetResumen(CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        var r = await _svc.GetResumenAsync(tenantId.Value, ct);
        return r is null ? NotFound() : Ok(r);
    }

    /// <summary>Ola C (2026-12-12): conteos para la guia de primeros pasos de Mi Copropiedad.</summary>
    [HttpGet("primeros-pasos")]
    public async Task<IActionResult> GetPrimerosPasos(CancellationToken ct)
    {
        if (GetTenantId() is null) return BadRequest(new { error = "no_active_tenant" });
        return Ok(await _svc.GetPrimerosPasosAsync(GetPersonaId(), ct));
    }

    // ---------- Seccion 1: Identidad ----------
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("identidad")]
    public async Task<IActionResult> ActualizarIdentidad([FromBody] ActualizarIdentidadRequest req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        try
        {
            var r = await _svc.ActualizarIdentidadAsync(tenantId.Value, req, ct);
            return r is null ? NotFound() : Ok(r);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Link de pago en linea (recaudo) de la copropiedad.
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("link-pago")]
    public async Task<IActionResult> ActualizarLinkPago([FromBody] ActualizarLinkPagoRequest req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        try { return Ok(await _svc.ActualizarLinkPagoAsync(tenantId.Value, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Seccion 2: Distribucion - Carga masiva por plantilla Excel ----------
    /// <summary>Descarga la plantilla .xlsx (Instrucciones + Unidades + Catalogos) con un ejemplo cargable.</summary>
    [HttpGet("distribucion/plantilla")]
    public IActionResult DescargarPlantillaDistribucion()
    {
        var bytes = _import.GenerarPlantilla();
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "plantilla-distribucion-propia.xlsx");
    }

    /// <summary>Descarga la plantilla NUEVA multi-hoja (Unidades/Personas/Vehiculos/Mascotas/Terceros) con
    /// datos de referencia (IDs de las copropiedades del cliente) y listas desplegables validadas.</summary>
    [HttpGet("distribucion/plantilla-carga")]
    public async Task<IActionResult> DescargarPlantillaCarga(CancellationToken ct, [FromQuery] string? scope = null)
    {
        var alcance = scope?.ToLowerInvariant() switch
        {
            "config" => PlantillaCargaScope.Config,
            "residentes" => PlantillaCargaScope.Residentes,
            _ => PlantillaCargaScope.Todas,
        };
        var (bytes, nombre) = await _plantillaCarga.GenerarPlantillaCargaAsync(alcance, ct);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", nombre);
    }

    /// <summary>Procesa la plantilla Excel multi-hoja: carga unidades/personas/vehiculos/mascotas en
    /// una o varias copropiedades del cliente. Devuelve el resumen + errores por fila.</summary>
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("distribucion/importar-carga")]
    [RequestSizeLimit(15 * 1024 * 1024)]
    public async Task<IActionResult> ImportarCarga([FromForm] IFormFile? file, CancellationToken ct, [FromQuery] bool tenantActual = false, [FromQuery] bool reemplazar = false)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "archivo_vacio" });
        try
        {
            await using var s = file.OpenReadStream();
            var res = await _cargaImport.ImportarAsync(s, ct, tenantActual, reemplazar);
            return Ok(res);
        }
        catch (Propia.Infrastructure.MiCopropiedad.ExcelEntradaException ex) { return BadRequest(new { error = "archivo_invalido", detalle = ex.Message }); }
        catch (Exception) { return BadRequest(new { error = "archivo_invalido", detalle = "No se pudo procesar el archivo. Verifica el formato y las columnas." }); }
    }

    /// <summary>Conteo previo (sin escribir) de la carga del hub de Residentes: filas del archivo por hoja
    /// y registros actuales de la copropiedad. Alimenta la confirmacion Agregar/Reemplazar.</summary>
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("distribucion/importar-carga/conteo")]
    [RequestSizeLimit(15 * 1024 * 1024)]
    public async Task<IActionResult> ContarCarga([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "archivo_vacio" });
        try
        {
            await using var s = file.OpenReadStream();
            return Ok(await _cargaImport.ContarAsync(s, ct));
        }
        catch (Exception) { return BadRequest(new { error = "archivo_invalido", detalle = "No se pudo leer el archivo. Verifica el formato y las columnas." }); }
    }

    /// <summary>Procesa la plantilla subida: crea las unidades del tenant. Devuelve el resumen + errores por fila.</summary>
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("distribucion/importar")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> ImportarDistribucion([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "archivo_vacio" });
        try
        {
            await using var s = file.OpenReadStream();
            var res = await _import.ImportarAsync(s, ct);
            return Ok(res);
        }
        catch (Propia.Infrastructure.MiCopropiedad.ExcelEntradaException ex) { return BadRequest(new { error = "archivo_invalido", detalle = ex.Message }); }
        catch (Exception) { return BadRequest(new { error = "archivo_invalido", detalle = "No se pudo procesar el archivo. Verifica el formato y las columnas." }); }
    }

    // ---------- Zonas Comunes - Carga masiva por plantilla ----------
    [HttpGet("zonas/plantilla")]
    public async Task<IActionResult> DescargarPlantillaZonas(CancellationToken ct)
        => File(await _plantillas.GenerarPlantillaZonasAsync(ct), XlsxMime, "plantilla-zonas-propia.xlsx");

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas/importar")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> ImportarZonas([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "archivo_vacio" });
        try { await using var s = file.OpenReadStream(); return Ok(await _plantillas.ImportarZonasAsync(s, ct)); }
        catch (Propia.Infrastructure.MiCopropiedad.ExcelEntradaException ex) { return BadRequest(new { error = "archivo_invalido", detalle = ex.Message }); }
        catch (Exception) { return BadRequest(new { error = "archivo_invalido", detalle = "No se pudo procesar el archivo. Verifica el formato y las columnas." }); }
    }

    // ---------- Equipos y Activos - Carga masiva por plantilla ----------
    [HttpGet("equipos/plantilla")]
    public async Task<IActionResult> DescargarPlantillaEquipos(CancellationToken ct)
        => File(await _plantillas.GenerarPlantillaEquiposAsync(ct), XlsxMime, "plantilla-equipos-propia.xlsx");

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos/importar")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> ImportarEquipos([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "archivo_vacio" });
        try { await using var s = file.OpenReadStream(); return Ok(await _plantillas.ImportarEquiposAsync(s, ct)); }
        catch (Propia.Infrastructure.MiCopropiedad.ExcelEntradaException ex) { return BadRequest(new { error = "archivo_invalido", detalle = ex.Message }); }
        catch (Exception) { return BadRequest(new { error = "archivo_invalido", detalle = "No se pudo procesar el archivo. Verifica el formato y las columnas." }); }
    }

    // ---------- Seccion 2: Distribucion - Unidades ----------
    [HttpGet("unidades")] public async Task<IActionResult> ListUnidades(CancellationToken ct) => Ok(await _svc.ListUnidadesAsync(ct));
    // Modulo Residentes: todas las personas/empresas de las unidades del tenant.
    [HttpGet("residentes")] public async Task<IActionResult> ListResidentes(CancellationToken ct) => Ok(await _svc.ListResidentesAsync(ct));
    /// <summary>Todos los vehiculos de la copropiedad con su unidad (modulo /vehiculos).</summary>
    [HttpGet("vehiculos")] public async Task<IActionResult> ListVehiculos(CancellationToken ct) => Ok(await _svc.ListVehiculosAsync(ct));
    /// <summary>Todas las mascotas de la copropiedad con su unidad (modulo /mascotas).</summary>
    [HttpGet("mascotas")] public async Task<IActionResult> ListMascotas(CancellationToken ct) => Ok(await _svc.ListMascotasAsync(ct));
    [HttpGet("unidades/{id:guid}")]
    public async Task<IActionResult> ObtenerUnidad(Guid id, CancellationToken ct)
    {
        var u = await _svc.ObtenerUnidadAsync(id, ct);
        return u is null ? NotFound() : Ok(u);
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades")]
    public async Task<IActionResult> CrearUnidad([FromBody] CrearUnidadRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearUnidadAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades/{id:guid}")]
    public async Task<IActionResult> ActualizarUnidad(Guid id, [FromBody] ActualizarUnidadRequest req, CancellationToken ct)
    {
        try
        {
            var r = await _svc.ActualizarUnidadAsync(id, req, ct);
            return r is null ? NotFound() : Ok(r);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades/{id:guid}")]
    public async Task<IActionResult> EliminarUnidad(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarUnidadAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>Bitacora de cambios de una unidad (RN-06), para la ficha.</summary>
    [HttpGet("unidades/{id:guid}/bitacora")]
    public async Task<IActionResult> BitacoraUnidad(Guid id, [FromQuery] int limit, CancellationToken ct)
        => Ok(await _svc.ListBitacoraEntidadAsync(id, limit, ct));

    // ---------- Vinculos entre unidades (RN-09) ----------
    [HttpGet("unidades/{id:guid}/vinculos")]
    public async Task<IActionResult> ListVinculos(Guid id, CancellationToken ct) => Ok(await _svc.ListVinculosAsync(id, ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/vinculos")]
    public async Task<IActionResult> CrearVinculo(Guid id, [FromBody] CrearVinculoUnidadRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearVinculoAsync(id, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("vinculos/{id:guid}")]
    public async Task<IActionResult> EliminarVinculo(Guid id, CancellationToken ct)
        => await _svc.EliminarVinculoAsync(id, ct) ? NoContent() : NotFound();

    // ---------- Personas vinculadas a una unidad (Propietario/Residente/Familiar) ----------
    [HttpGet("unidades/{id:guid}/personas")]
    public async Task<IActionResult> ListPersonasUnidad(Guid id, CancellationToken ct)
        => Ok(await _svc.ListPersonasUnidadAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/personas")]
    public async Task<IActionResult> AgregarPersonaUnidad(Guid id, [FromBody] AgregarPersonaUnidadRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.AgregarPersonaUnidadAsync(id, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-personas/{id:guid}")]
    public async Task<IActionResult> EditarPersonaUnidad(Guid id, [FromBody] AgregarPersonaUnidadRequest req, CancellationToken ct)
    {
        try { var r = await _svc.EditarPersonaUnidadAsync(id, req, ct); return r is null ? NotFound() : Ok(r); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-personas/{id:guid}")]
    public async Task<IActionResult> EliminarPersonaUnidad(Guid id, CancellationToken ct)
        => await _svc.EliminarPersonaUnidadAsync(id, ct) ? NoContent() : NotFound();

    // ---------- Campos personalizados de unidad (definicion por copropiedad + valor por unidad) ----------
    [HttpGet("unidades-campos")]
    public async Task<IActionResult> ListCamposDefinicion(CancellationToken ct) => Ok(await _svc.ListCamposDefinicionAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades-campos")]
    public async Task<IActionResult> CrearCampoDefinicion([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearCampoDefinicionAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefinicion(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarCampoDefinicionAsync(definicionId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefinicion(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefinicionAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("unidades/{id:guid}/campos")]
    public async Task<IActionResult> ListCamposUnidad(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposUnidadAsync(id, ct));

    [HttpGet("unidades-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValores(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresAsync(ct));

    // Fase 2: id -> nombre de personas vinculadas al tenant (para render de campos Usuario/Directorio).
    [HttpGet("personas-vinculadas")]
    public async Task<IActionResult> ListPersonasVinculadas(CancellationToken ct) => Ok(await _svc.ListPersonasVinculadasAsync(ct));

    // ---- Configuracion de campos FIJOS del sistema (alias + opciones de lista, ej. Estado) ----
    // 'entidad' elige la ficha: unidad (default, comportamiento historico) | personas | vehiculos
    // | mascotas | terceros. En los PUT la entidad viaja dentro del request.
    [HttpGet("unidades-config")]
    public async Task<IActionResult> ListCamposConfig([FromQuery] string? entidad, CancellationToken ct)
    {
        try { return Ok(await _svc.ListCamposConfigAsync(entidad, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-config")]
    public async Task<IActionResult> GuardarCampoConfig([FromBody] GuardarUnidadCampoConfigRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.GuardarCampoConfigAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Guarda varias filas de config de una vez (lo usa el reordenamiento por drag & drop, que manda
    // la fila completa de cada campo: posicion + visibilidad + alias + tipo + formato).
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-config/lote")]
    public async Task<IActionResult> GuardarCamposConfigLote([FromBody] List<GuardarUnidadCampoConfigRequest> filas, CancellationToken ct)
    {
        try { return Ok(await _svc.GuardarCamposConfigLoteAsync(filas ?? new List<GuardarUnidadCampoConfigRequest>(), ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet("unidades/estados-uso")]
    public async Task<IActionResult> ContarUnidadesPorEstado(CancellationToken ct) => Ok(await _svc.ContarUnidadesPorEstadoAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades/estados/renombrar")]
    public async Task<IActionResult> RenombrarEstado([FromBody] RenombrarEstadoRequest req, CancellationToken ct)
    {
        try { return Ok(new { actualizadas = await _svc.RenombrarEstadoAsync(req.Anterior, req.Nuevo, ct) }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Campos dinamicos tipados de EQUIPOS ----------
    [HttpGet("equipos-campos")]
    public async Task<IActionResult> ListCamposDefEquipo(CancellationToken ct) => Ok(await _svc.ListCamposDefEquipoAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos-campos")]
    public async Task<IActionResult> CrearCampoDefEquipo([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefEquipoAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("equipos-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefEquipo(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefEquipoAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipos-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefEquipo(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefEquipoAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("equipos-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresEquipo(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresEquipoAsync(ct));

    [HttpGet("equipos/{id:guid}/campos-din")]
    public async Task<IActionResult> ListCamposDinEquipo(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposDinEquipoAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("equipos/{id:guid}/campos/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorEquipo(Guid id, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorEquipoDefAsync(id, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos dinamicos tipados de ZONAS ----------
    [HttpGet("zonas-campos")]
    public async Task<IActionResult> ListCamposDefZona(CancellationToken ct) => Ok(await _svc.ListCamposDefZonaAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas-campos")]
    public async Task<IActionResult> CrearCampoDefZona([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefZonaAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("zonas-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefZona(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefZonaAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("zonas-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefZona(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefZonaAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("zonas-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresZona(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresZonaAsync(ct));

    [HttpGet("zonas/{id:guid}/campos-din")]
    public async Task<IActionResult> ListCamposDinZona(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposDinZonaAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("zonas/{id:guid}/campos/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorZona(Guid id, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorZonaDefAsync(id, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos dinamicos tipados de MANTENIMIENTO: PROGRAMACION ----------
    [HttpGet("programacion-campos")]
    public async Task<IActionResult> ListCamposDefProgramacion(CancellationToken ct) => Ok(await _svc.ListCamposDefProgramacionAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("programacion-campos")]
    public async Task<IActionResult> CrearCampoDefProgramacion([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefProgramacionAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("programacion-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefProgramacion(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefProgramacionAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("programacion-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefProgramacion(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefProgramacionAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("programacion-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresProgramacion(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresProgramacionAsync(ct));

    [HttpGet("programaciones/{id:guid}/campos-din")]
    public async Task<IActionResult> ListCamposDinProgramacion(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposDinProgramacionAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("programaciones/{id:guid}/campos/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorProgramacion(Guid id, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorProgramacionDefAsync(id, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos dinamicos tipados de MANTENIMIENTO: INTERVENCION ----------
    [HttpGet("intervencion-campos")]
    public async Task<IActionResult> ListCamposDefIntervencion(CancellationToken ct) => Ok(await _svc.ListCamposDefIntervencionAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("intervencion-campos")]
    public async Task<IActionResult> CrearCampoDefIntervencion([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefIntervencionAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("intervencion-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefIntervencion(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefIntervencionAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("intervencion-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefIntervencion(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefIntervencionAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("intervencion-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresIntervencion(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresIntervencionAsync(ct));

    [HttpGet("intervenciones/{id:guid}/campos-din")]
    public async Task<IActionResult> ListCamposDinIntervencion(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposDinIntervencionAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("intervenciones/{id:guid}/campos/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorIntervencion(Guid id, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorIntervencionDefAsync(id, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos dinamicos tipados de los USUARIOS del tenant ----------
    // El registro del valor es el UsuarioTenant.Id. Rutas planas usuarios-campos / usuarios-campos-valores.
    [HttpGet("usuarios-campos")]
    public async Task<IActionResult> ListCamposDefUsuario(CancellationToken ct) => Ok(await _svc.ListCamposDefUsuarioAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("usuarios-campos")]
    public async Task<IActionResult> CrearCampoDefUsuario([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefUsuarioAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("usuarios-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefUsuario(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefUsuarioAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("usuarios-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefUsuario(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefUsuarioAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("usuarios-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresUsuario(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresUsuarioAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("usuarios-campos-valores/{registroId:guid}/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorUsuario(Guid registroId, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorUsuarioDefAsync(registroId, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos dinamicos tipados de las PERSONAS de una unidad ----------
    // Rutas planas {t}-campos / {t}-campos-valores para no chocar con el endpoint legacy
    // unidades-personas/{id}/campos (campo suelto Label/Valor, que se conserva tal cual).
    [HttpGet("personas-campos")]
    public async Task<IActionResult> ListCamposDefPersona(CancellationToken ct) => Ok(await _svc.ListCamposDefPersonaAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("personas-campos")]
    public async Task<IActionResult> CrearCampoDefPersona([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefPersonaAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("personas-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefPersona(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefPersonaAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("personas-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefPersona(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefPersonaAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("personas-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresPersona(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresPersonaAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("personas-campos-valores/{registroId:guid}/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorPersona(Guid registroId, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorPersonaDefAsync(registroId, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos propios del DIRECTORIO de terceros (catalogo propio; valor por persona o empresa) ----------
    // T21: un proveedor sin unidad o una empresa tambien tienen campos propios. Permisos del modulo Directorio.
    [HttpGet("directorio-campos")]
    public async Task<IActionResult> ListCamposDefDirectorio(CancellationToken ct) => Ok(await _svc.ListCamposDefDirectorioAsync(ct));

    [RequierePermiso(ModuloCodigo.Directorio, AccionPermiso.Crear)]
    [HttpPost("directorio-campos")]
    public async Task<IActionResult> CrearCampoDefDirectorio([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefDirectorioAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.Directorio, AccionPermiso.Editar)]
    [HttpPut("directorio-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefDirectorio(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefDirectorioAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.Directorio, AccionPermiso.Eliminar)]
    [HttpDelete("directorio-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefDirectorio(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefDirectorioAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("directorio-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresDirectorio(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresDirectorioAsync(ct));

    [RequierePermiso(ModuloCodigo.Directorio, AccionPermiso.Editar)]
    [HttpPut("directorio-campos-valores/{entidadId:guid}/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorDirectorio(Guid entidadId, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    {
        try { return await _svc.SetCampoValorDirectorioAsync(entidadId, definicionId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Campos dinamicos tipados de los VEHICULOS (placas) de una unidad ----------
    [HttpGet("vehiculos-campos")]
    public async Task<IActionResult> ListCamposDefVehiculo(CancellationToken ct) => Ok(await _svc.ListCamposDefVehiculoAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("vehiculos-campos")]
    public async Task<IActionResult> CrearCampoDefVehiculo([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefVehiculoAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("vehiculos-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefVehiculo(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefVehiculoAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("vehiculos-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefVehiculo(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefVehiculoAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("vehiculos-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresVehiculo(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresVehiculoAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("vehiculos-campos-valores/{registroId:guid}/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorVehiculo(Guid registroId, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorVehiculoDefAsync(registroId, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos dinamicos tipados de las MASCOTAS de una unidad ----------
    [HttpGet("mascotas-campos")]
    public async Task<IActionResult> ListCamposDefMascota(CancellationToken ct) => Ok(await _svc.ListCamposDefMascotaAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("mascotas-campos")]
    public async Task<IActionResult> CrearCampoDefMascota([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefMascotaAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("mascotas-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefMascota(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefMascotaAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("mascotas-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefMascota(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefMascotaAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("mascotas-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresMascota(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresMascotaAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("mascotas-campos-valores/{registroId:guid}/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorMascota(Guid registroId, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorMascotaDefAsync(registroId, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    // ---------- Campos dinamicos tipados de los TERCEROS (empleadas) de una unidad ----------
    [HttpGet("terceros-campos")]
    public async Task<IActionResult> ListCamposDefTercero(CancellationToken ct) => Ok(await _svc.ListCamposDefTerceroAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("terceros-campos")]
    public async Task<IActionResult> CrearCampoDefTercero([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    { try { return Created("", await _svc.CrearCampoDefTerceroAsync(req, ct)); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("terceros-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarCampoDefTercero(Guid definicionId, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    { try { return await _svc.ActualizarCampoDefTerceroAsync(definicionId, req, ct) ? NoContent() : NotFound(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("terceros-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarCampoDefTercero(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoDefTerceroAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("terceros-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresTercero(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresTerceroAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("terceros-campos-valores/{registroId:guid}/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValorTercero(Guid registroId, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    { try { await _svc.SetCampoValorTerceroDefAsync(registroId, definicionId, req, ct); return NoContent(); } catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); } }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades/{id:guid}/campos/{definicionId:guid}")]
    public async Task<IActionResult> SetCampoValor(Guid id, Guid definicionId, [FromBody] SetCampoValorRequest req, CancellationToken ct)
    {
        try { await _svc.SetCampoValorUnidadAsync(id, definicionId, req, ct); return NoContent(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Documentos / anexos de una unidad ----------
    [HttpGet("unidades/{id:guid}/documentos")]
    public async Task<IActionResult> ListDocumentosUnidad(Guid id, CancellationToken ct) => Ok(await _svc.ListDocumentosUnidadAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/documentos")]
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> SubirDocumentoUnidad(Guid id, IFormFile file,
        [FromServices] Propia.Application.Documentos.IUnidadExpedienteDocumentos expedientes, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 10_000_000) return BadRequest(new { error = "Maximo 10 MB." });
        var ext = System.IO.Path.GetExtension(file.FileName);
        var key = $"tenants/{tenantId:N}/unidades/{id:N}/docs/{Guid.NewGuid():N}{ext}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var dto = await _svc.AgregarDocumentoUnidadAsync(id, file.FileName, url, file.Length, ct);
        if (dto is null) return BadRequest(new { error = "No se pudo registrar el documento." });
        // El documento tambien queda en el expediente de la unidad (best-effort: ya quedo guardado).
        try { await expedientes.SincronizarAsync(id, ct); } catch { }
        return Ok(dto);
    }

    /// <summary>Expediente PROPIO de la unidad en Documentos (lo crea si falta y refleja sus documentos). Modo Plano Ola 2.</summary>
    [HttpGet("unidades/{id:guid}/expediente-documentos")]
    public async Task<IActionResult> UnidadExpedienteDocumentos(Guid id,
        [FromServices] Propia.Application.Documentos.IUnidadExpedienteDocumentos expedientes, CancellationToken ct)
        => await expedientes.AsegurarAsync(id, ct) is { } e ? Ok(e) : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-documentos/{docId:guid}")]
    public async Task<IActionResult> EliminarDocumentoUnidad(Guid docId, CancellationToken ct)
        => await _svc.EliminarDocumentoUnidadAsync(docId, ct) ? NoContent() : NotFound();

    // ---------- Prototipo v3: bloques nuevos de la ficha de inmueble ----------
    // Placas habilitadas para ingreso
    [HttpGet("unidades/{id:guid}/placas")]
    public async Task<IActionResult> ListPlacasUnidad(Guid id, CancellationToken ct) => Ok(await _svc.ListPlacasUnidadAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/placas")]
    public async Task<IActionResult> AgregarPlacaUnidad(Guid id, [FromBody] CrearUnidadPlacaRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.AgregarPlacaUnidadAsync(id, req, ct); return dto is null ? NotFound() : Created("", dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-placas/{placaId:guid}")]
    public async Task<IActionResult> ActualizarPlacaUnidad(Guid placaId, [FromBody] ActualizarUnidadPlacaRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.ActualizarPlacaUnidadAsync(placaId, req, ct); return dto is null ? NotFound() : Ok(dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Propietario override (opcional) del vehiculo: PersonaId null = limpiar (vuelve al dueno de la unidad).
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-placas/{placaId:guid}/propietario")]
    public async Task<IActionResult> ActualizarPropietarioPlaca(Guid placaId, [FromBody] ActualizarPropietarioRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarPropietarioPlacaAsync(placaId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-placas/{placaId:guid}")]
    public async Task<IActionResult> EliminarPlacaUnidad(Guid placaId, CancellationToken ct)
        => await _svc.EliminarPlacaUnidadAsync(placaId, ct) ? NoContent() : NotFound();

    // Arriendos y cobros mensuales
    [HttpGet("unidades/{id:guid}/arriendos")]
    public async Task<IActionResult> ListArriendosUnidad(Guid id, CancellationToken ct) => Ok(await _svc.ListArriendosUnidadAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/arriendos")]
    public async Task<IActionResult> AgregarArriendoUnidad(Guid id, [FromBody] CrearUnidadArriendoRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.AgregarArriendoUnidadAsync(id, req, ct); return dto is null ? NotFound() : Created("", dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-arriendos/{arriendoId:guid}")]
    public async Task<IActionResult> EliminarArriendoUnidad(Guid arriendoId, CancellationToken ct)
        => await _svc.EliminarArriendoUnidadAsync(arriendoId, ct) ? NoContent() : NotFound();

    // Mascotas
    [HttpGet("unidades/{id:guid}/mascotas")]
    public async Task<IActionResult> ListMascotasUnidad(Guid id, CancellationToken ct) => Ok(await _svc.ListMascotasUnidadAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/mascotas")]
    public async Task<IActionResult> AgregarMascotaUnidad(Guid id, [FromBody] CrearUnidadMascotaRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.AgregarMascotaUnidadAsync(id, req, ct); return dto is null ? NotFound() : Created("", dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-mascotas/{mascotaId:guid}")]
    public async Task<IActionResult> ActualizarMascotaUnidad(Guid mascotaId, [FromBody] ActualizarUnidadMascotaRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.ActualizarMascotaUnidadAsync(mascotaId, req, ct); return dto is null ? NotFound() : Ok(dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Propietario override (opcional) de la mascota: PersonaId null = limpiar (vuelve al dueno de la unidad).
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades-mascotas/{mascotaId:guid}/propietario")]
    public async Task<IActionResult> ActualizarPropietarioMascota(Guid mascotaId, [FromBody] ActualizarPropietarioRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarPropietarioMascotaAsync(mascotaId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-mascotas/{mascotaId:guid}")]
    public async Task<IActionResult> EliminarMascotaUnidad(Guid mascotaId, CancellationToken ct)
        => await _svc.EliminarMascotaUnidadAsync(mascotaId, ct) ? NoContent() : NotFound();

    // Empleada(s) de servicio
    [HttpGet("unidades/{id:guid}/empleadas")]
    public async Task<IActionResult> ListEmpleadasUnidad(Guid id, CancellationToken ct) => Ok(await _svc.ListEmpleadasUnidadAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/empleadas")]
    public async Task<IActionResult> AgregarEmpleadaUnidad(Guid id, [FromBody] CrearUnidadEmpleadaRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.AgregarEmpleadaUnidadAsync(id, req, ct); return dto is null ? NotFound() : Created("", dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-empleadas/{empleadaId:guid}")]
    public async Task<IActionResult> EliminarEmpleadaUnidad(Guid empleadaId, CancellationToken ct)
        => await _svc.EliminarEmpleadaUnidadAsync(empleadaId, ct) ? NoContent() : NotFound();

    // ---------- Oleada 2: historico de titularidad (propietarios) ----------
    [HttpGet("unidades/{id:guid}/titularidad")]
    public async Task<IActionResult> ListTitularidadUnidad(Guid id, CancellationToken ct) => Ok(await _svc.ListTitularidadUnidadAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/{id:guid}/titularidad")]
    public async Task<IActionResult> AgregarTitularidadUnidad(Guid id, [FromBody] CrearUnidadTitularidadRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.AgregarTitularidadUnidadAsync(id, req, ct); return dto is null ? NotFound() : Created("", dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-titularidad/{titularidadId:guid}")]
    public async Task<IActionResult> EliminarTitularidadUnidad(Guid titularidadId, CancellationToken ct)
        => await _svc.EliminarTitularidadUnidadAsync(titularidadId, ct) ? NoContent() : NotFound();

    // ---------- Oleada 2: campos dinamicos por persona vinculada ----------
    [HttpGet("unidades-personas/{id:guid}/campos")]
    public async Task<IActionResult> ListCamposPersona(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposPersonaAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades-personas/{id:guid}/campos")]
    public async Task<IActionResult> AgregarCampoPersona(Guid id, [FromBody] CrearUnidadPersonaCampoRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.AgregarCampoPersonaAsync(id, req, ct); return dto is null ? NotFound() : Created("", dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("unidades-personas-campos/{campoId:guid}")]
    public async Task<IActionResult> EliminarCampoPersona(Guid campoId, CancellationToken ct)
        => await _svc.EliminarCampoPersonaAsync(campoId, ct) ? NoContent() : NotFound();

    [HttpGet("unidades/{id:guid}/cuota-consolidada")]
    public async Task<IActionResult> GetCuotaConsolidada(Guid id, CancellationToken ct)
    {
        var c = await _svc.GetCuotaConsolidadaAsync(id, ct);
        return c is null ? NotFound() : Ok(c);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/rebalancear-coeficientes")]
    public async Task<IActionResult> RebalancearCoeficientes(CancellationToken ct)
        => Ok(await _svc.RebalancearCoeficientesAsync(ct));

    // ---------- Seccion 2: Tipos personalizados de unidad ----------
    [HttpGet("tipos-unidad")] public async Task<IActionResult> ListTiposUnidad(CancellationToken ct) => Ok(await _svc.ListTiposUnidadCustomAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("tipos-unidad")]
    public async Task<IActionResult> CrearTipoUnidad([FromBody] CrearTipoUnidadCustomRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearTipoUnidadCustomAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("tipos-unidad/{id:guid}")]
    public async Task<IActionResult> RenombrarTipoUnidad(Guid id, [FromBody] RenombrarTipoUnidadRequest req, CancellationToken ct)
    {
        try { return await _svc.RenombrarTipoCustomAsync(id, req.Nombre, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("tipos-unidad/{id:guid}")]
    public async Task<IActionResult> EliminarTipoUnidad(Guid id, CancellationToken ct)
        => await _svc.EliminarTipoUnidadCustomAsync(id, ct) ? NoContent() : NotFound();

    // ---------- Seccion 2: Tipos de coeficiente PH (RN-02) ----------
    [HttpGet("tipos-coeficiente")] public async Task<IActionResult> ListTiposCoef(CancellationToken ct) => Ok(await _svc.ListTiposCoeficienteAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("tipos-coeficiente")]
    public async Task<IActionResult> CrearTipoCoef([FromBody] CrearTipoCoeficienteRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearTipoCoeficienteAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("tipos-coeficiente/{id:guid}")]
    public async Task<IActionResult> EliminarTipoCoef(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarTipoCoeficienteAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [HttpGet("unidades/{unidadId:guid}/coeficientes")]
    public async Task<IActionResult> ListCoefUnidad(Guid unidadId, CancellationToken ct)
        => Ok(await _svc.ListCoeficientesUnidadAsync(unidadId, ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("unidades/{unidadId:guid}/coeficientes")]
    public async Task<IActionResult> SetCoefUnidad(Guid unidadId, [FromBody] SetCoeficienteUnidadRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.SetCoeficienteUnidadAsync(unidadId, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Seccion 2: Generador inteligente + Import CSV ----------
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/generar")]
    public async Task<IActionResult> GenerarUnidades([FromBody] GenerarUnidadesRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.GenerarUnidadesAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("unidades/importar-csv")]
    public async Task<IActionResult> ImportarUnidadesCsv([FromBody] ImportarUnidadesRequest req, CancellationToken ct)
    {
        var resp = await _svc.ImportarUnidadesCsvAsync(req, ct);
        return resp.Aceptado ? Created("", resp) : UnprocessableEntity(resp);
    }

    // ---------- Seccion 4: Gobierno - Consejo ----------
    [HttpGet("consejo")] public async Task<IActionResult> ListConsejo(CancellationToken ct) => Ok(await _svc.ListMiembrosConsejoAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("consejo")]
    public async Task<IActionResult> AgregarMiembro([FromBody] AgregarMiembroConsejoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.AgregarMiembroConsejoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Aprobar)]
    [HttpPut("consejo/{id:guid}/desactivar")]
    public async Task<IActionResult> DesactivarMiembro(Guid id, CancellationToken ct)
        => await _svc.DesactivarMiembroConsejoAsync(id, ct) ? NoContent() : NotFound();

    // ---------- Seccion 4: Comites ----------
    [HttpGet("comites")] public async Task<IActionResult> ListComites(CancellationToken ct) => Ok(await _svc.ListComitesAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("comites")]
    public async Task<IActionResult> CrearComite([FromBody] CrearComiteRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearComiteAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Aprobar)]
    [HttpPut("comites/{id:guid}/desactivar")]
    public async Task<IActionResult> DesactivarComite(Guid id, CancellationToken ct)
        => await _svc.DesactivarComiteAsync(id, ct) ? NoContent() : NotFound();
    [HttpGet("comites/{id:guid}/miembros")]
    public async Task<IActionResult> ListMiembrosComite(Guid id, CancellationToken ct)
        => Ok(await _svc.ListMiembrosComiteAsync(id, ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("comites/miembros")]
    public async Task<IActionResult> AgregarMiembroComite([FromBody] AgregarComiteMiembroRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.AgregarMiembroComiteAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("comites/miembros/{id:guid}")]
    public async Task<IActionResult> RetirarMiembroComite(Guid id, CancellationToken ct)
        => await _svc.RetirarMiembroComiteAsync(id, ct) ? NoContent() : NotFound();

    // ---------- Seccion 4: Revisor Fiscal ----------
    [HttpGet("revisor-fiscal")]
    public async Task<IActionResult> GetRevisorFiscal(CancellationToken ct)
    {
        var r = await _svc.GetRevisorFiscalActivoAsync(ct);
        return r is null ? NoContent() : Ok(r);
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpGet("revisor-fiscal/avisos/{personaId:guid}")]
    public async Task<IActionResult> AvisosRevisorFiscal(Guid personaId, CancellationToken ct) => Ok(await _svc.AvisosRevisorFiscalAsync(personaId, ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("revisor-fiscal")]
    public async Task<IActionResult> DesignarRevisorFiscal([FromBody] DesignarRevisorFiscalRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.DesignarRevisorFiscalAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("revisor-fiscal/{id:guid}")]
    public async Task<IActionResult> RetirarRevisorFiscal(Guid id, CancellationToken ct)
        => await _svc.RetirarRevisorFiscalAsync(id, ct) ? NoContent() : NotFound();

    // ---------- Seccion 3: Equipo de trabajo ----------
    [HttpGet("equipo")] public async Task<IActionResult> ListEquipo(CancellationToken ct) => Ok(await _svc.ListEquipoAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipo")]
    public async Task<IActionResult> AgregarMiembroEquipo([FromBody] AgregarMiembroEquipoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.AgregarMiembroEquipoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipo/{id:guid}")]
    public async Task<IActionResult> DesactivarMiembroEquipo(Guid id, CancellationToken ct)
        => await _svc.DesactivarMiembroEquipoAsync(id, ct) ? NoContent() : NotFound();

    // Gobierno + equipo consolidado por persona (para tags en Usuarios 2.5)
    [HttpGet("gobierno/persona/{personaId:guid}")]
    public async Task<IActionResult> GetGobiernoPersona(Guid personaId, CancellationToken ct)
        => Ok(await _svc.GetGobiernoPersonaAsync(personaId, ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("vincular-persona")]
    public async Task<IActionResult> VincularPersona([FromBody] VincularPersonaPorDocumentoRequest req, CancellationToken ct)
    {
        try { return Ok(new { personaId = await _svc.VincularPersonaPorDocumentoAsync(req, ct) }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Seccion 5: Servicios ----------
    [HttpGet("contratos")] public async Task<IActionResult> ListContratos(CancellationToken ct) => Ok(await _svc.ListContratosAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("contratos")]
    public async Task<IActionResult> CrearContrato([FromBody] CrearContratoServicioRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearContratoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos/{id:guid}")]
    public async Task<IActionResult> ActualizarContrato(Guid id, [FromBody] ActualizarContratoRequest req, CancellationToken ct)
    {
        // K-01: sin este catch una validacion de contrato salia como 500 en vez de 400 (el POST si
        // lo mapeaba, el PUT no).
        try { return await _svc.ActualizarContratoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("contratos/{id:guid}")]
    public async Task<IActionResult> EliminarContrato(Guid id, CancellationToken ct)
        => await _svc.EliminarContratoAsync(id, ct) ? NoContent() : NotFound();

    /// <summary>Expediente PROPIO del contrato en Documentos (lo crea si falta y refleja sus adjuntos). Ola 4.</summary>
    [HttpGet("contratos/{id:guid}/expediente-documentos")]
    public async Task<IActionResult> ExpedienteDocumentosContrato(Guid id, [FromServices] Propia.Application.Documentos.IContratoExpedienteDocumentos expedientes, CancellationToken ct)
        => await expedientes.AsegurarAsync(id, ct) is { } e ? Ok(e) : NotFound();

    // Expedientes vinculados a un contrato (Ola 2: pestana Documentos)
    [HttpGet("contratos/{id:guid}/expedientes")]
    public async Task<IActionResult> ListExpedientesContrato(Guid id, CancellationToken ct)
        => Ok(await _svc.ListExpedientesContratoAsync(id, ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("contratos/{id:guid}/expedientes/{expedienteId:guid}")]
    public async Task<IActionResult> VincularExpedienteContrato(Guid id, Guid expedienteId, CancellationToken ct)
        => await _svc.VincularExpedienteContratoAsync(id, expedienteId, ct) ? NoContent() : NotFound();
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("contratos/{id:guid}/expedientes/{expedienteId:guid}")]
    public async Task<IActionResult> DesvincularExpedienteContrato(Guid id, Guid expedienteId, CancellationToken ct)
        => await _svc.DesvincularExpedienteContratoAsync(id, expedienteId, ct) ? NoContent() : NotFound();

    /// <summary>Bitacora de cambios de un contrato (Ola 2: pestana Historial).</summary>
    [HttpGet("contratos/{id:guid}/bitacora")]
    public async Task<IActionResult> BitacoraContrato(Guid id, [FromQuery] int limit, CancellationToken ct)
        => Ok(await _svc.ListBitacoraEntidadAsync(id, limit, ct));

    // Campos personalizados (EAV) de contratos
    [HttpGet("contratos/campos")] public async Task<IActionResult> ListContratoCampos(CancellationToken ct) => Ok(await _svc.ListContratoCamposAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("contratos/campos")]
    public async Task<IActionResult> CrearContratoCampo([FromBody] CrearContratoCampoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearContratoCampoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos/campos/{campoId:guid}")]
    public async Task<IActionResult> ActualizarContratoCampo(Guid campoId, [FromBody] ActualizarContratoCampoRequest req, CancellationToken ct)
        => await _svc.ActualizarContratoCampoAsync(campoId, req, ct) ? NoContent() : NotFound();
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("contratos/campos/{campoId:guid}")]
    public async Task<IActionResult> EliminarContratoCampo(Guid campoId, CancellationToken ct)
        => await _svc.EliminarContratoCampoAsync(campoId, ct) ? NoContent() : NotFound();
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos/{id:guid}/campo-valor/{campoId:guid}")]
    public async Task<IActionResult> GuardarContratoCampoValor(Guid id, Guid campoId, [FromBody] GuardarContratoCampoValorRequest req, CancellationToken ct)
        => await _svc.GuardarContratoCampoValorAsync(id, campoId, req, ct) ? NoContent() : NotFound();

    // ---- Selector de Campos (Fase 1): rutas estandar {prefijo}-campos como las demas entidades, ADITIVAS
    // (las rutas contratos/campos de arriba siguen vivas para no romper la UI actual). Adaptadores finos:
    // delegan en los mismos servicios, sin logica nueva. prefijo = "contratos". ----
    [HttpGet("contratos-campos")]
    public async Task<IActionResult> ListContratoCamposStd(CancellationToken ct) => Ok(await _svc.ListContratoCamposAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("contratos-campos")]
    public async Task<IActionResult> CrearContratoCampoStd([FromBody] CrearContratoCampoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearContratoCampoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos-campos/{definicionId:guid}")]
    public async Task<IActionResult> ActualizarContratoCampoStd(Guid definicionId, [FromBody] ActualizarContratoCampoRequest req, CancellationToken ct)
        => await _svc.ActualizarContratoCampoAsync(definicionId, req, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("contratos-campos/{definicionId:guid}")]
    public async Task<IActionResult> EliminarContratoCampoStd(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarContratoCampoAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("contratos-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresContrato(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresContratoAsync(ct));

    [HttpGet("contratos/{id:guid}/campos-din")]
    public async Task<IActionResult> ListCamposDinContrato(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposDinContratoAsync(id, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos/{id:guid}/campos/{definicionId:guid}")]
    public async Task<IActionResult> SetContratoCampoValorStd(Guid id, Guid definicionId, [FromBody] GuardarContratoCampoValorRequest req, CancellationToken ct)
        => await _svc.GuardarContratoCampoValorAsync(id, definicionId, req, ct) ? NoContent() : NotFound();

    // Etapas de flujo (Kanban) de contratos
    [HttpGet("contratos/etapas")] public async Task<IActionResult> ListContratoEtapas(CancellationToken ct) => Ok(await _svc.ListContratoEtapasAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("contratos/etapas")]
    public async Task<IActionResult> CrearContratoEtapa([FromBody] CrearContratoEtapaRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearContratoEtapaAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos/etapas/reordenar")]
    public async Task<IActionResult> ReordenarContratoEtapas([FromBody] ReordenarContratoEtapasRequest req, CancellationToken ct)
    { await _svc.ReordenarContratoEtapasAsync(req, ct); return NoContent(); }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos/etapas/{etapaId:guid}")]
    public async Task<IActionResult> ActualizarContratoEtapa(Guid etapaId, [FromBody] ActualizarContratoEtapaRequest req, CancellationToken ct)
        => await _svc.ActualizarContratoEtapaAsync(etapaId, req, ct) ? NoContent() : NotFound();
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("contratos/etapas/{etapaId:guid}")]
    public async Task<IActionResult> EliminarContratoEtapa(Guid etapaId, CancellationToken ct)
        => await _svc.EliminarContratoEtapaAsync(etapaId, ct) ? NoContent() : NotFound();
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("contratos/{id:guid}/etapa")]
    public async Task<IActionResult> CambiarEtapaContrato(Guid id, [FromBody] CambiarEtapaContratoRequest req, CancellationToken ct)
        => await _svc.CambiarEtapaContratoAsync(id, req, ct) ? NoContent() : NotFound();

    // ---------- Seccion 6: Zonas Comunes ----------
    [HttpGet("zonas")] public async Task<IActionResult> ListZonas(CancellationToken ct) => Ok(await _svc.ListZonasComunesAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas")]
    public async Task<IActionResult> CrearZona([FromBody] CrearZonaComunRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearZonaComunAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("zonas/{id:guid}")]
    public async Task<IActionResult> ActualizarZona(Guid id, [FromBody] ActualizarZonaComunRequest req, CancellationToken ct)
    {
        try
        {
            var z = await _svc.ActualizarZonaComunAsync(id, req, ct);
            return z is null ? NotFound() : Ok(z);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("zonas/{id:guid}/estado")]
    public async Task<IActionResult> CambiarEstadoZona(Guid id, [FromBody] CambiarEstadoZonaRequest req, CancellationToken ct)
        => await _svc.CambiarEstadoZonaAsync(id, req, ct) ? NoContent() : NotFound();
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("zonas/{id:guid}")]
    public async Task<IActionResult> EliminarZona(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarZonaComunAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Seccion 7: Equipos ----------
    [HttpGet("equipos")] public async Task<IActionResult> ListEquipos(CancellationToken ct) => Ok(await _svc.ListEquiposAsync(ct));
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos")]
    public async Task<IActionResult> CrearEquipo([FromBody] CrearEquipoActivoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearEquipoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("equipos/{id:guid}/estado")]
    public async Task<IActionResult> CambiarEstadoEquipo(Guid id, [FromBody] CambiarEstadoEquipoRequest req, CancellationToken ct)
        => await _svc.CambiarEstadoEquipoAsync(id, req, ct) ? NoContent() : NotFound();
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("equipos/{id:guid}")]
    public async Task<IActionResult> ActualizarEquipo(Guid id, [FromBody] ActualizarEquipoActivoRequest req, CancellationToken ct)
    {
        try
        {
            var dto = await _svc.ActualizarEquipoAsync(id, req, ct);
            return dto is null ? NotFound() : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipos/{id:guid}")]
    public async Task<IActionResult> EliminarEquipo(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarEquipoAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Ficha tecnica completa del equipo/activo ----------
    [HttpGet("equipos/{id:guid}/ficha")]
    public async Task<IActionResult> GetEquipoFicha(Guid id, CancellationToken ct)
    {
        var ficha = await _svc.GetEquipoFichaAsync(id, ct);
        return ficha is null ? NotFound() : Ok(ficha);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos/{id:guid}/fotos")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> SubirFotoEquipo(Guid id, IFormFile file, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 5_000_000) return BadRequest(new { error = "Maximo 5 MB." });
        var ext = file.ContentType switch { "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => "" };
        if (ext == "") return BadRequest(new { error = "Formato no soportado. Usa JPG, PNG o WEBP." });
        var key = $"tenants/{tenantId:N}/equipos/{id:N}/{Guid.NewGuid():N}{ext}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var dto = await _svc.AgregarFotoEquipoAsync(id, url, ct);
        return dto is null ? BadRequest(new { error = "No se pudo registrar la foto." }) : Ok(dto);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipos/fotos/{fotoId:guid}")]
    public async Task<IActionResult> EliminarFotoEquipo(Guid fotoId, CancellationToken ct)
        => await _svc.EliminarFotoEquipoAsync(fotoId, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos/{id:guid}/mejoras")]
    public async Task<IActionResult> AgregarMejora(Guid id, [FromBody] AgregarMejoraRequest req, CancellationToken ct)
    {
        try
        {
            var dto = await _svc.AgregarMejoraEquipoAsync(id, req, ct);
            return dto is null ? BadRequest(new { error = "no_active_tenant" }) : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipos/mejoras/{mejoraId:guid}")]
    public async Task<IActionResult> EliminarMejora(Guid mejoraId, CancellationToken ct)
        => await _svc.EliminarMejoraEquipoAsync(mejoraId, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("equipos/{id:guid}/activos-vinculados")]
    public async Task<IActionResult> ToggleActivoVinculado(Guid id, [FromBody] ToggleVinculoRequest req, CancellationToken ct)
    {
        await _svc.ToggleActivoVinculadoAsync(id, req, ct);
        return NoContent();
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("equipos/{id:guid}/contratos-vinculados")]
    public async Task<IActionResult> ToggleContratoVinculado(Guid id, [FromBody] ToggleVinculoRequest req, CancellationToken ct)
    {
        await _svc.ToggleContratoVinculadoAsync(id, req, ct);
        return NoContent();
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos/{id:guid}/campos")]
    public async Task<IActionResult> AgregarCampo(Guid id, [FromBody] AgregarCampoRequest req, CancellationToken ct)
    {
        try
        {
            var dto = await _svc.AgregarCampoEquipoAsync(id, req, ct);
            return dto is null ? BadRequest(new { error = "no_active_tenant" }) : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipos/campos/{campoId:guid}")]
    public async Task<IActionResult> EliminarCampo(Guid campoId, CancellationToken ct)
        => await _svc.EliminarCampoEquipoAsync(campoId, ct) ? NoContent() : NotFound();

    // ---------- Ventanas de disponibilidad (equipos reservables y zonas comunes) ----------
    [HttpGet("disponibilidad")]
    public async Task<IActionResult> ListVentanas(
        [FromQuery] Propia.Domain.Enums.TipoEntidadDisponibilidad tipo,
        [FromQuery] Guid entidadId, CancellationToken ct)
        => Ok(await _svc.ListVentanasAsync(tipo, entidadId, ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("disponibilidad")]
    public async Task<IActionResult> GuardarVentanas([FromBody] GuardarVentanasRequest req, CancellationToken ct)
    {
        try { await _svc.GuardarVentanasAsync(req, ct); return NoContent(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Ficha completa de zona comun (seccion 4) ----------
    [HttpGet("zonas/{id:guid}/ficha")]
    public async Task<IActionResult> GetZonaFicha(Guid id, CancellationToken ct)
    {
        var ficha = await _svc.GetZonaFichaAsync(id, GetPersonaId(), ct);
        return ficha is null ? NotFound() : Ok(ficha);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("zonas/{id:guid}/ficha")]
    public async Task<IActionResult> GuardarZonaFicha(Guid id, [FromBody] GuardarZonaFichaRequest req, CancellationToken ct)
        => await _svc.GuardarZonaFichaAsync(id, req, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas/{id:guid}/imagen")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> SubirImagenZona(Guid id, IFormFile file, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 5_000_000) return BadRequest(new { error = "Maximo 5 MB." });
        var ext = file.ContentType switch { "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => "" };
        if (ext == "") return BadRequest(new { error = "Formato no soportado. Usa JPG, PNG o WEBP." });
        var key = $"tenants/{tenantId:N}/zonas/{id:N}/{Guid.NewGuid():N}{ext}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var saved = await _svc.SetZonaImagenAsync(id, url, ct);
        return saved is null ? NotFound() : Ok(new { url = saved });
    }

    // ----- Archivo de condiciones de uso (PDF o imagen), aparte de la pestana Documentos. Zonas y equipos. -----
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPost("zonas/{id:guid}/condiciones-archivo")]
    [RequestSizeLimit(11_000_000)]
    public Task<IActionResult> SubirZonaCondicionesArchivo(Guid id, IFormFile file, CancellationToken ct)
        => SubirCondicionesArchivoAsync("zonas", id, file, (u, n) => _svc.SetZonaCondicionesArchivoAsync(id, u, n, ct), ct);

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpDelete("zonas/{id:guid}/condiciones-archivo")]
    public async Task<IActionResult> QuitarZonaCondicionesArchivo(Guid id, CancellationToken ct)
        => (await _svc.SetZonaCondicionesArchivoAsync(id, null, null, ct)).Existe ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPost("equipos/{id:guid}/condiciones-archivo")]
    [RequestSizeLimit(11_000_000)]
    public Task<IActionResult> SubirEquipoCondicionesArchivo(Guid id, IFormFile file, CancellationToken ct)
        => SubirCondicionesArchivoAsync("equipos", id, file, (u, n) => _svc.SetEquipoCondicionesArchivoAsync(id, u, n, ct), ct);

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpDelete("equipos/{id:guid}/condiciones-archivo")]
    public async Task<IActionResult> QuitarEquipoCondicionesArchivo(Guid id, CancellationToken ct)
        => (await _svc.SetEquipoCondicionesArchivoAsync(id, null, null, ct)).Existe ? NoContent() : NotFound();

    private async Task<IActionResult> SubirCondicionesArchivoAsync(string carpeta, Guid id, IFormFile file,
        Func<string, string, Task<(bool Existe, CondicionesArchivoDto? Archivo)>> guardar, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 10_000_000) return BadRequest(new { error = "Maximo 10 MB." });
        var ext = file.ContentType switch
        {
            "application/pdf" => ".pdf",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ""
        };
        if (ext == "") return BadRequest(new { error = "Formato no soportado. Usa PDF, JPG, PNG o WEBP." });
        var key = $"tenants/{tenantId:N}/{carpeta}/{id:N}/condiciones/{Guid.NewGuid():N}{ext}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var (existe, archivo) = await guardar(url, file.FileName);
        return existe ? Ok(archivo) : NotFound();
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas/{id:guid}/facturas")]
    public async Task<IActionResult> AgregarZonaFactura(Guid id, [FromBody] AgregarZonaFacturaRequest req, CancellationToken ct)
    {
        var dto = await _svc.AgregarZonaFacturaAsync(id, req, ct);
        return dto is null ? BadRequest(new { error = "no_active_tenant" }) : Ok(dto);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("zonas/facturas/{facturaId:guid}")]
    public async Task<IActionResult> EliminarZonaFactura(Guid facturaId, CancellationToken ct)
        => await _svc.EliminarZonaFacturaAsync(facturaId, ct) ? NoContent() : NotFound();

    // Adjunta un documento a una factura de zona: queda en la fila y aparece en la pestana Documentos.
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas/facturas/{facturaId:guid}/documento")]
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> SubirZonaFacturaDocumento(Guid facturaId, IFormFile file, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 10_000_000) return BadRequest(new { error = "Maximo 10 MB." });
        var safe = System.IO.Path.GetExtension(file.FileName);
        var key = $"tenants/{tenantId:N}/zonas/facturas/{facturaId:N}/{Guid.NewGuid():N}{safe}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var dto = await _svc.AdjuntarZonaFacturaDocumentoAsync(facturaId, file.FileName, url, ct);
        return dto is null ? BadRequest(new { error = "No se pudo adjuntar el documento." }) : Ok(dto);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas/{id:guid}/documentos")]
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> SubirZonaDocumento(Guid id, IFormFile file,
        [FromServices] Propia.Application.Documentos.IZonaExpedienteDocumentos expedientes, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 10_000_000) return BadRequest(new { error = "Maximo 10 MB." });
        var safe = System.IO.Path.GetExtension(file.FileName);
        var key = $"tenants/{tenantId:N}/zonas/{id:N}/docs/{Guid.NewGuid():N}{safe}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var dto = await _svc.AgregarZonaDocumentoAsync(id, file.FileName, url, ct);
        if (dto is null) return BadRequest(new { error = "No se pudo registrar el documento." });
        // El documento tambien queda en el expediente del registro (best-effort: ya quedo guardado).
        try { await expedientes.SincronizarAsync(id, ct); } catch { }
        return Ok(dto);
    }

    /// <summary>Expediente PROPIO del registro en Documentos (lo crea si falta y refleja sus documentos). Modo Plano Ola 1.</summary>
    [HttpGet("zonas/{id:guid}/expediente-documentos")]
    public async Task<IActionResult> ZonaExpedienteDocumentos(Guid id,
        [FromServices] Propia.Application.Documentos.IZonaExpedienteDocumentos expedientes, CancellationToken ct)
        => await expedientes.AsegurarAsync(id, ct) is { } e ? Ok(e) : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("zonas/documentos/{docId:guid}")]
    public async Task<IActionResult> EliminarZonaDocumento(Guid docId, CancellationToken ct)
        => await _svc.EliminarZonaDocumentoAsync(docId, ct) ? NoContent() : NotFound();

    // ----- Documentos adjuntos de un equipo/activo (pestana Documentos). Espejo de zonas/documentos. -----
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos/{id:guid}/documentos")]
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> SubirEquipoDocumento(Guid id, IFormFile file,
        [FromServices] Propia.Application.Documentos.IEquipoExpedienteDocumentos expedientes, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 10_000_000) return BadRequest(new { error = "Maximo 10 MB." });
        var safe = System.IO.Path.GetExtension(file.FileName);
        var key = $"tenants/{tenantId:N}/equipos/{id:N}/docs/{Guid.NewGuid():N}{safe}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var dto = await _svc.AgregarEquipoDocumentoAsync(id, file.FileName, url, ct);
        if (dto is null) return BadRequest(new { error = "No se pudo registrar el documento." });
        // El documento tambien queda en el expediente del registro (best-effort: ya quedo guardado).
        try { await expedientes.SincronizarAsync(id, ct); } catch { }
        return Ok(dto);
    }

    /// <summary>Expediente PROPIO del registro en Documentos (lo crea si falta y refleja sus documentos). Modo Plano Ola 1.</summary>
    [HttpGet("equipos/{id:guid}/expediente-documentos")]
    public async Task<IActionResult> EquipoExpedienteDocumentos(Guid id,
        [FromServices] Propia.Application.Documentos.IEquipoExpedienteDocumentos expedientes, CancellationToken ct)
        => await expedientes.AsegurarAsync(id, ct) is { } e ? Ok(e) : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipos/documentos/{docId:guid}")]
    public async Task<IActionResult> EliminarEquipoDocumento(Guid docId, CancellationToken ct)
        => await _svc.EliminarEquipoDocumentoAsync(docId, ct) ? NoContent() : NotFound();

    // ----- Facturas de compra de un equipo/activo (espejo de zonas/facturas). No afectan depreciacion. -----
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos/{id:guid}/facturas")]
    public async Task<IActionResult> AgregarEquipoFactura(Guid id, [FromBody] AgregarEquipoFacturaRequest req, CancellationToken ct)
    {
        var dto = await _svc.AgregarEquipoFacturaAsync(id, req, ct);
        return dto is null ? BadRequest(new { error = "no_active_tenant" }) : Ok(dto);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("equipos/facturas/{facturaId:guid}")]
    public async Task<IActionResult> EliminarEquipoFactura(Guid facturaId, CancellationToken ct)
        => await _svc.EliminarEquipoFacturaAsync(facturaId, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("equipos/facturas/{facturaId:guid}/documento")]
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> SubirEquipoFacturaDocumento(Guid facturaId, IFormFile file, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 10_000_000) return BadRequest(new { error = "Maximo 10 MB." });
        var safe = System.IO.Path.GetExtension(file.FileName);
        var key = $"tenants/{tenantId:N}/equipos/facturas/{facturaId:N}/{Guid.NewGuid():N}{safe}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var dto = await _svc.AdjuntarEquipoFacturaDocumentoAsync(facturaId, file.FileName, url, ct);
        return dto is null ? BadRequest(new { error = "No se pudo adjuntar el documento." }) : Ok(dto);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("zonas/{id:guid}/campos")]
    public async Task<IActionResult> AgregarZonaCampo(Guid id, [FromBody] AgregarZonaCampoRequest req, CancellationToken ct)
    {
        var dto = await _svc.AgregarZonaCampoAsync(id, req, ct);
        return dto is null ? BadRequest(new { error = "no_se_pudo" }) : Ok(dto);
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("zonas/campos/{campoId:guid}")]
    public async Task<IActionResult> EliminarZonaCampo(Guid campoId, CancellationToken ct)
        => await _svc.EliminarZonaCampoAsync(campoId, ct) ? NoContent() : NotFound();

    // ---------- Seccion 8: Finanzas ----------
    [HttpGet("finanzas/monedas")]
    public IActionResult ListMonedas() => Ok(_svc.ListMonedas());

    [HttpGet("finanzas")]
    public async Task<IActionResult> GetFinanzas(CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        try
        {
            var parametros = await _svc.GetFinanzasParametrosAsync(tenantId.Value, ct);
            var resumen = await ConstruirResumenFinancieroAsync(ct);
            return Ok(new FinanzasDto(parametros, resumen));
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("finanzas")]
    public async Task<IActionResult> ActualizarFinanzas([FromBody] ActualizarFinanzasRequest req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        try
        {
            var parametros = await _svc.ActualizarFinanzasAsync(tenantId.Value, req, ct);
            var resumen = await ConstruirResumenFinancieroAsync(ct);
            return Ok(new FinanzasDto(parametros, resumen));
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Configuracion avanzada de Finanzas (bloque "mas informacion") ----------

    [HttpGet("finanzas/configuracion")]
    public async Task<IActionResult> GetConfigFinanzas(CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        try { return Ok(await _svc.GetConfiguracionFinanzasAsync(tenantId.Value, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("finanzas/configuracion")]
    public async Task<IActionResult> ActualizarConfigFinanzas([FromBody] ActualizarConfiguracionFinanzasRequest req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        try { return Ok(await _svc.ActualizarConfiguracionFinanzasAsync(tenantId.Value, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---------- Cuentas bancarias ----------

    [HttpGet("finanzas/cuentas-bancarias")]
    public async Task<IActionResult> ListCuentasBancarias(CancellationToken ct)
        => Ok(await _svc.ListCuentasBancariasAsync(ct));

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Crear)]
    [HttpPost("finanzas/cuentas-bancarias")]
    public async Task<IActionResult> CrearCuentaBancaria([FromBody] CrearCuentaBancariaRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.CrearCuentaBancariaAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    [HttpPut("finanzas/cuentas-bancarias/{id:guid}")]
    public async Task<IActionResult> ActualizarCuentaBancaria(Guid id, [FromBody] ActualizarCuentaBancariaRequest req, CancellationToken ct)
    {
        try
        {
            var dto = await _svc.ActualizarCuentaBancariaAsync(id, req, ct);
            return dto is null ? NotFound() : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Eliminar)]
    [HttpDelete("finanzas/cuentas-bancarias/{id:guid}")]
    public async Task<IActionResult> EliminarCuentaBancaria(Guid id, CancellationToken ct)
        => await _svc.EliminarCuentaBancariaAsync(id, ct) ? NoContent() : NotFound();

    /// <summary>
    /// Resumen financiero en tiempo real (spec 2.3 seccion 8): se nutre de 2.6 Presupuesto
    /// y 2.7 Cartera. Defensivo: si un modulo aun no tiene datos, devuelve 0 en ese indicador.
    /// </summary>
    private async Task<ResumenFinancieroDto> ConstruirResumenFinancieroAsync(CancellationToken ct)
    {
        decimal cuotaVigente = 0, presupuestoAnual = 0, recaudoPct = 0, carteraMora = 0;
        bool hayVigente = false;

        try
        {
            var presupuestos = await _presupuesto.ListarPresupuestosAsync(ct);
            var vigente = presupuestos.FirstOrDefault(p => p.Estado == EstadoPresupuesto.EnEjecucion)
                          ?? presupuestos.FirstOrDefault(p => p.Estado == EstadoPresupuesto.Aprobado);
            if (vigente is not null)
            {
                hayVigente = true;
                presupuestoAnual = vigente.MontoTotal;
                var detalle = await _presupuesto.GetPresupuestoDetalleAsync(vigente.Id, ct);
                if (detalle is not null) cuotaVigente = detalle.CuotaProyectadaPromedioMes;
            }
        }
        catch { /* 2.6 sin datos */ }

        try
        {
            var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
            var recaudo = await _presupuesto.GetRecaudoResumenAsync(hoy, ct);
            recaudoPct = recaudo.PorcentajeRecaudo;
        }
        catch { /* sin liquidaciones del periodo */ }

        try
        {
            var tablero = await _cartera.GetTableroAsync(ct);
            carteraMora = tablero.Kpis.TotalMoraCop;
        }
        catch { /* 2.7 sin datos */ }

        return new ResumenFinancieroDto(cuotaVigente, recaudoPct, presupuestoAnual, carteraMora, hayVigente);
    }

    // ---------- Bitacora de cambios (RN-06) ----------
    [HttpGet("bitacora")]
    public async Task<IActionResult> ListBitacora([FromQuery] int limit = 50, CancellationToken ct = default)
        => Ok(await _svc.ListBitacoraAsync(limit, ct));

    // ---------- Helpers ----------
    private Guid? GetTenantId()
    {
        var raw = User.FindFirstValue("tenant_id");
        return Guid.TryParse(raw, out var g) ? g : null;
    }

    private Guid? GetPersonaId()
    {
        var raw = User.FindFirstValue("persona_id");
        return Guid.TryParse(raw, out var g) ? g : null;
    }

    /// <summary>
    /// Host unificado: la Web y la API se sirven en el MISMO origen, asi que las URLs relativas
    /// (/uploads/...) resuelven bien en el navegador. NO se absolutizan: absolutizar contra el
    /// host del request grababa el loopback (localhost:8080) al subir via el HttpClient server-side,
    /// rompiendo el visor. Se guarda tal cual (relativo en Local, absoluto si el blob ya lo es).
    /// </summary>
    private string Absolutizar(string url) => url;
}
