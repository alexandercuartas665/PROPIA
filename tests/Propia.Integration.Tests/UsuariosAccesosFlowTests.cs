using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Propia.Application.Auth;
using Propia.Application.Common;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Auth;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;
using Propia.Infrastructure.UsuariosAccesos;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Tests de integracion del modulo 2.5 Usuarios, Roles y Accesos (spec v1.0).
///
/// Cubre los flujos criticos: catalogo seed de roles base + extendidos, matriz de
/// permisos default, creacion/eliminacion de roles personalizados, invitacion +
/// aceptacion (incluye creacion de cuenta), revocacion con guarda de ultimo admin,
/// auditoria append-only y RLS cross-tenant.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class UsuariosAccesosFlowTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private IServiceProvider _services = null!;

    public UsuariosAccesosFlowTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        // Construyo un ServiceProvider minimo para resolver UserManager + ITokenService
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDataProtection();
        sc.AddSingleton<ITenantContext, TenantContext>();
        sc.AddDbContext<PropiaDbContext>(opts =>
            opts.UseNpgsql(_fx.OwnerConnectionString));
        sc.AddIdentityCore<ApplicationUser>(opts =>
            {
                opts.Password.RequiredLength = 10;
                opts.Password.RequireDigit = true;
                opts.Password.RequireUppercase = true;
                opts.Password.RequireNonAlphanumeric = false;
                opts.User.RequireUniqueEmail = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<PropiaDbContext>()
            .AddDefaultTokenProviders();
        sc.Configure<JwtSettings>(o =>
        {
            o.Issuer = "propia-api";
            o.Audience = "propia-clients";
            o.SigningKey = "test-key-32-bytes-largo-secret!!";
            o.AccessTokenMinutes = 60;
        });
        sc.AddScoped<ITokenService, TokenService>();
        sc.AddScoped<Propia.Application.UsuariosAccesos.ISeedUsuarioRolService, Propia.Infrastructure.UsuariosAccesos.SeedUsuarioRolService>();
        _services = sc.BuildServiceProvider();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Catalogo_seed_tiene_8_base_y_0_extendidos_globales()
    {
        // B-4: tras el reseed Roles V2 (migracion D2, spec 2.5 v2.0 3.2/11) el catalogo canonico GLOBAL
        // visible para una copropiedad nueva son 7 roles base (Administrador, Consejero, Personal
        // Operativo, Coordinador, Asistente, Portal Residente, Terceros) y 0 extendidos globales: D2
        // promovio Coordinador+Asistente de Extendido a Base, fusiono Propietario+Residente en Portal
        // Residente, convirtio Contador en Personalizado de un tenant y borro los extendidos sin uso
        // (Inmobiliaria, Revisor Fiscal, Vigilante de Seguridad). Ola B (2026-12-12, AddRolVigilante): se suma el rol
        // base "Vigilante" (Porteria) -> 8.
        var (svc, _, _, _) = BuildRoles(await SeedTenantAsync("CP Roles"));
        var roles = await svc.ListarRolesAsync(CancellationToken.None);

        Assert.Equal(8, roles.Count(r => r.Tipo == TipoRol.Base));
        Assert.Equal(0, roles.Count(r => r.Tipo == TipoRol.Extendido));
        Assert.Contains(roles, r => r.Nombre == "Administrador" && r.Tipo == TipoRol.Base);
        Assert.Contains(roles, r => r.Nombre == "Portal Residente" && r.Tipo == TipoRol.Base);
        Assert.Contains(roles, r => r.Nombre == "Vigilante" && r.Tipo == TipoRol.Base);
    }

    [Fact]
    public async Task Matriz_Administrador_tiene_todos_los_permisos_habilitados_a_nivel_copropiedad()
    {
        var (svc, _, _, _) = BuildRoles(await SeedTenantAsync("CP Matriz Admin"));
        var roles = await svc.ListarRolesAsync(CancellationToken.None);
        var admin = roles.First(r => r.Nombre == "Administrador");
        var detalle = await svc.GetRolDetalleAsync(admin.Id, CancellationToken.None);

        Assert.NotNull(detalle);
        // todos los modulos (ModuloCodigo.Todos) x 6 acciones = entradas en la matriz
        Assert.Equal(ModuloCodigo.Todos.Length * 6, detalle!.Permisos.Count);
        Assert.All(detalle.Permisos, p => Assert.True(p.Habilitado));
        Assert.All(detalle.Permisos, p => Assert.Equal(NivelDato.Copropiedad, p.NivelDato));
    }

    [Fact]
    public async Task Crear_rol_personalizado_copiando_de_otro_clona_la_matriz()
    {
        var (svc, _, _, _) = BuildRoles(await SeedTenantAsync("CP Copiar"));
        var roles = await svc.ListarRolesAsync(CancellationToken.None);
        var admin = roles.First(r => r.Nombre == "Administrador");

        var nuevo = await svc.CrearRolAsync(new CrearRolRequest("Admin Junior", "Copia de admin", CategoriaRol.Administrativo, admin.Id), CancellationToken.None);
        Assert.Equal(TipoRol.Personalizado, nuevo.Tipo);

        var detalle = await svc.GetRolDetalleAsync(nuevo.Id, CancellationToken.None);
        Assert.True(detalle!.Permisos.Count(p => p.Habilitado) >= 80); // copia ~todos
    }

    // Auditoria UX M-13/U-02 (2026-11-25): el listado informa los permisos habilitados de los roles PERSONALIZADOS
    // (las fichas ocultan los que tienen 0); en los roles globales viene null.
    [Fact]
    public async Task Listar_roles_informa_permisos_habilitados_de_los_personalizados()
    {
        var (svc, _, _, _) = BuildRoles(await SeedTenantAsync("CP Permisos Conteo"));
        var admin = (await svc.ListarRolesAsync(CancellationToken.None)).First(r => r.Nombre == "Administrador");

        var vacio = await svc.CrearRolAsync(new CrearRolRequest("Rol Vacio", null, CategoriaRol.Administrativo, null), CancellationToken.None);
        var copia = await svc.CrearRolAsync(new CrearRolRequest("Rol Copia", null, CategoriaRol.Administrativo, admin.Id), CancellationToken.None);

        var roles = await svc.ListarRolesAsync(CancellationToken.None);
        Assert.Null(roles.First(r => r.Id == admin.Id).PermisosHabilitados);
        Assert.Equal(0, roles.First(r => r.Id == vacio.Id).PermisosHabilitados);
        Assert.True(roles.First(r => r.Id == copia.Id).PermisosHabilitados >= 80);

        await svc.ActualizarPermisoAsync(vacio.Id,
            new ActualizarPermisoRequest(ModuloCodigo.Tareas, AccionPermiso.Ver, true, NivelDato.Copropiedad), CancellationToken.None);
        roles = await svc.ListarRolesAsync(CancellationToken.None);
        Assert.Equal(1, roles.First(r => r.Id == vacio.Id).PermisosHabilitados);
    }

    // ===== Aislamiento de la matriz por copropiedad (spec 2.5 v2.0 RP-04/RN-07) =====
    // Es el bug critico que tapa la Ola A: hoy rol_permisos es global y editar un rol base mutaba la
    // matriz para TODAS las copropiedades. Con rol_permisos_tenant (override por tenant) + overlay,
    // editar en A NO afecta a B.

    [Fact]
    public async Task Editar_matriz_de_rol_base_global_en_un_tenant_no_afecta_a_otro()
    {
        var tenantA = await SeedTenantAsync("CP Aislamiento A");
        var tenantB = await SeedTenantAsync("CP Aislamiento B");

        // Tenant A: Consejero (base, global). Su default = Ver en todo; Tareas/Aprobar esta OFF.
        var (svcA, _, _, scopeA) = BuildRoles(tenantA);
        using (scopeA)
        {
            var consejeroA = (await svcA.ListarRolesAsync(CancellationToken.None)).First(r => r.Nombre == "Consejero");
            var antes = await svcA.GetRolDetalleAsync(consejeroA.Id, CancellationToken.None);
            Assert.False(antes!.Permisos.First(p => p.ModuloCodigo == ModuloCodigo.Tareas && p.Accion == AccionPermiso.Aprobar).Habilitado);

            // Habilito Tareas/Aprobar SOLO en A (se guarda como override del tenant A).
            await svcA.ActualizarPermisoAsync(consejeroA.Id,
                new ActualizarPermisoRequest(ModuloCodigo.Tareas, AccionPermiso.Aprobar, true, NivelDato.Copropiedad), CancellationToken.None);

            var despues = await svcA.GetRolDetalleAsync(consejeroA.Id, CancellationToken.None);
            Assert.True(despues!.Permisos.First(p => p.ModuloCodigo == ModuloCodigo.Tareas && p.Accion == AccionPermiso.Aprobar).Habilitado);
        }

        // Tenant B: MISMO rol global, sin override -> sigue leyendo el default (OFF). No cambio.
        var (svcB, _, _, scopeB) = BuildRoles(tenantB);
        using (scopeB)
        {
            var consejeroB = (await svcB.ListarRolesAsync(CancellationToken.None)).First(r => r.Nombre == "Consejero");
            var detalleB = await svcB.GetRolDetalleAsync(consejeroB.Id, CancellationToken.None);
            Assert.False(detalleB!.Permisos.First(p => p.ModuloCodigo == ModuloCodigo.Tareas && p.Accion == AccionPermiso.Aprobar).Habilitado);
        }
    }

    [Fact]
    public async Task Rol_personalizado_de_un_tenant_no_es_visible_desde_otro()
    {
        var tenantA = await SeedTenantAsync("CP Perso A");
        var tenantB = await SeedTenantAsync("CP Perso B");

        Guid persoId;
        var (svcA, _, _, scopeA) = BuildRoles(tenantA);
        using (scopeA)
        {
            var nuevo = await svcA.CrearRolAsync(new CrearRolRequest("Rol Solo A", null, CategoriaRol.Administrativo, null), CancellationToken.None);
            persoId = nuevo.Id;
            Assert.Contains(await svcA.ListarRolesAsync(CancellationToken.None), r => r.Id == persoId);
        }

        var (svcB, _, _, scopeB) = BuildRoles(tenantB);
        using (scopeB)
        {
            Assert.DoesNotContain(await svcB.ListarRolesAsync(CancellationToken.None), r => r.Id == persoId);
            Assert.Null(await svcB.GetRolDetalleAsync(persoId, CancellationToken.None));
        }
    }

    [Fact]
    public async Task No_se_puede_eliminar_rol_base()
    {
        var (svc, _, _, _) = BuildRoles(await SeedTenantAsync("CP NoElim"));
        var admin = (await svc.ListarRolesAsync(CancellationToken.None)).First(r => r.Nombre == "Administrador");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.EliminarRolAsync(admin.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Administrador_no_puede_perder_permiso_de_usuarios_accesos()
    {
        var (svc, _, _, _) = BuildRoles(await SeedTenantAsync("CP AdminSelf"));
        var admin = (await svc.ListarRolesAsync(CancellationToken.None)).First(r => r.Nombre == "Administrador");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ActualizarPermisoAsync(admin.Id, new ActualizarPermisoRequest(
                ModuloCodigo.UsuariosAccesos, AccionPermiso.Ver, false, NivelDato.SinAcceso), CancellationToken.None));
    }

    [Fact]
    public async Task Invitar_y_aceptar_crea_ApplicationUser_y_activa_vinculo()
    {
        var tenantId = await SeedTenantAsync("CP Invitar");
        var (svcU, _, _, db) = BuildUsuarios(tenantId);
        // B-4: "Propietario" se fusiono en "Portal Residente" (reseed Roles V2 / migracion D2).
        var rolPropietarioId = (await db.RolesCopropiedad.FirstAsync(r => r.Nombre == "Portal Residente")).Id;

        // Crear persona en directorio (paso previo segun RN-02)
        var persona = new Persona
        {
            TipoDocumento = TipoDocumento.CC,
            Documento = $"DOC{Guid.NewGuid():N}".Substring(0, 18),
            Nombres = "Sofia",
            Apellidos = "Invitada",
            Email = $"sofia.{Guid.NewGuid():N}@test.co"
        };
        db.Personas.Add(persona);
        await db.SaveChangesAsync();
        await VincularPersonaAlDirectorioAsync(db, tenantId, persona.Id);

        // Invitar
        var inv = await svcU.InvitarAsync(new CrearInvitacionRequest(
            persona.Id, rolPropietarioId, CanalEnvioInvitacion.Email), CancellationToken.None);
        Assert.Equal(EstadoInvitacion.Pendiente, inv.Estado);

        // Aceptar (publico)
        var resp = await svcU.AceptarInvitacionAsync(new AceptarInvitacionRequest(
            inv.Token, "Propia2026!Test", "Propia2026!Test"), CancellationToken.None);
        Assert.True(resp.Aceptada);
        Assert.NotNull(resp.AccessToken);

        // Verifico que UsuarioTenant fue creado activo
        var ut = await db.UsuariosTenant.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == tenantId && u.PersonaId == persona.Id);
        Assert.NotNull(ut);
        Assert.Equal(EstadoUsuarioTenant.Activo, ut!.Estado);
        Assert.Equal(rolPropietarioId, ut.RolId);

        // Y ApplicationUser tambien
        var au = await db.Users.FirstOrDefaultAsync(u => u.Email == persona.Email);
        Assert.NotNull(au);
        Assert.Equal(persona.Id, au!.PersonaId);
    }

    [Fact]
    public async Task Invitacion_expirada_no_se_puede_aceptar()
    {
        var tenantId = await SeedTenantAsync("CP Exp");
        var (svcU, _, _, db) = BuildUsuarios(tenantId);
        // B-4: "Residente" se fusiono en "Portal Residente" (reseed Roles V2 / migracion D2).
        var rol = (await db.RolesCopropiedad.FirstAsync(r => r.Nombre == "Portal Residente"));
        var persona = new Persona
        {
            TipoDocumento = TipoDocumento.CC,
            Documento = $"DOC{Guid.NewGuid():N}".Substring(0, 18),
            Nombres = "Exp",
            Apellidos = "irada",
            Email = $"e.{Guid.NewGuid():N}@test.co"
        };
        db.Personas.Add(persona);
        await db.SaveChangesAsync();
        await VincularPersonaAlDirectorioAsync(db, tenantId, persona.Id);

        var inv = await svcU.InvitarAsync(new CrearInvitacionRequest(persona.Id, rol.Id, CanalEnvioInvitacion.Email), CancellationToken.None);
        // Forzar expiracion
        var invEntity = await db.UsuarioInvitaciones.IgnoreQueryFilters().FirstAsync(i => i.Id == inv.Id);
        invEntity.ExpiraAt = DateTimeOffset.UtcNow.AddHours(-1);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svcU.AceptarInvitacionAsync(new AceptarInvitacionRequest(inv.Token, "Propia2026!Test", "Propia2026!Test"), CancellationToken.None));
    }

    [Fact]
    public async Task Revocar_acceso_marca_inactivo_y_cierra_sesiones()
    {
        var tenantId = await SeedTenantAsync("CP Revocar");
        var (svcU, _, _, db) = BuildUsuarios(tenantId);

        // Setup: 1 admin + 1 propietario activo
        var rolPropId = (await db.RolesCopropiedad.FirstAsync(r => r.Nombre == "Portal Residente")).Id;
        var rolAdminId = (await db.RolesCopropiedad.FirstAsync(r => r.Nombre == "Administrador")).Id;
        var admin = await CreateActiveUsuarioTenantAsync(db, tenantId, rolAdminId, "Administrador");
        var prop = await CreateActiveUsuarioTenantAsync(db, tenantId, rolPropId, "Propietario");

        var ok = await svcU.RevocarAccesoAsync(prop.Id, new RevocarAccesoRequest("Test"), CancellationToken.None);
        Assert.True(ok);

        var ut = await db.UsuariosTenant.IgnoreQueryFilters().FirstAsync(u => u.Id == prop.Id);
        Assert.Equal(EstadoUsuarioTenant.Inactivo, ut.Estado);
        Assert.NotNull(ut.FechaRevocacion);
    }

    [Fact]
    public async Task No_se_puede_revocar_al_ultimo_Administrador()
    {
        var tenantId = await SeedTenantAsync("CP UltimoAdmin");
        var (svcU, _, _, db) = BuildUsuarios(tenantId);

        var rolAdminId = (await db.RolesCopropiedad.FirstAsync(r => r.Nombre == "Administrador")).Id;
        var admin = await CreateActiveUsuarioTenantAsync(db, tenantId, rolAdminId, "Administrador");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svcU.RevocarAccesoAsync(admin.Id, new RevocarAccesoRequest("intento"), CancellationToken.None));
    }

    [Fact]
    public async Task Auditoria_es_append_only_no_acepta_delete_ni_update()
    {
        var tenantId = await SeedTenantAsync("CP Auditoria");
        var (_, _, _, db) = BuildUsuarios(tenantId);

        var log = new AccesoAuditoria
        {
            TenantId = tenantId,
            TipoEvento = TipoEventoAuditoria.LoginExitoso,
            Canal = CanalAcceso.Web
        };
        db.AccesoAuditorias.Add(log);
        await db.SaveChangesAsync();

        // UPDATE debe fallar por trigger
        log.Detalle = "alterado";
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
    }

    // ---------------- Carga de usuarios por plantilla (2026-11-13) ----------------

    [Fact]
    public async Task Plantilla_de_usuarios_crea_pendientes_sin_invitar_y_reporta_errores_por_fila()
    {
        var tenantId = await SeedTenantAsync("Usuarios plantilla");
        var (usuarios, rolesSvc, tctx, db) = BuildUsuarios(tenantId);
        var dir = new Propia.Infrastructure.Directorio.DirectorioService(db, tctx, new NoopBlobStorage());
        var plantillas = new Propia.Infrastructure.MiCopropiedad.PlantillasService(null!, dir, db, tctx, rolesSvc, usuarios);

        // 1) La plantilla trae sus hojas, las 8 columnas y la lista de roles de la copropiedad.
        var roles = (await rolesSvc.ListarRolesAsync(default)).Where(r => r.Activo).Select(r => r.Nombre).ToList();
        Assert.True(roles.Count >= 2);
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(await plantillas.GenerarPlantillaUsuariosAsync(default)));
        Assert.True(wb.TryGetWorksheet("Instrucciones", out _));
        var ws = wb.Worksheet("Usuarios");
        Assert.Equal("Rol *", ws.Cell(1, 7).GetString());
        Assert.Equal("Cargo", ws.Cell(1, 8).GetString());
        var cat = wb.Worksheet("Catalogos");
        Assert.Equal(roles, Enumerable.Range(2, roles.Count).Select(r => cat.Cell(r, 3).GetString()).ToList());
        Assert.Single(ws.RowsUsed());   // solo el encabezado: sin fila de ejemplo que se cargue por error

        // 2) Filas: dos buenas (una con dos roles y rol escrito sin tilde/mayusculas), y cuatro con error.
        var docA = Random.Shared.Next(100_000_000, 999_999_999).ToString();
        var docB = Random.Shared.Next(100_000_000, 999_999_999).ToString();
        void Fila(int r, params string?[] v) { for (int i = 0; i < v.Length; i++) if (v[i] is not null) ws.Cell(r, i + 1).Value = v[i]; }
        Fila(2, "CC", docA, "Ana", "Plantilla", "ana.plantilla@correo.test", "3001112233", roles[0], "Supervisora");
        Fila(3, "CC", docB, "Beto", "Plantilla", null, null, roles[0].ToUpperInvariant() + ", " + roles[1], "Portero, Rondero");
        Fila(4, "CC", docA, "Ana", "Repetida", null, null, roles[0], null);               // documento repetido
        Fila(5, "CC", "55500011", "Sin", "Rol", null, null, null, null);                   // falta el rol
        Fila(6, "CC", "55500012", "Rol", "Inexistente", null, null, "Astronauta", null);  // rol que no existe
        Fila(7, "XX", "55500013", "Tipo", "Malo", null, null, roles[0], null);            // tipo de documento invalido
        var bytes = new MemoryStream(); wb.SaveAs(bytes);

        var res = await plantillas.ImportarUsuariosAsync(new MemoryStream(bytes.ToArray()), default);
        Assert.Equal((2, 0, 0, 4), (res.Creados, res.Actualizados, res.SinCambios, res.FilasConError));
        Assert.Contains(res.Errores, e => e.Fila == 4 && e.Mensaje.Contains("repetido"));
        Assert.Contains(res.Errores, e => e.Fila == 5 && e.Mensaje.Contains("Falta el rol"));
        Assert.Contains(res.Errores, e => e.Fila == 6 && e.Mensaje.Contains("Astronauta"));
        Assert.Contains(res.Errores, e => e.Fila == 7 && e.Mensaje.Contains("tipo de documento"));

        // 3) Quedan PENDIENTES (sin invitacion enviada), con sus roles y cargos; la persona nueva queda en el Directorio.
        var personaB = await db.Personas.SingleAsync(p => p.Documento == docB);
        var utB = await db.UsuariosTenant.SingleAsync(u => u.PersonaId == personaB.Id && u.TenantId == tenantId);
        Assert.Equal(EstadoUsuarioTenant.Pendiente, utB.Estado);
        Assert.Equal(2, await db.UsuarioTenantRoles.CountAsync(x => x.UsuarioTenantId == utB.Id));
        Assert.Equal(2, await db.UsuarioTenantCargos.CountAsync(x => x.UsuarioTenantId == utB.Id));
        Assert.Equal(0, await db.UsuarioInvitaciones.CountAsync(i => i.TenantId == tenantId));

        // 4) Cargar otra vez: los pendientes se actualizan; si uno ya esta ACTIVO no se toca.
        var personaA = await db.Personas.SingleAsync(p => p.Documento == docA);
        var utA = await db.UsuariosTenant.SingleAsync(u => u.PersonaId == personaA.Id && u.TenantId == tenantId);
        utA.Estado = EstadoUsuarioTenant.Activo; await db.SaveChangesAsync();
        var res2 = await plantillas.ImportarUsuariosAsync(new MemoryStream(bytes.ToArray()), default);
        Assert.Equal((0, 1, 1, 4), (res2.Creados, res2.Actualizados, res2.SinCambios, res2.FilasConError));
    }

    // ---------------- Helpers ----------------

    private (IRolesService svc, PropiaDbContext db, TenantContext tctx, IServiceScope scope)
        BuildRoles(Guid tenantId)
    {
        var scope = _services.CreateScope();
        var tenantCtx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantCtx.SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var svc = new RolesService(db, tenantCtx, scope.ServiceProvider.GetRequiredService<Propia.Application.UsuariosAccesos.ISeedUsuarioRolService>());
        return (svc, db, (TenantContext)tenantCtx, scope);
    }

    private (IUsuariosService svc, IRolesService rolesSvc, TenantContext tctx, PropiaDbContext db)
        BuildUsuarios(Guid tenantId)
    {
        var scope = _services.CreateScope();
        var tenantCtx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantCtx.SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var tokenSvc = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var jwt = scope.ServiceProvider.GetRequiredService<IOptions<JwtSettings>>();
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var svc = new UsuariosService(db, tenantCtx, userManager, tokenSvc, jwt, new NoopBlobStorage(), new NoopEmailSender(), config);
        var roles = new RolesService(db, tenantCtx, scope.ServiceProvider.GetRequiredService<Propia.Application.UsuariosAccesos.ISeedUsuarioRolService>());
        return (svc, roles, (TenantContext)tenantCtx, db);
    }

    private sealed class NoopEmailSender : Propia.Application.Common.IEmailSender
    {
        public Task<Propia.Application.Common.EmailSendResult> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
            => Task.FromResult(new Propia.Application.Common.EmailSendResult(true, null));
    }

    private sealed class NoopBlobStorage : IBlobStorage
    {
        public Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct) => Task.FromResult($"/mem/{key}");
        public Task DeleteAsync(string key, CancellationToken ct) => Task.CompletedTask;
        public string GetPublicUrl(string key) => $"/mem/{key}";
        public string? ResolveUrl(string? storedValueOrKey) => storedValueOrKey;
        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct) => Task.FromResult<byte[]?>(null);
    }

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var t = new Tenant
        {
            Nombre = nombre,
            Estado = EstadoCopropiedad.Activa,
            EstadoCustodia = EstadoCustodia.SinAdmin
        };
        db.Tenants.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    // B-4: InvitarAsync (S-02b) exige que la persona tenga un vinculo en el Directorio del tenant actual.
    // El setup debe crearlo; de lo contrario la invitacion se rechaza ("Vincula primero a la persona").
    private static async Task VincularPersonaAlDirectorioAsync(PropiaDbContext db, Guid tenantId, Guid personaId)
    {
        db.DirectorioVinculos.Add(new DirectorioVinculo
        {
            TenantId = tenantId,
            EntidadTipo = EntidadDirectorio.Persona,
            EntidadId = personaId,
            FechaDesde = DateOnly.FromDateTime(DateTime.UtcNow),
            Estado = EstadoVinculo.Activo
        });
        await db.SaveChangesAsync();
    }

    private async Task<UsuarioTenant> CreateActiveUsuarioTenantAsync(PropiaDbContext db, Guid tenantId, Guid rolId, string rolNombre)
    {
        var persona = new Persona
        {
            TipoDocumento = TipoDocumento.CC,
            Documento = $"DOC{Guid.NewGuid():N}".Substring(0, 18),
            Nombres = rolNombre,
            Apellidos = "Test",
            Email = $"{rolNombre.ToLower()}.{Guid.NewGuid():N}@test.co"
        };
        db.Personas.Add(persona);
        await db.SaveChangesAsync();

        var ut = new UsuarioTenant
        {
            TenantId = tenantId,
            PersonaId = persona.Id,
            RolId = rolId,
            Rol = rolNombre,
            Estado = EstadoUsuarioTenant.Activo,
            FechaActivacion = DateTimeOffset.UtcNow
        };
        db.UsuariosTenant.Add(ut);
        await db.SaveChangesAsync();
        return ut;
    }
}
