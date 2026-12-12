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
/// Ola A de la auditoria (2026-12-12): los correos que recibe la copropiedad solo los lee el Administrador, y el registro
/// exige aceptar los terminos y la politica de datos (Ley 1581).
/// </summary>
public partial class PqrsdArreglosHttpTests
{
    [Fact]
    public async Task OlaA_correos_recibidos_solo_administrador()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var (t, p, admin, _) = await CopropiedadAsync(sp, "CP Ola A Correos");
        var db = sp.GetRequiredService<PropiaDbContext>();
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var (conEmail, con) = await CrearUsuarioAsync(um, db, "Clara", "Consejera");
        var rol = await db.RolesCopropiedad.IgnoreQueryFilters().Where(r => r.TenantId == null && r.Nombre == "Consejero").Select(r => r.Id).FirstAsync();
        var buzon = Guid.NewGuid();
        var correo = Guid.NewGuid();
        await SqlTenantAsync(db, t.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{t.Id}', '{con.Id}', 'Consejero', '{rol}', 1, now());
            INSERT INTO buzones_correo (id, tenant_id, nombre, cuenta, imap_host, imap_port, activo, created_at)
              VALUES ('{buzon}', '{t.Id}', 'Administracion', 'admin@conjunto.test', 'imap.test', 993, false, now());
            INSERT INTO correos_recibidos (id, tenant_id, buzon_id, message_id, imap_uid, asunto, cuerpo, fecha_correo, estado, created_at)
              VALUES ('{correo}', '{t.Id}', '{buzon}', '<ola-a@test>', 1, 'Queja privada del 302', 'Datos personales del vecino', now(), 0, now());");
        try
        {
            var http = await LoginAsync(conEmail, t.Id);

            // La consejera no lee la bandeja ni un correo suelto.
            foreach (var ruta in new[] { "/api/correos-recibidos", $"/api/correos-recibidos/{correo}" })
            {
                var neg = await http.GetAsync(ruta);
                Assert.True(neg.StatusCode == HttpStatusCode.Forbidden, ruta);
                Assert.Contains("Administrador", await neg.Content.ReadAsStringAsync());
            }
            // Ve la lista de buzones (PQRSD la usa para elegir desde cual responder), pero sin los ultimos correos.
            var bzCon = await http.GetStringAsync("/api/correos-recibidos/buzones");
            Assert.Contains(buzon.ToString(), bzCon);
            Assert.DoesNotContain("Queja privada", bzCon);

            // El Administrador lo ve todo, igual que antes.
            Assert.Contains("Queja privada", await admin.GetStringAsync("/api/correos-recibidos"));
            Assert.Contains("Datos personales", await admin.GetStringAsync($"/api/correos-recibidos/{correo}"));
            Assert.Contains("Queja privada", await admin.GetStringAsync("/api/correos-recibidos/buzones"));
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id, con.Id }); }
    }

    [Fact]
    public async Task OlaA_registro_exige_aceptar_terminos()
    {
        var anon = _factory.CreateClient();
        var email = $"ola-a-{Guid.NewGuid():N}@propia.com.co";
        var r = await anon.PostAsJsonAsync("/api/onboarding/paso1/registrar", new { NombreCompleto = "Ana Prueba", Email = email, Password = "ClaveLarga123!" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var error = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();
        Assert.Contains("política de privacidad", error);
        // No quedo cuenta ni persona a medias.
        Assert.Equal(0L, await ContarAsync($"SELECT count(*) FROM asp_net_users WHERE email = '{email}'"));
        Assert.Equal(0L, await ContarAsync($"SELECT count(*) FROM personas WHERE email = '{email}'"));
    }
}
