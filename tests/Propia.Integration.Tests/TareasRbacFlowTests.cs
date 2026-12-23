using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Api.Mcp;
using Propia.Application.Auth;
using Propia.Application.Common;
using Propia.Application.MiCopropiedad;
using Propia.Application.Pqrsd;
using Propia.Application.Servicios;
using Propia.Application.ServiciosPublicos;
using Propia.Application.Tareas;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// H-5 (seguimiento re-revision VIGIA, modulo 2.10 Tareas): RBAC de escritura por rol a nivel HTTP.
/// Un Consejero SIN permisos recibe 403 en POST /api/tareas (gate Crear) y POST /api/tareas/tableros
/// (gate Aprobar); un Administrador pasa la autorizacion por bypass (control positivo). Reusa la
/// ApiFactory de AuthFlowTests (API completo + Postgres efimero via HTTP), como RbacFlowTests.
/// </summary>
[Collection(nameof(PostgresCollection))]
public partial class TareasRbacFlowTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private AuthFlowTests.ApiFactory _factory = null!;

    public TareasRbacFlowTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        _factory = new AuthFlowTests.ApiFactory(_fx.OwnerConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Consejero_sin_permiso_recibe_403_al_crear_tarea_y_tablero_y_Administrador_no()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP RBAC Tareas", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // ----- Consejero: rol sin rol_id -> sin permisos de Tareas -----
        var (consEmail, consPersona) = await CrearUsuarioAsync(userManager, db, "Con", "Sejero");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, consPersona.Id, "Consejero");
        var consClient = await LoginYSwitchAsync(consEmail, tenant.Id);

        // POST /api/tareas -> 403 (gate Crear). El cuerpo no importa: el 403 salta en el filtro de permiso
        // antes del binding/handler.
        var tareaCons = await consClient.PostAsJsonAsync("/api/tareas",
            new { titulo = "Tarea RBAC", prioridad = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, tareaCons.StatusCode);

        // POST /api/tareas/tableros -> 403 (gate Aprobar).
        var tableroCons = await consClient.PostAsJsonAsync("/api/tareas/tableros",
            new { nombre = "Tablero RBAC", descripcion = (string?)null, color = "#6D4FE3", usuarioPersonaIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.Forbidden, tableroCons.StatusCode);

        // ----- Administrador: control positivo por BYPASS (no se le siembran permisos) -----
        var (admEmail, admPersona) = await CrearUsuarioAsync(userManager, db, "Admin", "Tareas");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, admPersona.Id, "Administrador");
        var admClient = await LoginYSwitchAsync(admEmail, tenant.Id);

        // Crear tablero -> 201 (bypass; cuerpo valido). Prueba que el Admin llega al handler y crea.
        var tableroAdm = await admClient.PostAsJsonAsync("/api/tareas/tableros",
            new { nombre = "Tablero Admin", descripcion = (string?)null, color = "#6D4FE3", usuarioPersonaIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.Created, tableroAdm.StatusCode);

        // Crear tarea -> NO 403 (bypass). Puede ser 201 o fallar por validacion de negocio, pero nunca 403.
        var tareaAdm = await admClient.PostAsJsonAsync("/api/tareas",
            new { titulo = "Tarea Admin", prioridad = 1 });
        Assert.NotEqual(HttpStatusCode.Forbidden, tareaAdm.StatusCode);

        // ----- La tool crear_tarea (Paty) exige el mismo permiso; el agente de WhatsApp corre como servicio, sin rol -----
        async Task<bool> PorTool(params Claim[] claims)
        {
            await using var s = _factory.Services.CreateAsyncScope();
            s.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant.Id);
            var http = new HttpFijo { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "prueba")) } };
            var res = await TareasAgenteTools.CrearTarea(s.ServiceProvider.GetRequiredService<ITareasService>(), s.ServiceProvider.GetRequiredService<PropiaDbContext>(),
                s.ServiceProvider.GetRequiredService<ITenantContext>(), s.ServiceProvider.GetRequiredService<IAgentCallContext>(),
                s.ServiceProvider.GetRequiredService<IRolesService>(), http, "Tarea por Paty", CancellationToken.None);
            Assert.True(res.DryRun);
            if (!res.Exito) Assert.Contains("no tiene permiso para crear tareas", res.Mensaje);
            return res.Exito;
        }
        Assert.False(await PorTool(new Claim("persona_id", consPersona.Id.ToString())));
        Assert.False(await PorTool());
        Assert.True(await PorTool(new Claim("persona_id", admPersona.Id.ToString())));
        Assert.True(await PorTool(new Claim("sub", AgentDispatcher.DispatcherServiceUserId.ToString())));

        // ----- Mi Copropiedad y Servicios por Paty: mismo permiso que la pantalla. Todo en dry-run -----
        async Task<ResultadoCreacionMcp> Con(Guid persona, Func<IServiceProvider, IHttpContextAccessor, Task<ResultadoCreacionMcp>> tool)
        {
            await using var s = _factory.Services.CreateAsyncScope();
            s.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant.Id);
            var http = new HttpFijo { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("persona_id", persona.ToString()) }, "prueba")) } };
            return await tool(s.ServiceProvider, http);
        }
        var pruebas = new Dictionary<string, Func<IServiceProvider, IHttpContextAccessor, Task<ResultadoCreacionMcp>>>
        {
            ["crear unidad"] = (p, h) => MiCopropiedadCreacionTools.CrearUnidad(new CrearUnidadRequest("P-1", TipoUnidad.Apartamento, null, 0.01m, null, null, null, null, null, null),
                p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<PropiaDbContext>(), p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None),
            ["editar identidad"] = (p, h) => MiCopropiedadEdicionTools.ActualizarIdentidad(
                p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<PropiaDbContext>(), p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None, descripcion: "Prueba"),
            ["crear servicio"] = (p, h) => ServiciosCreacionTools.CrearServicio(new CrearServicioRequest(TipoServicio.Aseo, "Aseo", null, null, null, "Proveedor", null, null),
                p.GetRequiredService<IServiciosService>(), p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<PropiaDbContext>(), p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None),
        };
        foreach (var (nombre, tool) in pruebas)
        {
            var negada = await Con(consPersona.Id, tool);
            Assert.False(negada.Exito, nombre);
            Assert.Matches("no tiene permiso|solo los ve y gestiona el Administrador", negada.Mensaje);
            var permitida = await Con(admPersona.Id, tool);
            Assert.True(permitida.Exito, $"{nombre}: {permitida.Mensaje}");
        }

        // Consultar Servicios por Paty: solo Administrador, igual que la pantalla.
        async Task VerServicios(Guid persona)
        {
            await using var s = _factory.Services.CreateAsyncScope();
            var p = s.ServiceProvider;
            p.GetRequiredService<ITenantContext>().SetTenant(tenant.Id);
            var http = new HttpFijo { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("persona_id", persona.ToString()) }, "prueba")) } };
            await ServiciosConsultaTools.ListarServicios(p.GetRequiredService<IServiciosService>(), p.GetRequiredService<IRolesService>(), http, CancellationToken.None);
            await ServiciosConsultaTools.ResumenServiciosPublicos(p.GetRequiredService<IServiciosPublicosService>(), p.GetRequiredService<IRolesService>(), http, CancellationToken.None);
        }
        await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => VerServicios(consPersona.Id));
        await VerServicios(admPersona.Id);

        // ----- Consultas de Paty segun el rol: un Vigilante no ve contratos, finanzas, bitacora ni PQRSD -----
        var (_, vigPersona) = await CrearUsuarioAsync(userManager, db, "Vigilante", "Paty");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, vigPersona.Id, "Vigilante");
        async Task<T> Como<T>(Guid persona, Func<IServiceProvider, IHttpContextAccessor, Task<T>> tool)
        {
            await using var s = _factory.Services.CreateAsyncScope();
            s.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant.Id);
            return await tool(s.ServiceProvider, new HttpFijo { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("persona_id", persona.ToString()) }, "prueba")) } });
        }
        var consultas = new Func<IServiceProvider, IHttpContextAccessor, Task<object>>[]
        {
            async (p, h) => await MiCopropiedadConsultaTools.ListarContratos(p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None),
            async (p, h) => await MiCopropiedadConsultaTools.ContratosPorVencer(p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None),
            async (p, h) => await MiCopropiedadConsultaTools.Finanzas(p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None),
            async (p, h) => await MiCopropiedadConsultaTools.Bitacora(p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<IRolesService>(), h, 10, CancellationToken.None),
        };
        foreach (var c in consultas)
        {
            await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => Como(vigPersona.Id, c));
            Assert.NotNull(await Como(admPersona.Id, c));
        }

        // El equipo ve el caso completo; el Vigilante no; el residente (tiene "Ver" en la matriz) tampoco por aqui.
        var (_, resPersona) = await CrearUsuarioAsync(userManager, db, "Residente", "Paty");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, resPersona.Id, "Portal Residente");
        var radicado = await Como(admPersona.Id, async (p, _) =>
        {
            var svc = p.GetRequiredService<IPqrsdService>();
            var cat = (await svc.ListarCategoriasAsync(CancellationToken.None))[0];
            return (await svc.RadicarAsync(new RadicarPqrsdRequest(TipoPqrsd.Queja, cat.Id, "Fuga de agua en el pasillo del primer piso.", false, null, RadicadorPersonaId: admPersona.Id), CancellationToken.None)).NumeroRadicado;
        });
        Task<PqrsdAgenteTools.EstadoPqrResultado> Caso(Guid persona) => Como(persona, (p, h) => PqrsdAgenteTools.EstadoPqr(p.GetRequiredService<IPqrsdService>(), p.GetRequiredService<PropiaDbContext>(),
            p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IAgentCallContext>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None, radicado));
        var completo = await Caso(admPersona.Id);
        Assert.Contains("Fuga de agua", completo.Pqr!.Descripcion);
        Assert.NotNull(completo.Equipo);
        Assert.False((await Caso(vigPersona.Id)).Encontrado);
        Assert.False((await Caso(resPersona.Id)).Encontrado);

        // ----- Ola 2: el equipo gestiona PQRSD por Paty. En propuesta no se guarda nada -----
        Guid pasillo = default;
        await Como(admPersona.Id, async (p, _) =>
        {
            pasillo = (await p.GetRequiredService<IMiCopropiedadService>().CrearUnidadAsync(new CrearUnidadRequest("PQ-7", TipoUnidad.Apartamento, null, 0m, null, null, null, null, null, null), CancellationToken.None)).Id;
            var pdb = p.GetRequiredService<PropiaDbContext>();
            pdb.UnidadPersonas.Add(new UnidadPersona { TenantId = tenant.Id, UnidadId = pasillo, PersonaId = resPersona.Id, Rol = RolUnidadPersona.Residente, Activo = true });
            await pdb.SaveChangesAsync();
            return true;
        });
        Task<ResultadoCreacionMcp> Pq(Guid persona, Func<IPqrsdService, PropiaDbContext, ITenantContext, IRolesService, IHttpContextAccessor, Task<ResultadoCreacionMcp>> tool)
            => Como(persona, (p, h) => tool(p.GetRequiredService<IPqrsdService>(), p.GetRequiredService<PropiaDbContext>(), p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IRolesService>(), h));
        Task<int> Casos() => Como(admPersona.Id, (p, _) => p.GetRequiredService<PropiaDbContext>().PqrsdExpedientes.CountAsync());
        Task<ResultadoCreacionMcp> Radicar(Guid quien, bool dryRun, string? unidad = "PQ-7", string? solicitante = null, string tipo = "peticion", bool reservada = false)
            => Pq(quien, (s, d, t, r, h) => PqrsdEquipoTools.Radicar(s, d, t, r, h, tipo, "Hay una fuga de agua en el pasillo.", CancellationToken.None, unidad, solicitante, identidadReservada: reservada, dryRun: dryRun));

        var antesPq = await Casos();
        foreach (var sin in new[] { consPersona.Id, vigPersona.Id, resPersona.Id })
            Assert.Contains("no tiene permiso", (await Radicar(sin, false)).Mensaje);
        Assert.Contains("DILE al usuario", (await Radicar(admPersona.Id, true)).Mensaje);
        Assert.Contains("Falta la unidad", (await Radicar(admPersona.Id, true, unidad: null)).Mensaje);
        Assert.Contains("No encontre a 'Pepita'", (await Radicar(admPersona.Id, true, solicitante: "Pepita")).Mensaje);
        Assert.Contains("solo se puede reservar", (await Radicar(admPersona.Id, true, reservada: true)).Mensaje);
        Assert.Contains("No reconoci el tipo", (await Radicar(admPersona.Id, true, tipo: "demanda")).Mensaje);
        Assert.Equal(antesPq, await Casos());
        var rad = await Radicar(admPersona.Id, false, unidad: null, solicitante: "residente paty");
        Assert.True(rad.Exito, rad.Mensaje);
        Assert.Equal(antesPq + 1, await Casos());
        var nuevo = await Como(admPersona.Id, (p, _) => p.GetRequiredService<PropiaDbContext>().PqrsdExpedientes.AsNoTracking().OrderByDescending(x => x.CreatedAt).FirstAsync());
        Assert.Equal((resPersona.Id, (Guid?)pasillo), (nuevo.RadicadorPersonaId, nuevo.UnidadPrivadaId));

        // Asignar: solo a quien puede atender PQRSD, y sin borrar la unidad del caso.
        Task<ResultadoCreacionMcp> Asignar(Guid quien, string a, bool dryRun) => Pq(quien, (s, d, t, r, h) => PqrsdEquipoTools.Asignar(s, d, t, r, h, nuevo.NumeroRadicado, a, CancellationToken.None, dryRun));
        Assert.Contains("no tiene permiso", (await Asignar(vigPersona.Id, "yo", false)).Mensaje);
        Assert.Contains("No encontre a", (await Asignar(admPersona.Id, "Vigilante Paty", true)).Mensaje);
        Assert.True((await Asignar(admPersona.Id, "yo", true)).Exito);
        var asignada = await Asignar(admPersona.Id, "admin tareas", false);
        Assert.True(asignada.Exito, asignada.Mensaje);
        Assert.Contains("ya es responsable", (await Asignar(admPersona.Id, "yo", true)).Mensaje);

        // Cambiar de estado: ni responder ni cerrar.
        Task<ResultadoCreacionMcp> Mover(string a, bool dryRun) => Pq(admPersona.Id, (s, d, t, r, h) => PqrsdEquipoTools.CambiarEstado(s, d, t, r, h, nuevo.NumeroRadicado, a, CancellationToken.None, dryRun));
        var estados = await Como(admPersona.Id, (p, _) => p.GetRequiredService<IPqrsdService>().ListarEstadosAsync(CancellationToken.None));
        string Col(EstadoPqrsd e) => estados.First(x => x.SemanticaLegal == e).Nombre;
        foreach (var vetado in new[] { EstadoPqrsd.Respondida, EstadoPqrsd.Cerrada })
            Assert.Contains("se hace en el modulo PQRSD", (await Mover(Col(vetado), false)).Mensaje);
        Assert.True((await Mover(Col(EstadoPqrsd.EnGestion), true)).Exito);
        var movida = await Mover(Col(EstadoPqrsd.EnGestion), false);
        Assert.True(movida.Exito, movida.Mensaje);

        // Borrador: queda sin enviar, con el texto escapado, y el caso sigue en gestion.
        Task<ResultadoCreacionMcp> Borrador(bool dryRun) => Pq(admPersona.Id, (s, d, t, r, h) => PqrsdEquipoTools.GuardarBorrador(s, d, t, r, h, nuevo.NumeroRadicado, "Ya revisamos la tuber\u00eda <b>rota</b>.\n\nGracias por avisar.", CancellationToken.None, dryRun: dryRun));
        Assert.True((await Borrador(true)).Exito);
        Assert.Empty(await Como(admPersona.Id, (p, _) => p.GetRequiredService<IPqrsdService>().ListarRespuestasAsync(nuevo.Id, CancellationToken.None)));
        Assert.True((await Borrador(false)).Exito);
        var resp = Assert.Single(await Como(admPersona.Id, (p, _) => p.GetRequiredService<IPqrsdService>().ListarRespuestasAsync(nuevo.Id, CancellationToken.None)));
        Assert.False(resp.Enviada);
        Assert.DoesNotContain("<b>", resp.CuerpoHtml);
        Assert.Contains("Gracias por avisar.", resp.CuerpoHtml);
        var final = await Como(admPersona.Id, (p, _) => p.GetRequiredService<PropiaDbContext>().PqrsdExpedientes.AsNoTracking().FirstAsync(x => x.Id == nuevo.Id));
        Assert.Equal((EstadoPqrsd.EnGestion, (Guid?)admPersona.Id, (Guid?)pasillo), (final.Estado, final.AsignadoPersonaId, final.UnidadPrivadaId));

        // Unidades: totales de lo filtrado y pocas filas; asignar un coeficiente no borra los demas del total.
        await Como(admPersona.Id, async (p, _) =>
        {
            var svc = p.GetRequiredService<IMiCopropiedadService>();
            Guid primera = default;
            foreach (var (num, tipo, coef) in new[] { ("101", TipoUnidad.Apartamento, 60m), ("1101", TipoUnidad.Apartamento, 30m), ("D-1", TipoUnidad.UtilCuarto, 0m) })
            {
                var u = await svc.CrearUnidadAsync(new CrearUnidadRequest(num, tipo, null, coef, null, null, null, null, null, null), CancellationToken.None);
                if (num == "101") primera = u.Id;
            }
            var todas = await MiCopropiedadConsultaTools.ListarUnidades(svc, CancellationToken.None, cuantas: 1);
            Assert.Equal((4, 90m, 2, 1), (todas.Total, todas.SumaCoeficientes, todas.CoeficienteEnCero, todas.Unidades.Count));
            Assert.Equal(1, todas.PorTipo["Cuarto \u00fatil"]);
            var busca = await MiCopropiedadConsultaTools.ListarUnidades(svc, CancellationToken.None, buscar: "101");
            Assert.Equal(new[] { "101", "1101" }, busca.Unidades.Select(u => u.Numero));
            Assert.Equal("D-1", Assert.Single((await MiCopropiedadConsultaTools.ListarUnidades(svc, CancellationToken.None, tipo: "cuartos")).Unidades).Numero);
            var principal = (await svc.ListTiposCoeficienteAsync(CancellationToken.None)).Single(t => t.EsPrincipal);
            await svc.SetCoeficienteUnidadAsync(primera, new SetCoeficienteUnidadRequest(principal.Id, 50m), CancellationToken.None);
            Assert.Equal(80m, (await svc.ListTiposCoeficienteAsync(CancellationToken.None)).Single(t => t.EsPrincipal).SumaActual);
            return true;
        });

        // Un segundo recibo del mismo mes no entra.
        var recibos = await Como(admPersona.Id, async (p, h) =>
        {
            var sp = p.GetRequiredService<IServiciosPublicosService>();
            var cuenta = await sp.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Acueducto, "Agua", "Acueducto", null, null, "m3", 25), CancellationToken.None);
            Task<ResultadoCreacionMcp> Registrar(int mes) => ServiciosCreacionTools.RegistrarConsumo(cuenta.Id, new CrearRegistroConsumoRequest(2026, mes, 10m, 1000m, EstadoRegistroConsumo.Confirmado, null), sp,
                p.GetRequiredService<IMiCopropiedadService>(), p.GetRequiredService<PropiaDbContext>(), p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IRolesService>(), h, CancellationToken.None, dryRun: false);
            return new[] { await Registrar(10), await Registrar(10), await Registrar(11) };
        });
        Assert.Equal(new[] { true, false, true }, recibos.Select(r => r.Exito));
        Assert.Contains("Ya hay un recibo", recibos[1].Mensaje);

        // ----- La fecha de vencimiento que se le dice a Paty queda en la tarea -----
        Task<ResultadoCreacionMcp> ConFecha(string fecha, bool dryRun) => Con(admPersona.Id, (p, h) => TareasAgenteTools.CrearTarea(p.GetRequiredService<ITareasService>(), p.GetRequiredService<PropiaDbContext>(),
            p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IAgentCallContext>(), p.GetRequiredService<IRolesService>(), h, "Tarea con fecha", CancellationToken.None, vencimiento: fecha, dryRun: dryRun));
        Assert.Contains("vence 2027-01-15", (await ConFecha("2027-01-15", true)).Mensaje);
        Assert.Contains("fecha de vencimiento", (await ConFecha("el viernes", true)).Mensaje);
        Assert.False((await ConFecha("el viernes", false)).Exito);
        var creada = await ConFecha("15/01/2027", false);
        Assert.True(creada.Exito, creada.Mensaje);
        await using (var s = _factory.Services.CreateAsyncScope())
        {
            s.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant.Id);
            var fechas = await s.ServiceProvider.GetRequiredService<PropiaDbContext>().Tareas.AsNoTracking().Where(x => x.Titulo == "Tarea con fecha").Select(x => x.FechaVencimiento).ToListAsync();
            Assert.Equal(new DateOnly(2027, 1, 15), Assert.Single(fechas));
        }

        await CleanAsync(tenant.Id, new[] { consPersona.Id, admPersona.Id, vigPersona.Id, resPersona.Id });
    }

    private sealed class HttpFijo : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }

    // ---- Helpers de setup (duplicados de RbacFlowTests a proposito: no tocar el test transversal) ----

    private static async Task<(string email, Persona persona)> CrearUsuarioAsync(
        UserManager<ApplicationUser> userManager, PropiaDbContext db, string nombres, string apellidos)
    {
        var persona = new Persona
        {
            TipoDocumento = TipoDocumento.CC,
            Documento = $"D{Guid.NewGuid():N}".Substring(0, 18),
            Nombres = nombres,
            Apellidos = apellidos
        };
        db.Personas.Add(persona);
        await db.SaveChangesAsync();

        var email = $"rbac-tareas-{Guid.NewGuid():N}@propia.com.co";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, PersonaId = persona.Id, EmailConfirmed = true };
        var created = await userManager.CreateAsync(user, "Password1234!");
        Assert.True(created.Succeeded, string.Join(",", created.Errors.Select(e => e.Description)));
        return (email, persona);
    }

    private async Task<HttpClient> LoginYSwitchAsync(string email, Guid tenantId)
    {
        var client = _factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/connect/token", new LoginRequest(email, "Password1234!"));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login!.AccessToken);

        if (login.ActiveTenantId is null)
        {
            var sw = await client.PostAsJsonAsync("/connect/switch-tenant", new SwitchTenantRequest(tenantId));
            Assert.Equal(HttpStatusCode.OK, sw.StatusCode);
            var switched = await sw.Content.ReadFromJsonAsync<LoginResponse>();
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", switched!.AccessToken);
        }
        return client;
    }

    private static async Task InsertUsuarioTenantConRLSAsync(PropiaDbContext db, Guid tenantId, Guid personaId, string rol)
    {
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
                SELECT set_config('app.tenant_id', '{tenantId}', false);
                INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at)
                VALUES ('{Guid.NewGuid()}', '{tenantId}', '{personaId}', '{rol}', 1, now());";
            await cmd.ExecuteNonQueryAsync();
        }
        finally
        {
            if (opened) await conn.CloseAsync();
        }
    }

    // Limpieza con conexion OWNER (bypasea RLS), igual patron que TareasFlowTests.CleanTenant.
    // El trigger append-only de tarea_historial se desactiva para poder borrar (solo dev/test).
    // Borrar el tenant al final elimina en cascada tableros/tablero_usuarios/tablero_campos.
    private async Task CleanAsync(Guid tenantId, Guid[] personaIds)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE tarea_historial DISABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_historial WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE tarea_historial ENABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_comentarios WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_etiqueta_asignaciones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_campo_valores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_colaboradores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tareas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_etiquetas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_estados WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE pqrsd_historial_estados DISABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM pqrsd_historial_estados WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE pqrsd_historial_estados ENABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidad_personas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM pqrsd_expedientes WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE persona_id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM usuarios_tenant WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }
}
