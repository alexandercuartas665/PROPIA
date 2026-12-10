using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Documentos;
using Propia.Application.SuperAdmin;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modelos de directorio de la Consola A&amp;D por HTTP: solo con sesion de Super Admin; el modelo "General" se siembra
/// solo y es el por defecto; se duplica, se edita y la vista previa de "Actualizar copropiedades" responde sin cambiar
/// nada. Sin sesion: 401.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class AdminModelosDirectorioHttpTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public AdminModelosDirectorioHttpTests(PostgresFixture fx) => _fx = fx;

    public async Task InitializeAsync()
    {
        _factory = new Factory(_fx.OwnerConnectionString);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        // Guarda: la API debe estar en la base del contenedor, nunca en propia_dev (no tocar datos reales).
        Assert.Equal(new Npgsql.NpgsqlConnectionStringBuilder(_fx.OwnerConnectionString).Port,
            new Npgsql.NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Port);
        var founder = await db.SuperAdminUsuarios.FirstOrDefaultAsync(u => u.Email == "founder@adgroup.com.co");
        if (founder is not null && (founder.MfaConfigurado || !founder.Activo))
        {
            founder.MfaConfigurado = false; founder.MfaSecret = null; founder.Activo = true;
            await db.SaveChangesAsync();
        }
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>ApiFactory con la cadena del contenedor fijada ANTES de Program (ver memoria apifactory-pega-a-propia-dev).</summary>
    private sealed class Factory : AuthFlowTests.ApiFactory
    {
        private readonly string _conn;
        public Factory(string conn) : base(conn) => _conn = conn;

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ConnectionStrings:Propia", _conn);
            builder.UseSetting("Jobs:Enabled", "false");
        }
    }

    private async Task<HttpClient> SesionAsync()
    {
        var c = _factory.CreateClient();
        var r = await c.PostAsJsonAsync("/admin/login", new SuperAdminLoginRequest("founder@adgroup.com.co", "PropiaFounder2026!"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var login = await r.Content.ReadFromJsonAsync<SuperAdminLoginResponse>();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return c;
    }

    [Fact]
    public async Task Super_admin_gestiona_modelos_y_previsualiza_la_actualizacion()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/admin/modelos-directorio")).StatusCode);

        var api = await SesionAsync();
        var lista = await api.GetFromJsonAsync<List<ModeloDirectorioResumenDto>>("/api/admin/modelos-directorio");
        var general = Assert.Single(lista!, m => m.EsPorDefecto);
        Assert.Equal(ModeloDirectorioGeneral.Nombre, general.Nombre);

        var sistemas = await api.GetFromJsonAsync<List<SistemaExpedienteDto>>("/api/admin/modelos-directorio/sistemas");
        Assert.Equal(12, sistemas!.Count);

        var det = await api.GetFromJsonAsync<ModeloDirectorioDto>($"/api/admin/modelos-directorio/{general.Id}");
        Assert.Equal(9, det!.Carpetas.Count(c => c.ParentId == null));

        // Duplicar, editar y validar.
        var r = await api.PostAsJsonAsync("/api/admin/modelos-directorio", new GuardarModeloRequest("[HTTP] Copia " + Guid.NewGuid().ToString("N")[..6], CopiarDeId: general.Id));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var copia = (await r.Content.ReadFromJsonAsync<ModeloDirectorioDto>())!;
        var rc = await api.PostAsJsonAsync($"/api/admin/modelos-directorio/{copia.Id}/carpetas", new CrearModeloCarpetaRequest("Gestion documental"));
        var nueva = (await rc.Content.ReadFromJsonAsync<ModeloCarpetaDto>())!;
        var dup = await api.PutAsJsonAsync($"/api/admin/modelos-directorio/carpetas/{nueva.Id}", new ActualizarModeloCarpetaRequest(Sistema: ExpedienteReglas.SistemaPqrsd));
        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);   // PQRSD ya esta ligado a otra carpeta del modelo
        Assert.Equal(HttpStatusCode.OK, (await api.PostAsJsonAsync($"/api/admin/modelos-directorio/carpetas/{nueva.Id}/campos",
            new GuardarModeloCampoRequest("Codigo TRD", Propia.Domain.Enums.TipoCampoTablero.Texto))).StatusCode);

        // Vista previa: responde por copropiedad y no cambia nada.
        var prev = await api.PostAsync($"/api/admin/modelos-directorio/{copia.Id}/actualizar-copropiedades?simular=true", null);
        Assert.Equal(HttpStatusCode.OK, prev.StatusCode);
        var dto = await prev.Content.ReadFromJsonAsync<ModeloPropagacionDto>();
        Assert.True(dto!.Simulado);

        // El por defecto no se elimina; la copia si.
        Assert.Equal(HttpStatusCode.BadRequest, (await api.DeleteAsync($"/api/admin/modelos-directorio/{general.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.DeleteAsync($"/api/admin/modelos-directorio/{copia.Id}")).StatusCode);
    }
}
