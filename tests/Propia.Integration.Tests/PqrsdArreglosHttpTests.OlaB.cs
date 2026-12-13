using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Porteria;
using Propia.Domain.Entities;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Ola B de la auditoria (2026-12-12): rol del sistema "Vigilante" (migracion AddRolVigilante). El vigilante abre y cierra
/// su turno de porteria; Personal Operativo sigue sin Porteria.
/// </summary>
public partial class PqrsdArreglosHttpTests
{
    private static readonly Guid RolVigilante = Guid.Parse("a0000000-0000-0000-0000-000000000008");
    private static readonly Guid RolPersonalOperativo = Guid.Parse("a0000000-0000-0000-0000-000000000005");

    [Fact]
    public async Task OlaB_vigilante_abre_y_cierra_su_turno()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var (t, p, _, _) = await CopropiedadAsync(sp, "CP Ola B Vigilante");
        var db = sp.GetRequiredService<PropiaDbContext>();
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var (vigEmail, vig) = await CrearUsuarioAsync(um, db, "Victor", "Vigilante");
        var (opEmail, op) = await CrearUsuarioAsync(um, db, "Olga", "Operativa");
        await SqlTenantAsync(db, t.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES
              ('{Guid.NewGuid()}', '{t.Id}', '{vig.Id}', 'Vigilante', '{RolVigilante}', 1, now()),
              ('{Guid.NewGuid()}', '{t.Id}', '{op.Id}', 'Personal Operativo', '{RolPersonalOperativo}', 1, now());");
        try
        {
            var http = await LoginAsync(vigEmail, t.Id);
            var mp = await http.GetFromJsonAsync<JsonElement>("/api/mis-permisos");
            Assert.False(mp.GetProperty("esAdministrador").GetBoolean());

            var abrir = await http.PostAsJsonAsync("/api/porteria/turnos/abrir", new AbrirTurnoRequest(vig.Id, "Porteria principal"));
            Assert.True(abrir.IsSuccessStatusCode, await abrir.Content.ReadAsStringAsync());
            var turno = (await abrir.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var cerrar = await http.PostAsJsonAsync($"/api/porteria/turnos/{turno}/cerrar", new CerrarTurnoRequest("Sin novedad"));
            Assert.True(cerrar.IsSuccessStatusCode, await cerrar.Content.ReadAsStringAsync());
            // No borra: Eliminar no viene en el rol.
            Assert.Equal(HttpStatusCode.Forbidden, (await http.DeleteAsync($"/api/porteria/autorizaciones/{Guid.NewGuid()}")).StatusCode);

            // Personal Operativo sigue igual (sin Porteria).
            var opHttp = await LoginAsync(opEmail, t.Id);
            Assert.Equal(HttpStatusCode.Forbidden, (await opHttp.PostAsJsonAsync("/api/porteria/turnos/abrir", new AbrirTurnoRequest(op.Id, "Porteria principal"))).StatusCode);
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id, vig.Id, op.Id }); }
    }
}
