using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Propia.Api.Authorization;
using Propia.Api.Controllers;
using Propia.Application.InfraestructuraIa;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Sin Paty en la copropiedad, la API la niega (403) aunque alguien llame directo sin la pantalla.</summary>
public class RequierePatyAttributeTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]    // la accion que dice si mostrarla
    public async Task Bloquea_con_403_si_no_esta_incluida(bool incluida, bool exenta, bool pasa)
    {
        var (acceso, ctl) = Falso<IPatyAccesoService>.Crear();
        ctl.Metodos["IncluidaAsync"] = _ => Task.FromResult(incluida);
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(acceso).BuildServiceProvider() };
        var accion = new ActionContext(http, new RouteData(), new ActionDescriptor { EndpointMetadata = exenta ? new List<object> { new SinRequerirPatyAttribute() } : new() });
        var ctx = new ActionExecutingContext(accion, new List<IFilterMetadata>(), new Dictionary<string, object?>(), new object());
        var paso = false;
        await new RequierePatyAttribute().OnActionExecutionAsync(ctx, () => { paso = true; return Task.FromResult(new ActionExecutedContext(accion, new List<IFilterMetadata>(), new object())); });
        Assert.Equal(pasa, paso);
        if (!pasa) Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(ctx.Result).StatusCode);
    }

    [Fact]
    public void Toda_la_api_de_Paty_la_exige_y_solo_la_configuracion_queda_libre()
    {
        foreach (var c in new[] { typeof(AsistenteController), typeof(IntegracionesController) }) Assert.NotNull(c.GetCustomAttribute<RequierePatyAttribute>());
        var libres = typeof(AsistenteController).Assembly.GetTypes().SelectMany(t => t.GetMethods()).Where(m => m.GetCustomAttribute<SinRequerirPatyAttribute>() is not null).Select(m => m.Name);
        Assert.Equal(new[] { "Config" }, libres.ToArray());
    }
}
