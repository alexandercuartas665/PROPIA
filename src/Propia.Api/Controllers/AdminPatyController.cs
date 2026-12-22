using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Application.InfraestructuraIa;

namespace Propia.Api.Controllers;

/// <summary>Super Admin: consumo de tokens de Paty por copropiedad y mes (hora de Colombia).</summary>
[ApiController]
[Route("api/admin/paty")]
[Authorize(Policy = AdminController.SuperAdminPolicy)]
public class AdminPatyController : ControllerBase
{
    private readonly IPatyAccesoService _paty;
    public AdminPatyController(IPatyAccesoService paty) => _paty = paty;

    [HttpGet("consumo")]
    public async Task<IActionResult> Consumo([FromQuery] int? anio, [FromQuery] int? mes, CancellationToken ct)
    {
        var (a, m) = Periodo(anio, mes);
        try { return Ok(await _paty.ConsumoAsync(a, m, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet("consumo.xlsx")]
    public async Task<IActionResult> Excel([FromQuery] int? anio, [FromQuery] int? mes, CancellationToken ct)
    {
        var (a, m) = Periodo(anio, mes);
        try { return File(await _paty.ConsumoExcelAsync(a, m, ct), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"consumo-paty-{a}-{m:00}.xlsx"); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    private static (int, int) Periodo(int? anio, int? mes)
    {
        var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5));
        return (anio ?? hoy.Year, mes ?? hoy.Month);
    }
}
