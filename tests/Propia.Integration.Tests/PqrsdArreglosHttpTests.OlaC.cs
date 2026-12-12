using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Domain.Entities;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Ola C de la auditoria (2026-12-12): el registro habla en espanol (sin errores tecnicos en ingles ni personas
/// huerfanas), permite reenviar el codigo con espera de 60 s sin revelar si el correo ya existe, y Mi Copropiedad
/// entrega los conteos de la guia de primeros pasos.
/// </summary>
public partial class PqrsdArreglosHttpTests
{
    [Fact]
    public async Task OlaC_registro_en_espanol_y_reenvio_de_codigo()
    {
        var anon = _factory.CreateClient();
        var email = $"ola-c-{Guid.NewGuid():N}@propia.com.co";

        // Clave sin mayuscula: mensaje en espanol y NO queda persona a medias (antes quedaba huerfana).
        var debil = await anon.PostAsJsonAsync("/api/onboarding/paso1/registrar",
            new { NombreCompleto = "Ana Prueba", Email = email, Password = "clavelarga123", AceptaTerminos = true });
        Assert.Equal(HttpStatusCode.BadRequest, debil.StatusCode);
        Assert.Contains("may\u00fascula", await ErrorAsync(debil));
        Assert.Equal(0L, await ContarAsync($"SELECT count(*) FROM personas WHERE email = '{email}'"));

        var ok = await anon.PostAsJsonAsync("/api/onboarding/paso1/registrar",
            new { NombreCompleto = "Ana Prueba", Email = email, Password = "ClaveLarga123", AceptaTerminos = true });
        Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());
        var reg = await ok.Content.ReadFromJsonAsync<JsonElement>();
        var sesion = reg.GetProperty("onboardingSessionId").GetGuid();
        Assert.True(reg.TryGetProperty("correoEnviado", out _));
        var personaId = Guid.Empty;
        try
        {
            await using (var scope = _factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
                personaId = await db.Personas.IgnoreQueryFilters().Where(p => p.Email == email).Select(p => p.Id).FirstAsync();
            }

            // Codigo equivocado: mensaje en espanol.
            var malo = await anon.PostAsJsonAsync("/api/onboarding/paso1/confirmar-email", new { OnboardingSessionId = sesion, Codigo = "000000" });
            Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);
            Assert.Contains("no es correcto", await ErrorAsync(malo));

            // Reenviar de inmediato: hay que esperar (60 s desde el primer envio).
            var pronto = await anon.PostAsJsonAsync("/api/onboarding/paso1/reenviar-codigo", new { OnboardingSessionId = sesion });
            Assert.Equal(HttpStatusCode.BadRequest, pronto.StatusCode);
            Assert.Contains("segundos", await ErrorAsync(pronto));

            // Sesion desconocida (como la respuesta neutra de un correo ya registrado): misma forma, sin pistas.
            var neutra = await anon.PostAsJsonAsync("/api/onboarding/paso1/reenviar-codigo", new { OnboardingSessionId = Guid.NewGuid() });
            Assert.True(neutra.IsSuccessStatusCode);
            Assert.Equal(60, (await neutra.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("esperaSegundos").GetInt32());
        }
        finally
        {
            if (personaId != Guid.Empty) await CleanAsync(Array.Empty<Guid>(), new[] { personaId });
        }
    }

    [Fact]
    public async Task OlaC_primeros_pasos_cuenta_unidades_residentes_y_equipo()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var (t, p, admin, _) = await CopropiedadAsync(sp, "CP Ola C Primeros pasos");
        var db = sp.GetRequiredService<PropiaDbContext>();
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var (_, con) = await CrearUsuarioAsync(um, db, "Carla", "Contadora");
        try
        {
            // Copropiedad recien creada: nada cargado (el propio administrador no cuenta como equipo).
            var cero = await admin.GetFromJsonAsync<JsonElement>("/api/mi-copropiedad/primeros-pasos");
            Assert.Equal(0, cero.GetProperty("unidades").GetInt32());
            Assert.Equal(0, cero.GetProperty("residentes").GetInt32());
            Assert.Equal(0, cero.GetProperty("equipo").GetInt32());

            await SqlTenantAsync(db, t.Id, $@"
                INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{t.Id}', '{con.Id}', 'Contador', 0, now());");
            var r = await admin.PostAsJsonAsync("/api/mi-copropiedad/unidades", new { Numero = "101", Tipo = 1 });
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

            var uno = await admin.GetFromJsonAsync<JsonElement>("/api/mi-copropiedad/primeros-pasos");
            Assert.Equal(1, uno.GetProperty("unidades").GetInt32());
            Assert.Equal(1, uno.GetProperty("equipo").GetInt32());
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id, con.Id }); }
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString() ?? "";
}
