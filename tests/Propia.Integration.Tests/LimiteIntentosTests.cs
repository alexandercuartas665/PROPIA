using System.Net;
using Microsoft.AspNetCore.Http;
using Propia.Api.Security;

namespace Propia.Integration.Tests;

/// <summary>El limite de intentos se cuenta por persona y la direccion que manda la Web solo vale en llamadas internas.</summary>
public class LimiteIntentosTests
{
    private static HttpContext Ctx(string remota, string? ip = null, string? clave = null, string? xff = null)
    {
        var c = new DefaultHttpContext();
        c.Connection.RemoteIpAddress = IPAddress.Parse(remota);
        if (ip is not null) c.Request.Headers[LimiteIntentos.HeaderIp] = ip;
        if (clave is not null) c.Request.Headers[LimiteIntentos.HeaderClave] = clave;
        if (xff is not null) c.Request.Headers["X-Original-For"] = xff;
        return c;
    }

    [Fact]
    public void Desde_afuera_cuenta_la_direccion_real_aunque_mande_otra()
    {
        Assert.Equal("ip:8.8.8.8", LimiteIntentos.Particion(Ctx("8.8.8.8", ip: "1.2.3.4")));
        Assert.Equal("ip:8.8.8.8", LimiteIntentos.Particion(Ctx("8.8.8.8", ip: "1.2.3.4", clave: "inventada")));
        Assert.Equal("ip:127.0.0.1", LimiteIntentos.Particion(Ctx("127.0.0.1", ip: "1.2.3.4", xff: "9.9.9.9")));
    }

    [Fact]
    public void La_web_cuenta_a_cada_persona_por_separado()
    {
        Assert.Equal("cliente:1.2.3.4", LimiteIntentos.Particion(Ctx("10.0.0.5", ip: "1.2.3.4", clave: LimiteIntentos.ClaveProceso)));
        Assert.Equal("cliente:5.6.7.8", LimiteIntentos.Particion(Ctx("10.0.0.5", ip: "5.6.7.8", clave: LimiteIntentos.ClaveProceso)));
        Assert.Equal("cliente:1.2.3.4", LimiteIntentos.Particion(Ctx("127.0.0.1", ip: "1.2.3.4")));
        // Llamada interna sin direccion del navegador: no se limita (no hay a quien contarle).
        Assert.Null(LimiteIntentos.Particion(Ctx("127.0.0.1")));
        Assert.Null(LimiteIntentos.Particion(Ctx("127.0.0.1", ip: "no-es-ip")));
    }
}
