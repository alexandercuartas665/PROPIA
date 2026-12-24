using System.Diagnostics;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Propia.Api.Mcp;
using Propia.Application.Common;
using Propia.Application.Directorio;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Mantenimiento;
using Propia.Application.MiCopropiedad;
using Propia.Application.Pqrsd;
using Propia.Application.Programaciones;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Paty crea por lote desde un archivo adjunto: unidades, terceros, PQRSD y mantenimientos. Con el permiso de cada
/// modulo, sin guardar nada en propuesta, sin duplicar y sin que una fila mala frene a las demas.</summary>
public partial class TareasRbacFlowTests
{
    [Fact]
    public async Task Paty_crea_por_lote_desde_un_archivo_unidades_terceros_pqrsd_y_mantenimientos()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var tenant = new Tenant { Nombre = "CP Paty Lotes", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        var otro = new Tenant { Nombre = "CP Paty Lotes B", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var (_, adm) = await CrearUsuarioAsync(um, db, "Lina", "Lotes");
        var (_, vig) = await CrearUsuarioAsync(um, db, "Victor", "Turno");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, adm.Id, "Administrador");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, vig.Id, "Vigilante");
        var usuario = Guid.NewGuid();

        async Task<T> En<T>(Guid tenantId, Claim quien, Func<IServiceProvider, IHttpContextAccessor, Task<T>> f)
        {
            await using var s = _factory.Services.CreateAsyncScope();
            s.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
            return await f(s.ServiceProvider, new HttpFijo { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(quien.Type == "sub" ? new[] { quien } : new[] { quien, new Claim("user_id", usuario.ToString()) }, "prueba")) } });
        }
        Claim admin = new("persona_id", adm.Id.ToString()), vigilante = new("persona_id", vig.Id.ToString()), whatsapp = new("sub", AgentDispatcher.DispatcherServiceUserId.ToString());
        Task<T> Db<T>(Func<PropiaDbContext, Task<T>> f, Guid? cop = null) => En(cop ?? tenant.Id, admin, (p, _) => f(p.GetRequiredService<PropiaDbContext>()));
        static T G<T>(IServiceProvider p) where T : notnull => p.GetRequiredService<T>();
        var ct = CancellationToken.None;

        // Cada archivo queda adjunto a una conversacion del usuario, como en el chat.
        Task<Guid> Archivo(string[] columnas, params object?[][] filas) => Db(async d =>
        {
            var c = new PatyConversacion { TenantId = tenant.Id, UsuarioId = usuario, Titulo = "lote", ActividadAt = DateTimeOffset.UtcNow };
            var a = new PatyAdjunto { TenantId = tenant.Id, ConversacionId = c.Id, Conversacion = c, Nombre = "lote.xlsx", Filas = filas.Length, DatosJson = PatyTablas.AJson(new[] { new PatyTabla("Hoja1", columnas, filas) }) };
            d.Add(c);
            d.Add(a);
            await d.SaveChangesAsync();
            return a.Id;
        });
        static object?[] F(params object?[] celdas) => celdas;
        static string Detalle(ResultadoCreacionMcp r) => r.Mensaje + " " + JsonSerializer.Serialize(r.Recurso, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        // ----- Unidades -----
        var aUni = await Archivo(new[] { "Numero", "Torre", "Tipo", "Coeficiente", "Area", "Paga", "Piso" },
            F("101", "T1", "Apto", "0,25", 72.5m, "Si", 1m), F("102", "T1", "apartamento", 0.3m, "60.5", "no", "Primero"), F("102", "T1", "Apartamento", 0.3m, null, null, null),
            F("P-1", null, "Garaje", null, null, null, null), F("X-9", null, "Nave espacial", null, null, null, null), F(null, null, "Local", null, null, null, null), F("L-1", null, "Local", 250m, null, null, null));
        Task<ResultadoCreacionMcp> Uni(Claim quien, bool dryRun, Guid? id = null, string? tipo = null, string? cTipo = "Tipo") => En(tenant.Id, quien, (p, h) => PatyArchivoCreacionTools.CrearUnidades(G<IMiCopropiedadService>(p), G<PropiaDbContext>(p), G<ITenantContext>(p),
            G<IRolesService>(p), h, id ?? aUni, "Numero", ct, columnaTorre: id is null ? "Torre" : null, columnaTipo: cTipo, tipo: tipo, columnaPiso: id is null ? "Piso" : null, columnaCoeficiente: id is null ? "Coeficiente" : null,
            columnaArea: id is null ? "Area" : null, columnaPagaAdministracion: id is null ? "Paga" : null, dryRun: dryRun));
        Assert.Contains("no tiene permiso", (await Uni(vigilante, false)).Mensaje);
        Assert.Contains("solo la hace el equipo", (await Uni(whatsapp, false)).Mensaje);
        Assert.Contains("Falta el tipo", (await Uni(admin, true, cTipo: null)).Mensaje);
        var prop = await Uni(admin, true);
        Assert.True(prop.Exito, prop.Mensaje);
        Assert.Contains("3 unidades. 4 fila(s) no se crearian", prop.Mensaje);
        Assert.Contains("coeficientes es 0.55", prop.Mensaje);
        var det = Detalle(prop);
        Assert.Contains("fila 3 (T1-102): Ya existe", det);
        Assert.Contains("fila 5 (X-9): no existe el tipo 'Nave espacial'", det);
        Assert.Contains("fila 6: no tiene numero", det);
        Assert.Contains("'250' no esta entre 0 y 100", det);
        Assert.Contains("piso 'Primero' no es un numero", det);
        Assert.Equal(0, await Db(d => d.UnidadesPrivadas.CountAsync()));
        Assert.True((await Uni(admin, false)).Exito);
        var us = await Db(d => d.UnidadesPrivadas.AsNoTracking().OrderBy(u => u.Numero).ToListAsync());
        Assert.Equal(new[] { ("P-1", TipoUnidad.Parqueadero, 0m, true), ("T1-101", TipoUnidad.Apartamento, 0.25m, true), ("T1-102", TipoUnidad.Apartamento, 0.3m, false) }, us.Select(u => (u.Numero, u.Tipo, u.CoeficientePropiedad, u.PagaAdministracion)).ToArray());
        Assert.Equal((72.5m, 60.5m), (us[1].AreaM2!.Value, us[2].AreaM2!.Value));
        Assert.Contains("Ninguna fila sirve", (await Uni(admin, false)).Mensaje);   // confirmar dos veces no duplica
        // Desde otra copropiedad el archivo no existe.
        await InsertUsuarioTenantConRLSAsync(db, otro.Id, adm.Id, "Administrador");
        Assert.Contains("ya no esta en la conversacion", (await En(otro.Id, admin, (p, h) => PatyArchivoCreacionTools.CrearUnidades(G<IMiCopropiedadService>(p), G<PropiaDbContext>(p), G<ITenantContext>(p), G<IRolesService>(p), h, aUni, "Numero", ct, tipo: "Local"))).Mensaje);

        var a500 = await Archivo(new[] { "Numero", "Nota" }, Enumerable.Range(1, 500).Select(i => F($"PQ-{i}", "x")).ToArray());
        var reloj = Stopwatch.StartNew();
        var muchas = await Uni(admin, false, a500, "Parqueadero", null);
        Assert.True(muchas.Exito, muchas.Mensaje);
        Assert.Contains("500 unidades creadas", muchas.Mensaje);
        Assert.Equal(503, await Db(d => d.UnidadesPrivadas.CountAsync()));
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(60), $"500 unidades en {reloj.Elapsed}");   // la conexion espera 2 minutos
        var a501 = await Archivo(new[] { "Numero", "Nota" }, Enumerable.Range(1, 501).Select(i => F($"Z-{i}", "x")).ToArray());
        Assert.Contains("el maximo es 500", (await Uni(admin, true, a501, "Parqueadero", null)).Mensaje);

        // ----- Terceros: el de otra copropiedad se enlaza sin tocar sus datos -----
        var raiz = Random.Shared.Next(10_000_000, 99_999_999);
        string Nit(int k) => $"9{raiz + k}";
        var (nit1, nit2, nit3) = (Nit(1), Nit(2), Nit(3));
        var dv = await En(tenant.Id, admin, (p, _) => Task.FromResult(new Func<string, string>(G<IDirectorioService>(p).CalcularDigitoVerificacionNit)));
        await En(otro.Id, admin, (p, _) => G<IDirectorioService>(p).CrearEmpresaAsync(new CrearEmpresaRequest(Nit(3), null, "Vecina SAS", null, "vecina@example.test", null, null, null, null, null, null), ct));
        var malo = dv(Nit(4)) == "1" ? "2" : "1";
        var cedula = $"10{raiz}";
        var aTer = await Archivo(new[] { "Nombre", "Documento", "Tipo doc", "Correo", "Servicio" },
            F("Ascensores Lote SAS", $"{Nit(1)}-{dv(Nit(1))}", "NIT", "uno@example.test", "Ascensores"), F("Jardines Lote SAS", Nit(2) + dv(Nit(2)), "NIT", null, "Jardineria"), F("Otro nombre", Nit(3), "NIT", "nuevo@example.test", null),
            F("Digito Malo SAS", $"{Nit(4)}-{malo}", "NIT", null, null), F("Correo Malo SAS", Nit(5), "NIT", "sin-arroba", null), F("Ana Maria Perez Gomez", cedula, "Cedula", "ana@example.test", null), F("Jardines repetido", Nit(2), "NIT", null, null), F("Sin documento", null, "NIT", null, null));
        Task<ResultadoCreacionMcp> Ter(Claim quien, bool dryRun) => En(tenant.Id, quien, (p, h) => PatyArchivoCreacionTools.CrearTerceros(G<IDirectorioService>(p), G<PropiaDbContext>(p), G<ITenantContext>(p), G<IRolesService>(p), h, aTer,
            "Nombre", "Documento", ct, columnaTipoDocumento: "Tipo doc", columnaCorreo: "Correo", columnaServicio: "Servicio", dryRun: dryRun));
        Assert.Contains("no tiene permiso", (await Ter(vigilante, false)).Mensaje);
        prop = await Ter(admin, true);
        Assert.Contains("4 terceros. 4 fila(s) no se crearian", prop.Mensaje);
        det = Detalle(prop);
        Assert.Contains("DV inv", det);
        Assert.Contains("El correo 'sin-arroba'", det);
        Assert.Contains("fila 7 (Jardines repetido): ya esta en Terceros", det);
        Assert.Contains("Otro nombre: ya estaba registrado en PROPIA", det);
        Task<int> Vinculos() => Db(d => d.DirectorioVinculos.CountAsync());
        var antes = await Vinculos();
        Assert.False(await Db(d => d.Empresas.IgnoreQueryFilters().AnyAsync(e => e.Nit == nit1)));
        Assert.Contains("4 terceros creados", (await Ter(admin, false)).Mensaje);
        Assert.Equal(antes + 4, await Vinculos());
        var jardines = await Db(d => d.Empresas.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Nit == nit2));
        Assert.Equal((dv(Nit(2)), "Jardineria"), (jardines.DigitoVerificacion, jardines.SectorEconomico));
        var vecina = await Db(d => d.Empresas.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Nit == nit3));
        Assert.Equal(("Vecina SAS", "vecina@example.test"), (vecina.RazonSocial, vecina.Email));
        var ana = await Db(d => d.Personas.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.Documento == cedula));
        Assert.Equal(("Ana Maria", "Perez Gomez"), (ana.Nombres, ana.Apellidos));
        Assert.Contains("Ninguna fila sirve", (await Ter(admin, false)).Mensaje);

        // ----- PQRSD -----
        await Db(async d =>
        {
            var u = await d.UnidadesPrivadas.FirstAsync(x => x.Numero == "T1-101");
            d.UnidadPersonas.Add(new UnidadPersona { TenantId = tenant.Id, UnidadId = u.Id, PersonaId = ana.Id, Rol = RolUnidadPersona.Residente, Activo = true });
            return await d.SaveChangesAsync();
        });
        const string ruido = "Hay ruido excesivo en las noches del fin de semana.";
        var aPq = await Archivo(new[] { "Tipo", "Unidad", "Caso", "Medio" }, F("Queja", "T1-101", ruido, "Llamada"), F("queja", "T1-101", ruido.ToUpperInvariant(), null), F("Peticion", "ZZ-999", "Pide copia del reglamento de propiedad horizontal.", null), F("Peticion", "T1-101", "Muy corto", null));
        Task<ResultadoCreacionMcp> Pq(Claim quien, bool dryRun) => En(tenant.Id, quien, (p, h) => PatyArchivoCreacionTools.CrearPqrsd(G<IPqrsdService>(p), G<PropiaDbContext>(p), G<ITenantContext>(p), G<IRolesService>(p), h, aPq, "Caso", ct,
            columnaTipo: "Tipo", columnaUnidad: "Unidad", columnaMedio: "Medio", dryRun: dryRun));
        Assert.Contains("no tiene permiso", (await Pq(vigilante, false)).Mensaje);
        prop = await Pq(admin, true);
        Assert.Contains("1 PQRSD. 3 fila(s)", prop.Mensaje);
        Assert.Contains("le avisa el radicado", prop.Mensaje);
        Assert.Contains("ya tiene ese mismo caso abierto", Detalle(prop));
        Assert.Equal(0, await Db(d => d.PqrsdExpedientes.CountAsync()));
        var rad = await Pq(admin, false);
        Assert.True(rad.Exito, Detalle(rad));
        var caso = await Db(d => d.PqrsdExpedientes.AsNoTracking().SingleAsync());
        Assert.Equal((ana.Id, ruido, MedioRecepcionPqrsd.Telefonico), (caso.RadicadorPersonaId, caso.Descripcion, caso.MedioRecepcion!.Value));
        Assert.Contains("Ninguna fila sirve", (await Pq(admin, false)).Mensaje);

        // Un lote que se alarga se detiene en orden, y al repetirlo sigue con lo que falta.
        var aLargo = await Archivo(new[] { "Unidad", "Caso" }, Enumerable.Range(1, 3).Select(i => F("T1-101", $"Solicitud numero {i} con texto suficiente.")).ToArray());
        Task<ResultadoCreacionMcp> Largo() => En(tenant.Id, admin, (p, h) => PatyArchivoCreacionTools.CrearPqrsd(G<IPqrsdService>(p), G<PropiaDbContext>(p), G<ITenantContext>(p), G<IRolesService>(p), h, aLargo, "Caso", ct, tipo: "Queja", columnaUnidad: "Unidad", dryRun: false));
        var antesTiempo = PatyArchivoCreacionTools.TiempoLote;
        try
        {
            PatyArchivoCreacionTools.TiempoLote = TimeSpan.Zero;
            Assert.Contains("1 PQRSD radicadas. Dile al usuario cuantos quedaron y que filas no. Faltaron 2 filas", (await Largo()).Mensaje);
        }
        finally { PatyArchivoCreacionTools.TiempoLote = antesTiempo; }
        Assert.Contains("2 PQRSD radicadas. 1 fila(s)", (await Largo()).Mensaje);
        Assert.Equal(4, await Db(d => d.PqrsdExpedientes.CountAsync()));

        // ----- Mantenimientos: una vez y los que se repiten -----
        await Db(async d =>
        {
            d.EquiposActivos.Add(new EquipoActivo { TenantId = tenant.Id, Nombre = "Bomba", Ubicacion = "S\u00f3tano" });
            d.ZonasComunes.Add(new ZonaComun { TenantId = tenant.Id, Nombre = "Piscina" });
            return await d.SaveChangesAsync();
        });
        var hoy = AsistenteConsultaTools.HoyColombia();
        var (dia, ayer) = (hoy.AddDays(20), hoy.AddDays(-1).ToString("dd/MM/yyyy"));
        var diaTxt = dia.ToString("dd/MM/yyyy");
        var aMan = await Archivo(new[] { "Equipo", "Trabajo", "Fecha", "Cada cuanto", "Prioridad", "Responsable" }, F("bomba", "Revision general", diaTxt, "Una vez", "Alta", "Lina Lotes"), F("Piscina", "Cambio de filtros", diaTxt, "Cada 3 meses", "Media", "Lina Lotes"),
            F("bomba", "Revision general", diaTxt, null, null, null), F("Helipuerto", "Pintar", diaTxt, null, null, null), F("Piscina", "Limpieza", ayer, null, null, null), F("Piscina", "Limpieza", diaTxt, "a veces", null, null), F("Piscina", "Limpieza", "31/02/2027", null, null, null));
        Task<ResultadoCreacionMcp> Man(Claim quien, bool dryRun) => En(tenant.Id, quien, (p, h) => PatyArchivoCreacionTools.CrearMantenimientos(G<IMantenimientoService>(p), G<IProgramacionTareasService>(p), G<PropiaDbContext>(p), G<ITenantContext>(p),
            G<IRolesService>(p), h, aMan, "Equipo", "Trabajo", "Fecha", ct, columnaFrecuencia: "Cada cuanto", columnaPrioridad: "Prioridad", columnaResponsable: "Responsable", dryRun: dryRun));
        Assert.Contains("no tiene permiso", (await Man(vigilante, false)).Mensaje);
        prop = await Man(admin, true);
        Assert.Contains("2 mantenimientos. 5 fila(s)", prop.Mensaje);
        Assert.Contains("1 son de una sola vez y 1 se repiten", prop.Mensaje);
        det = Detalle(prop);
        foreach (var motivo in new[] { "ya esta programado o se repite", "No encontre un equipo", "ya paso", "no entendi la frecuencia 'a veces'", "'31/02/2027' no es valida" }) Assert.Contains(motivo, det);
        Assert.Equal((0, 0), (await Db(d => d.MantenimientoIntervenciones.CountAsync()), await Db(d => d.ProgramacionTareas.CountAsync())));
        Assert.Contains("2 mantenimientos programados", (await Man(admin, false)).Mensaje);
        var inter = await Db(d => d.MantenimientoIntervenciones.AsNoTracking().SingleAsync());
        Assert.Equal((dia, PrioridadIntervencion.Alta, adm.Id), (inter.FechaProgramada!.Value, inter.Prioridad, inter.ResponsableInternoId!.Value));
        var prog = await Db(d => d.ProgramacionTareas.AsNoTracking().Include(x => x.Responsables).SingleAsync());
        Assert.Equal((PeriodicidadProgramacion.Trimestral, dia, "zona", "Piscina", PrioridadTarea.Normal), (prog.Periodicidad, prog.FechaProximaEjecucion, prog.ModuloOrigenCodigo, prog.OrigenReferencia, prog.Prioridad));
        Assert.Equal(adm.Id, Assert.Single(prog.Responsables).PersonaId);
        Assert.Contains("Ninguna fila sirve", (await Man(admin, false)).Mensaje);

        // Limpieza (contenedor de pruebas).
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using (var ctx = new PropiaDbContext(opts, new TenantContext()))
        {
            await ctx.Database.ExecuteSqlAsync($"ALTER TABLE mantenimiento_bitacora DISABLE TRIGGER ALL");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM mantenimiento_bitacora WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"ALTER TABLE mantenimiento_bitacora ENABLE TRIGGER ALL");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM mantenimiento_intervenciones WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM programacion_tareas WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM paty_conversaciones WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM equipos_activos WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM zonas_comunes WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM directorio_vinculos WHERE tenant_id = {tenant.Id} OR tenant_id = {otro.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM empresas WHERE nit = ANY({Enumerable.Range(1, 5).Select(Nit).ToArray()})");
        }
        await CleanAsync(otro.Id, Array.Empty<Guid>());
        await CleanAsync(tenant.Id, new[] { adm.Id, vig.Id, ana.Id });
    }

    /// <summary>Una clase de tools sin registrar compila y pasa sus pruebas, pero el modelo nunca la recibe.</summary>
    [Fact]
    public void Toda_tool_del_codigo_esta_registrada_en_el_servidor_MCP()
    {
        var codigo = typeof(PatyArchivoCreacionTools).Assembly.GetTypes().Where(t => t != typeof(PlataformaBienvenidaTools)).SelectMany(t => t.GetMethods())   // esa solo vive en el Web
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name).OfType<string>().Order().ToArray();
        Assert.Equal(codigo, _factory.Services.GetServices<McpServerTool>().Select(t => t.ProtocolTool.Name).Order().ToArray());
    }

    [Theory]
    [InlineData(null, PeriodicidadProgramacion.Unica)]
    [InlineData("Cada a\u00f1o", PeriodicidadProgramacion.Anual)]
    [InlineData("CADA 6 MESES", PeriodicidadProgramacion.Semestral)]
    [InlineData("Quincenal", PeriodicidadProgramacion.Quincenal)]
    [InlineData("de vez en cuando", null)]
    public void Paty_entiende_la_frecuencia_de_un_mantenimiento(string? texto, PeriodicidadProgramacion? espera) => Assert.Equal(espera, PatyArchivoCreacionTools.Frecuencia(texto));
}
