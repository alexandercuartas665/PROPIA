using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Documentos;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modulo 2.15 Documentos - vista Folders (v2). Cubre:
///  - Siembra base + tarjetas con totales recursivos.
///  - Arbol de profundidad arbitraria: crear, renombrar, mover (sin ciclos), eliminar solo vacio.
///  - Documentos: cargar, versionar (historial intacto), archivar/restaurar (nunca borrar), duplicar.
///  - Metadatos: herencia por cadena de folders, obligatorios que bloquean, validacion por tipo.
///  - ZIP recursivo que respeta la jerarquia.
///  - Aislamiento por tenant (RLS + HasQueryFilter) con el rol propia_app.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class FoldersFlowTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private IServiceProvider _services = null!;
    private readonly Guid _userId = Guid.NewGuid();

    public FoldersFlowTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        // Scoped (no singleton): el test de aislamiento abre dos scopes con tenants distintos a la vez.
        sc.AddScoped<ITenantContext, TenantContext>();
        var http = new DefaultHttpContext();
        http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("user_id", _userId.ToString()) }, "test"));
        sc.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        sc.AddSingleton<IBlobStorage, InMemoryBlobStorage>();
        sc.AddScoped<TenantConnectionInterceptor>();
        sc.AddDbContext<PropiaDbContext>((sp, opts) =>
            opts.UseNpgsql(_fx.AppConnectionString)
                .AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>()));
        _services = sc.BuildServiceProvider();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // =======================================================================

    [Fact]
    public async Task Siembra_base_y_tarjetas_cuentan_recursivo()
    {
        var t = await SeedTenantAsync("[FOLDER] seed");
        var (svc, _, scope) = Build(t);
        using var _ = scope;

        // Nace con el modelo de directorio por defecto ("General"): 9 raices (7 ligadas a modulo + Financieros y Legal),
        // 7 subcarpetas generales (las de plantilla por registro no se crean como carpetas).
        var arbol = await svc.ArbolAsync(CancellationToken.None);
        Assert.Equal(9, arbol.Count);
        Assert.Equal(7, arbol.Sum(r => r.Hijos.Count));
        Assert.Equal(7, arbol.Count(r => r.Sistema != null));
        Assert.Equal(new[] { 2, 3, 3, 2, 2, 2, 2, 3, 3 }, arbol.Select(r => r.Campos.Count)); // metadatos por raiz

        var tarjetas = await svc.TarjetasAsync(CancellationToken.None);
        Assert.Equal(9, tarjetas.Count);
        var fin = tarjetas.Single(x => x.Nombre == "Financieros");
        Assert.Equal(2, fin.Subfolders);
        Assert.Equal(7, fin.Total);                 // 4 + 3 casillas
        Assert.Equal(0, fin.Cargados);
        Assert.Equal(4, fin.PendientesObligatorios); // 2 obligatorias por subfolder

        await CleanTenantAsync(t);
    }

    [Fact]
    public async Task Arbol_profundidad_arbitraria_crear_renombrar_mover_eliminar()
    {
        var t = await SeedTenantAsync("[FOLDER] arbol");
        var (svc, db, scope) = Build(t);
        using var _ = scope;

        var raiz = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Raíz"), CancellationToken.None);
        var n1 = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Nivel 1", raiz.Id), CancellationToken.None);
        var n2 = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Nivel 2", n1.Id), CancellationToken.None);
        var n3 = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Nivel 3", n2.Id), CancellationToken.None);
        Assert.Null(raiz.Codigo);
        Assert.NotNull(n1.Codigo); // FRA-001 (prefijo del folder raiz)

        var det3 = await svc.GetFolderAsync(n3.Id, CancellationToken.None);
        Assert.NotNull(det3);
        Assert.Equal(4, det3!.Ruta.Count);
        Assert.Equal(new[] { raiz.Id, n1.Id, n2.Id, n3.Id }, det3.Ruta.Select(r => r.Id).ToArray());

        // Renombrar (merge: solo nombre)
        Assert.True(await svc.ActualizarFolderAsync(n3.Id, new ActualizarFolderRequest(Nombre: "[F] Nivel 3 renombrado"), CancellationToken.None));
        Assert.Equal("[F] Nivel 3 renombrado", (await svc.GetFolderAsync(n3.Id, CancellationToken.None))!.Nombre);

        // Mover n3 directo bajo la raiz
        Assert.True(await svc.ActualizarFolderAsync(n3.Id, new ActualizarFolderRequest(ParentId: raiz.Id), CancellationToken.None));
        Assert.Equal(2, (await svc.GetFolderAsync(n3.Id, CancellationToken.None))!.Ruta.Count);

        // Ciclo prohibido: mover la raiz dentro de su nieto
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ActualizarFolderAsync(raiz.Id, new ActualizarFolderRequest(ParentId: n2.Id), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ActualizarFolderAsync(n1.Id, new ActualizarFolderRequest(ParentId: n1.Id), CancellationToken.None));

        // Eliminar: con archivo dentro -> rechaza; vacio -> borra en cascada (hojas primero)
        await svc.CargarDocumentoAsync(n2.Id, Archivo("acta.pdf", "contenido"), CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EliminarFolderAsync(n1.Id, CancellationToken.None));
        await svc.CrearDocumentoAsync(n3.Id, new CrearDocumentoRequest("[F] casilla vacía"), CancellationToken.None);
        Assert.True(await svc.EliminarFolderAsync(n3.Id, CancellationToken.None));
        Assert.Null(await svc.GetFolderAsync(n3.Id, CancellationToken.None));
        Assert.False(await db.FolderDocumentos.AnyAsync(d => d.FolderId == n3.Id));

        await CleanTenantAsync(t);
    }

    [Fact]
    public async Task Documento_cargar_versionar_archivar_restaurar_duplicar()
    {
        var t = await SeedTenantAsync("[FOLDER] docs");
        var (svc, db, scope) = Build(t);
        using var _ = scope;

        var f = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Docs"), CancellationToken.None);
        var doc = await svc.CargarDocumentoAsync(f.Id, Archivo("balance.pdf", "v1"), CancellationToken.None);
        Assert.True(doc.Cargado);
        Assert.Equal("balance", doc.Nombre);
        Assert.Equal(1, doc.NumeroVersiones);

        // Reemplazar = version nueva; la v1 sigue descargable con su contenido
        var doc2 = await svc.CargarVersionAsync(doc.Id, new CargarVersionRequest("balance-v2.pdf", "application/pdf", 2, B64("v2"), NotasCambio: "Corrección"), CancellationToken.None);
        Assert.Equal(2, doc2!.NumeroVersiones);
        var versiones = await svc.ListarVersionesAsync(doc.Id, CancellationToken.None);
        Assert.Equal(new[] { 2, 1 }, versiones.Select(v => v.Numero).ToArray());
        Assert.Equal(_userId, versiones[0].SubidoPorUsuarioId);
        var v1 = await svc.DescargarVersionAsync(doc.Id, versiones[1].Id, CancellationToken.None);
        Assert.Equal("v1", Encoding.UTF8.GetString(Convert.FromBase64String(v1!.ContenidoBase64)));
        var actual = await svc.DescargarDocumentoAsync(doc.Id, CancellationToken.None);
        Assert.Equal("v2", Encoding.UTF8.GetString(Convert.FromBase64String(actual!.ContenidoBase64)));
        Assert.Equal("balance-v2.pdf", actual.NombreArchivo);

        // Con archivo NO se elimina: se archiva y se restaura
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EliminarDocumentoAsync(doc.Id, CancellationToken.None));
        Assert.True(await svc.ArchivarDocumentoAsync(doc.Id, CancellationToken.None));
        var det = await svc.GetFolderAsync(f.Id, CancellationToken.None);
        Assert.Empty(det!.Documentos);
        Assert.Single(det.Archivados);
        Assert.Equal(2, (await svc.ListarVersionesAsync(doc.Id, CancellationToken.None)).Count); // historial intacto
        Assert.True(await svc.RestaurarDocumentoAsync(doc.Id, CancellationToken.None));
        det = await svc.GetFolderAsync(f.Id, CancellationToken.None);
        Assert.Single(det!.Documentos);
        Assert.Empty(det.Archivados);

        // Duplicar: copia con metadatos propios + valores, archivo actual como v1
        var campo = await svc.CrearCampoAsync(new CrearFolderCampoRequest(null, doc.Id, "[F] Folios", TipoCampoTablero.Numero), CancellationToken.None);
        await svc.GuardarValoresAsync(doc.Id, new GuardarValoresRequest(new[] { new CampoValorRequest(campo.Id, "12") }), CancellationToken.None);
        var copia = await svc.DuplicarDocumentoAsync(doc.Id, CancellationToken.None);
        Assert.NotNull(copia);
        Assert.Equal("balance (copia)", copia!.Nombre);
        Assert.Equal(1, copia.NumeroVersiones);
        Assert.Single(copia.CamposPropios);
        Assert.NotEqual(campo.Id, copia.CamposPropios[0].Id);
        Assert.Equal("12", copia.Valores.Single().Valor);
        var copiaBytes = await svc.DescargarDocumentoAsync(copia.Id, CancellationToken.None);
        Assert.Equal("v2", Encoding.UTF8.GetString(Convert.FromBase64String(copiaBytes!.ContenidoBase64)));

        // Casilla vacia si se puede eliminar; archivo no permitido se rechaza; >20MB se rechaza
        var casilla = await svc.CrearDocumentoAsync(f.Id, new CrearDocumentoRequest("[F] Casilla"), CancellationToken.None);
        Assert.True(await svc.EliminarDocumentoAsync(casilla.Id, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CargarDocumentoAsync(f.Id, Archivo("virus.exe", "x"), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CargarDocumentoAsync(f.Id, new CargarDocumentoRequest("grande.pdf", "application/pdf", 21L * 1024 * 1024, B64("x")), CancellationToken.None));

        Assert.Equal(3, await db.FolderDocumentoVersiones.CountAsync());
        await CleanTenantAsync(t);
    }

    [Fact]
    public async Task Metadatos_heredados_y_obligatorios_bloquean()
    {
        var t = await SeedTenantAsync("[FOLDER] meta");
        var (svc, _, scope) = Build(t);
        using var _ = scope;

        var raiz = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Contratos"), CancellationToken.None);
        var sub = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Aseo", raiz.Id), CancellationToken.None);
        var hoja = await svc.CrearFolderAsync(new CrearFolderRequest("[F] 2026", sub.Id), CancellationToken.None);

        var fecha = await svc.CrearCampoAsync(new CrearFolderCampoRequest(raiz.Id, null, "[F] Fecha de firma", TipoCampoTablero.Fecha, Obligatorio: true,
            Descripcion: "Fecha en que se firmó el contrato; la IA la busca junto a las firmas."), CancellationToken.None);
        var valor = await svc.CrearCampoAsync(new CrearFolderCampoRequest(sub.Id, null, "[F] Valor mensual", TipoCampoTablero.Moneda), CancellationToken.None);
        var estado = await svc.CrearCampoAsync(new CrearFolderCampoRequest(hoja.Id, null, "[F] Estado", TipoCampoTablero.Seleccion, Opciones: "Vigente\nVencido"), CancellationToken.None);

        // Sin el obligatorio heredado de la raiz -> bloquea y NO deja casilla huerfana en el folder.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CargarDocumentoAsync(hoja.Id, Archivo("contrato.pdf", "c"), CancellationToken.None));
        Assert.Contains("[F] Fecha de firma", ex.Message);
        Assert.Empty((await svc.GetFolderAsync(hoja.Id, CancellationToken.None))!.Documentos);

        // Con el obligatorio -> ok; el esquema efectivo trae los 3 con su origen
        var doc = await svc.CargarDocumentoAsync(hoja.Id, Archivo("contrato.pdf", "c") with
        {
            Valores = new[] { new CampoValorRequest(fecha.Id, "2026-03-15"), new CampoValorRequest(valor.Id, "1.500.000") }
        }, CancellationToken.None);
        Assert.True(doc.Cargado);
        var efectivos = await svc.CamposEfectivosAsync(doc.Id, CancellationToken.None);
        Assert.Equal(3, efectivos.Count);
        Assert.Equal("[F] Contratos", efectivos[0].HeredadoDe);
        Assert.Equal("[F] Aseo", efectivos[1].HeredadoDe);
        Assert.Equal("[F] 2026", efectivos[2].HeredadoDe);

        // Validacion por tipo: numero invalido y opcion fuera de la lista
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.GuardarValoresAsync(doc.Id, new GuardarValoresRequest(new[] { new CampoValorRequest(valor.Id, "mucho") }), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.GuardarValoresAsync(doc.Id, new GuardarValoresRequest(new[] { new CampoValorRequest(estado.Id, "Perdido") }), CancellationToken.None));
        Assert.True(await svc.GuardarValoresAsync(doc.Id, new GuardarValoresRequest(new[] { new CampoValorRequest(estado.Id, "Vigente") }), CancellationToken.None));

        // Merge: el valor previo de fecha se conserva; vaciar el obligatorio bloquea
        var d = await svc.GetDocumentoAsync(doc.Id, CancellationToken.None);
        Assert.Equal("2026-03-15", d!.Valores.Single(v => v.DefinicionId == fecha.Id).Valor);
        Assert.Equal("Vigente", d.Valores.Single(v => v.DefinicionId == estado.Id).Valor);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.GuardarValoresAsync(doc.Id, new GuardarValoresRequest(new[] { new CampoValorRequest(fecha.Id, "") }), CancellationToken.None));

        // Editar definicion (merge) y eliminar: el valor cae en cascada
        Assert.True(await svc.ActualizarCampoAsync(estado.Id, new ActualizarFolderCampoRequest(Descripcion: "Estado del contrato"), CancellationToken.None));
        Assert.True(await svc.EliminarCampoAsync(estado.Id, CancellationToken.None));
        d = await svc.GetDocumentoAsync(doc.Id, CancellationToken.None);
        Assert.DoesNotContain(d!.Valores, v => v.DefinicionId == estado.Id);

        // Un metadato debe tener dueno (folder XOR documento)
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearCampoAsync(new CrearFolderCampoRequest(raiz.Id, doc.Id, "[F] Ambos"), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearCampoAsync(new CrearFolderCampoRequest(null, null, "[F] Ninguno"), CancellationToken.None));

        await CleanTenantAsync(t);
    }

    [Fact]
    public async Task Zip_recursivo_respeta_jerarquia()
    {
        var t = await SeedTenantAsync("[FOLDER] zip");
        var (svc, _, scope) = Build(t);
        using var _ = scope;

        var raiz = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Asamblea 2026"), CancellationToken.None);
        var sub = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Anexos", raiz.Id), CancellationToken.None);
        var subsub = await svc.CrearFolderAsync(new CrearFolderRequest("[F] Poderes", sub.Id), CancellationToken.None);
        await svc.CargarDocumentoAsync(raiz.Id, Archivo("acta.pdf", "acta"), CancellationToken.None);
        await svc.CargarDocumentoAsync(sub.Id, Archivo("lista.xlsx", "lista"), CancellationToken.None);
        await svc.CargarDocumentoAsync(subsub.Id, Archivo("poder.pdf", "p1"), CancellationToken.None);
        await svc.CargarDocumentoAsync(subsub.Id, Archivo("poder.pdf", "p2"), CancellationToken.None); // nombre repetido
        var arch = await svc.CargarDocumentoAsync(raiz.Id, Archivo("viejo.pdf", "viejo"), CancellationToken.None);
        await svc.ArchivarDocumentoAsync(arch.Id, CancellationToken.None);
        await svc.CrearDocumentoAsync(raiz.Id, new CrearDocumentoRequest("[F] sin archivo"), CancellationToken.None);

        var zip = await svc.DescargarZipAsync(raiz.Id, CancellationToken.None);
        Assert.NotNull(zip);
        Assert.Equal(5, zip!.Archivos);
        using var za = new ZipArchive(new MemoryStream(zip.Contenido), ZipArchiveMode.Read);
        var nombres = za.Entries.Select(e => e.FullName).OrderBy(x => x).ToList();
        Assert.Contains("[F] Asamblea 2026/acta.pdf", nombres);
        Assert.Contains("[F] Asamblea 2026/[F] Anexos/lista.xlsx", nombres);
        Assert.Contains("[F] Asamblea 2026/[F] Anexos/[F] Poderes/poder.pdf", nombres);
        Assert.Contains("[F] Asamblea 2026/[F] Anexos/[F] Poderes/poder (2).pdf", nombres);
        Assert.Contains("[F] Asamblea 2026/Archivados/viejo.pdf", nombres);
        using var sr = new StreamReader(za.GetEntry("[F] Asamblea 2026/acta.pdf")!.Open());
        Assert.Equal("acta", await sr.ReadToEndAsync());

        // ZIP de un subfolder: solo su rama
        var zipSub = await svc.DescargarZipAsync(sub.Id, CancellationToken.None);
        Assert.Equal(3, zipSub!.Archivos);

        await CleanTenantAsync(t);
    }

    [Fact]
    public async Task Aislamiento_por_tenant()
    {
        var tA = await SeedTenantAsync("[FOLDER] iso A");
        var tB = await SeedTenantAsync("[FOLDER] iso B");
        var (svcA, _, scopeA) = Build(tA);
        var (svcB, dbB, scopeB) = Build(tB);
        using var _a = scopeA;
        using var _b = scopeB;

        var fA = await svcA.CrearFolderAsync(new CrearFolderRequest("[F] Solo A"), CancellationToken.None);
        var dA = await svcA.CargarDocumentoAsync(fA.Id, Archivo("a.pdf", "A"), CancellationToken.None);
        var cA = await svcA.CrearCampoAsync(new CrearFolderCampoRequest(fA.Id, null, "[F] Campo A"), CancellationToken.None);
        await svcB.CrearFolderAsync(new CrearFolderRequest("[F] Solo B"), CancellationToken.None);

        var arbolB = await svcB.ArbolAsync(CancellationToken.None);
        Assert.DoesNotContain(arbolB, f => f.Nombre == "[F] Solo A");
        Assert.Null(await svcB.GetFolderAsync(fA.Id, CancellationToken.None));
        Assert.Null(await svcB.GetDocumentoAsync(dA.Id, CancellationToken.None));
        Assert.Null(await svcB.DescargarDocumentoAsync(dA.Id, CancellationToken.None));
        Assert.Null(await svcB.DescargarZipAsync(fA.Id, CancellationToken.None));
        Assert.Empty(await svcB.ListarVersionesAsync(dA.Id, CancellationToken.None));
        Assert.False(await svcB.ArchivarDocumentoAsync(dA.Id, CancellationToken.None));
        Assert.False(await svcB.EliminarCampoAsync(cA.Id, CancellationToken.None));
        // B no puede colgar un folder del de A ni crear campos sobre el documento de A
        await Assert.ThrowsAsync<InvalidOperationException>(() => svcB.CrearFolderAsync(new CrearFolderRequest("[F] intruso", fA.Id), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svcB.CrearCampoAsync(new CrearFolderCampoRequest(null, dA.Id, "[F] intruso"), CancellationToken.None));
        // RLS con propia_app: ni con IgnoreQueryFilters se ven las filas de A
        Assert.False(await dbB.Folders.IgnoreQueryFilters().AnyAsync(f => f.Id == fA.Id));
        Assert.False(await dbB.FolderDocumentoVersiones.IgnoreQueryFilters().AnyAsync(v => v.DocumentoId == dA.Id));

        await CleanTenantAsync(tA);
        await CleanTenantAsync(tB);
    }

    [Fact]
    public async Task Radicado_consecutivo_anual_por_copropiedad()
    {
        var tA = await SeedTenantAsync("[FOLDER] rad A");
        var tB = await SeedTenantAsync("[FOLDER] rad B");
        var (svcA, _, scopeA) = Build(tA);
        var (svcB, _, scopeB) = Build(tB);
        using var _a = scopeA;
        using var _b = scopeB;
        var anio = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).Year;

        // La estructura base (modelo "General": 9 raices + 7 subfolders) toma RAD-AAAA-0001..0016 en orden de creacion.
        var arbol = await svcA.ArbolAsync(CancellationToken.None);
        Assert.Equal($"RAD-{anio}-0001", arbol[0].Radicado);
        Assert.Equal($"RAD-{anio}-0016", arbol.SelectMany(r => r.Hijos).Select(h => h.Radicado).Max());

        // La vista previa coincide con lo que se asigna; raiz y subfolder consumen el mismo consecutivo.
        var prev = await svcA.RadicadoSiguienteAsync(CancellationToken.None);
        var raiz = await svcA.CrearFolderAsync(new CrearFolderRequest("[F] Raiz rad"), CancellationToken.None);
        Assert.Equal(prev.Radicado, raiz.Radicado);
        Assert.Equal($"RAD-{anio}-0017", raiz.Radicado);
        var sub = await svcA.CrearFolderAsync(new CrearFolderRequest("[F] Sub rad", raiz.Id), CancellationToken.None);
        Assert.Equal($"RAD-{anio}-0018", sub.Radicado);
        Assert.Equal(raiz.Radicado, (await svcA.TarjetasAsync(CancellationToken.None)).Single(t => t.Id == raiz.Id).Radicado);
        Assert.Equal(sub.Radicado, (await svcA.GetFolderAsync(sub.Id, CancellationToken.None))!.Radicado);

        // Otra copropiedad lleva su propio consecutivo.
        var fB = await svcB.CrearFolderAsync(new CrearFolderRequest("[F] B rad"), CancellationToken.None);
        Assert.Equal($"RAD-{anio}-0001", fB.Radicado);

        await CleanTenantAsync(tA);
        await CleanTenantAsync(tB);
    }

    [Fact]
    public async Task Expediente_por_origen_idempotente_plantilla_poda_y_aislamiento()
    {
        var tA = await SeedTenantAsync("[F] Expediente A");
        var tB = await SeedTenantAsync("[F] Expediente B");
        var (svcA, dbA, scA) = Build(tA);
        var (svcB, _, scB) = Build(tB);
        using var _a = scA; using var _b = scB;
        var ct = CancellationToken.None;
        var pqr1 = Guid.NewGuid();
        var pqr2 = Guid.NewGuid();

        // Crea el expediente con la plantilla PQRSD (3 subcarpetas con su permiso) sin consumir radicado RAD.
        var e1 = await svcA.AsegurarExpedienteAsync(ExpedienteReglas.SistemaPqrsd, ExpedienteReglas.OrigenPqrsd, pqr1, "PQRSD-2026-0001 \u00b7 Peticion", "PQRSD-2026-0001", ct);
        Assert.Equal(new[] { "Soportes del solicitante", "Respuestas y oficios", "Anexos internos" }, e1.Subcarpetas.Select(x => x.Nombre));
        Assert.Equal(new[] { RolVistaFolder.Escritura, RolVistaFolder.Lectura, RolVistaFolder.Interna }, e1.Subcarpetas.Select(x => x.RolVista));
        Assert.Equal("PQRSD-2026-0001", e1.Codigo);
        var fExp = await dbA.Folders.AsNoTracking().SingleAsync(f => f.Id == e1.FolderId);
        Assert.True(fExp.EsExpedienteRaiz);
        Assert.Null(fExp.Radicado);
        Assert.Equal(4, await dbA.Folders.CountAsync(f => f.Sistema == ExpedienteReglas.SistemaPqrsd && f.ParentId != null));

        // La copropiedad sin folders recibio primero su estructura base; la raiz "PQRSD" es una tarjeta mas.
        var tarjetas = await svcA.TarjetasAsync(ct);
        Assert.Contains(tarjetas, t => t.Nombre == "Financieros");
        Assert.Contains(tarjetas, t => t.Nombre == "PQRSD");

        // Idempotente: pedirlo otra vez no duplica nada.
        var total = await dbA.Folders.CountAsync();
        var e1b = await svcA.AsegurarExpedienteAsync(ExpedienteReglas.SistemaPqrsd, ExpedienteReglas.OrigenPqrsd, pqr1, "otro nombre", "X", ct);
        Assert.Equal(e1.FolderId, e1b.FolderId);
        Assert.Equal(total, await dbA.Folders.CountAsync());

        // Un segundo PQR cuelga de la MISMA raiz PQRSD.
        var e2 = await svcA.AsegurarExpedienteAsync(ExpedienteReglas.SistemaPqrsd, ExpedienteReglas.OrigenPqrsd, pqr2, "PQRSD-2026-0002", "PQRSD-2026-0002", ct);
        Assert.Equal(1, await dbA.Folders.CountAsync(f => f.Sistema == ExpedienteReglas.SistemaPqrsd && f.ParentId == null));
        Assert.Equal(fExp.ParentId, (await dbA.Folders.AsNoTracking().SingleAsync(f => f.Id == e2.FolderId)).ParentId);

        // Cargar un documento en Soportes -> el resumen cuenta 1/1.
        var soportes = e1.Subcarpetas[0].Id;
        var anexos = e1.Subcarpetas[2].Id;
        await svcA.CargarDocumentoAsync(soportes, Archivo("carta.pdf", "%PDF carta"), ct);
        var r = await svcA.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenPqrsd, pqr1, ct);
        Assert.Equal((1, 1), (r!.Subcarpetas[0].Documentos, r.Subcarpetas[0].Cargados));

        // Detalle: sabe que esta dentro del expediente y trae el permiso del solicitante.
        var det = await svcA.GetFolderAsync(soportes, ct);
        Assert.True(det!.EnExpediente);
        Assert.Equal(e1.FolderId, det.ExpedienteRaizId);
        Assert.Equal(RolVistaFolder.Escritura, det.RolVista);
        Assert.False((await svcA.GetFolderAsync(tarjetas.First(t => t.Nombre == "Financieros").Id, ct))!.EnExpediente);

        // Vista del solicitante: el arbol acotado no trae "Anexos internos" y la carpeta interna no existe para el.
        var arbolSol = await svcA.ArbolDesdeAsync(e1.FolderId, true, ct);
        Assert.Single(arbolSol);
        Assert.Equal(new[] { "Soportes del solicitante", "Respuestas y oficios" }, arbolSol[0].Hijos.Select(h => h.Nombre));
        Assert.Equal(3, (await svcA.ArbolDesdeAsync(e1.FolderId, false, ct))[0].Hijos.Count);
        Assert.Null(await svcA.GetFolderAsync(anexos, true, ct));
        Assert.Equal(2, (await svcA.GetFolderAsync(e1.FolderId, true, ct))!.Subfolders.Count);

        // El permiso se ajusta por carpeta.
        Assert.True(await svcA.ActualizarRolVistaAsync(anexos, RolVistaFolder.Lectura, ct));
        Assert.Equal(3, (await svcA.ArbolDesdeAsync(e1.FolderId, true, ct))[0].Hijos.Count);

        // Aislamiento: otra copropiedad no ve el expediente del PQR.
        Assert.Null(await svcB.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenPqrsd, pqr1, ct));
        Assert.Empty(await svcB.ArbolDesdeAsync(e1.FolderId, false, ct));

        await CleanTenantAsync(tA);
        await CleanTenantAsync(tB);
    }

    [Fact]
    public async Task Modelo_de_directorio_adopta_estructura_vieja_agrega_lo_que_falta_y_es_idempotente()
    {
        var t = await SeedTenantAsync("[F] Modelo viejo");
        var (svc, db, sc) = Build(t);
        using var _s = sc;
        var ct = CancellationToken.None;

        // Copropiedad con la estructura base ANTERIOR (sin vinculo al modelo).
        var actas = new Folder { TenantId = t, Nombre = "Actas y gobierno", Orden = 0 };
        var contratos = new Folder { TenantId = t, Nombre = "Contratos", Orden = 1 };
        var servicios = new Folder { TenantId = t, Nombre = "Contratos de servicios", ParentId = contratos.Id, Orden = 0 };
        var fin = new Folder { TenantId = t, Nombre = "FINANCIEROS", Orden = 2 };
        db.Folders.AddRange(actas, contratos, servicios, fin);
        db.FolderCampoDefiniciones.Add(new FolderCampoDefinicion { TenantId = t, FolderId = fin.Id, Label = "Fecha del documento", Tipo = TipoCampoTablero.Fecha });
        await db.SaveChangesAsync(ct);

        var r = await new ModeloDirectorioAplicador(db).AplicarAsync(t, null, ct);
        Assert.Equal(3, r.CarpetasAdoptadas);   // Contratos, Contratos de servicios, Financieros (sin tildes/mayusculas)
        Assert.True(r.CarpetasCreadas >= 10);
        Assert.Equal(22, r.PlantillasAgregadas); // plantillas por registro de los 7 modulos

        db.ChangeTracker.Clear();
        var raices = await db.Folders.AsNoTracking().Where(f => f.ParentId == null).ToListAsync(ct);
        Assert.Equal(10, raices.Count);         // las 9 del modelo + "Actas y gobierno" (no se toca)
        Assert.Null(raices.Single(f => f.Nombre == "Actas y gobierno").ModeloCarpetaId);
        Assert.Equal(ExpedienteReglas.SistemaContrato, raices.Single(f => f.Id == contratos.Id).Sistema);
        Assert.Single(raices, f => ModeloDirectorioAplicador.Norm(f.Nombre) == "financieros");
        // El metadato que ya tenia no se duplica; se agregan los que faltan.
        var labelsFin = await db.FolderCampoDefiniciones.AsNoTracking().Where(c => c.FolderId == fin.Id).Select(c => c.Label).ToListAsync(ct);
        Assert.Equal(3, labelsFin.Count);
        Assert.Equal(3, await db.FolderPlantillaSubcarpetas.CountAsync(p => p.Sistema == ExpedienteReglas.SistemaPqrsd, ct));

        // Idempotente: aplicarlo otra vez no agrega nada.
        var total = await db.Folders.CountAsync(ct);
        var r2 = await new ModeloDirectorioAplicador(db).AplicarAsync(t, null, ct);
        Assert.False(r2.HayCambios);
        Assert.Equal(total, await db.Folders.CountAsync(ct));

        // El expediente de un PQR usa la raiz PQRSD del modelo y su plantilla.
        var e = await svc.AsegurarExpedienteAsync(ExpedienteReglas.SistemaPqrsd, ExpedienteReglas.OrigenPqrsd, Guid.NewGuid(), "PQRSD-X", "PQRSD-X", ct);
        var raizPqrsd = raices.Single(f => f.Sistema == ExpedienteReglas.SistemaPqrsd);
        Assert.Equal(raizPqrsd.Id, (await db.Folders.AsNoTracking().SingleAsync(f => f.Id == e.FolderId, ct)).ParentId);
        Assert.Equal(3, e.Subcarpetas.Count);

        await CleanTenantAsync(t);
    }

    [Fact]
    public async Task Super_admin_actualiza_copropiedades_con_vista_previa_y_aplica_solo_lo_que_falta()
    {
        var t = await SeedTenantAsync("[F] Modelo propagar");
        var (svc, db, sc) = Build(t);
        using var _s = sc;
        var ct = CancellationToken.None;
        await svc.ArbolAsync(ct);   // nace con el modelo por defecto

        var admin = new ModelosDirectorioAdminService(db, sc.ServiceProvider.GetRequiredService<ITenantContext>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ModelosDirectorioAdminService>.Instance);
        var general = (await admin.ListarAsync(ct)).Single(m => m.EsPorDefecto);
        var copia = await admin.CrearAsync(new GuardarModeloRequest("[F] Copia " + Guid.NewGuid().ToString("N")[..6], CopiarDeId: general.Id), ct);
        Assert.Equal((await admin.ObtenerAsync(general.Id, ct))!.Carpetas.Count, copia.Carpetas.Count);

        var seguros = copia.Carpetas.Single(c => c.ParentId == null && c.Sistema == ExpedienteReglas.SistemaPoliza);
        await admin.CrearCarpetaAsync(copia.Id, new CrearModeloCarpetaRequest("Peritajes", seguros.Id), ct);
        var nueva = await admin.CrearCarpetaAsync(copia.Id, new CrearModeloCarpetaRequest("Gestion documental"), ct);
        await admin.CrearCampoAsync(nueva.Id, new GuardarModeloCampoRequest("Codigo TRD", TipoCampoTablero.Texto), ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            admin.ActualizarCarpetaAsync(nueva.Id, new ActualizarModeloCarpetaRequest(Sistema: ExpedienteReglas.SistemaPqrsd), ct));
        Assert.True((await admin.ObtenerAsync(copia.Id, ct))!.Version > copia.Version);

        // Vista previa: calcula y revierte.
        var antes = await CountFoldersAsync(t);
        var prev = await admin.ActualizarCopropiedadesAsync(copia.Id, true, Guid.Empty, "test", null, ct);
        var fila = prev!.Filas.Single(f => f.TenantId == t);
        Assert.Equal(2, fila.Cambios.CarpetasCreadas);
        Assert.Equal(antes, await CountFoldersAsync(t));

        // Real: agrega solo lo que falta (las 2 carpetas nuevas), no duplica lo existente.
        var real = await admin.ActualizarCopropiedadesAsync(copia.Id, false, Guid.Empty, "test", null, ct);
        Assert.Equal(2, real!.Filas.Single(f => f.TenantId == t).Cambios.CarpetasCreadas);
        Assert.Equal(antes + 2, await CountFoldersAsync(t));

        await Assert.ThrowsAsync<InvalidOperationException>(() => admin.EliminarAsync(general.Id, ct));
        Assert.True(await admin.EliminarAsync(copia.Id, ct));
        await CleanTenantAsync(t);
    }

    [Fact]
    public async Task Expedientes_por_modulo_raiz_elegible_plantilla_editable_y_permiso_heredado()
    {
        var tA = await SeedTenantAsync("[F] Ola2 A");
        var tB = await SeedTenantAsync("[F] Ola2 B");
        var (svc, db, sc) = Build(tA);
        var (svcB, _, scB) = Build(tB);
        using var _a = sc; using var _b = scB;
        var ct = CancellationToken.None;
        var pq = ExpedienteReglas.SistemaPqrsd;

        // Nace con el modelo: los 7 modulos, PQRSD ligado a su raiz y con su plantilla de 3 subcarpetas.
        var mods = await svc.ExpedientesPorModuloAsync(ct);
        Assert.Equal(ExpedienteReglas.Sistemas.Select(s => s.Clave), mods.Select(m => m.Sistema));
        var mPq = mods.Single(m => m.Sistema == pq);
        Assert.True(mPq.CreaExpedientes);
        Assert.True(mods.Single(m => m.Sistema == ExpedienteReglas.SistemaContrato).CreaExpedientes);
        // Modo Plano Ola 1 (2026-12-10): Equipos, Zonas y Siniestros ya crean expediente; Asambleas todavia no.
        Assert.True(mods.Single(m => m.Sistema == ExpedienteReglas.SistemaEquipo).CreaExpedientes);
        Assert.True(mods.Single(m => m.Sistema == ExpedienteReglas.SistemaSiniestro).CreaExpedientes);
        Assert.All(mods, m => Assert.True(m.CreaExpedientes, m.Sistema));   // Asambleas era el ultimo que faltaba
        Assert.NotNull(mPq.RaizId);
        Assert.Equal(new[] { "Soportes del solicitante", "Respuestas y oficios", "Anexos internos" }, mPq.Plantilla.Select(p => p.Nombre));

        // Plantilla editable: renombrar, agregar, reordenar, quitar; nombres unicos.
        var anexos = mPq.Plantilla.Single(p => p.Nombre == "Anexos internos");
        Assert.True(await svc.ActualizarPlantillaSubcarpetaAsync(anexos.Id, new ActualizarPlantillaSubcarpetaRequest(Nombre: "Notas internas"), ct));
        var fotos = await svc.CrearPlantillaSubcarpetaAsync(pq, new CrearPlantillaSubcarpetaRequest("Fotos", RolVistaFolder.Lectura), ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearPlantillaSubcarpetaAsync(pq, new CrearPlantillaSubcarpetaRequest("  fotos "), ct));
        var respuestas = mPq.Plantilla.Single(p => p.Nombre == "Respuestas y oficios");
        Assert.True(await svc.EliminarPlantillaSubcarpetaAsync(respuestas.Id, ct));
        var soportesP = mPq.Plantilla.Single(p => p.Nombre == "Soportes del solicitante");
        await svc.ReordenarPlantillaAsync(pq, new[] { fotos.Id, soportesP.Id, anexos.Id }, ct);
        mPq = (await svc.ExpedientesPorModuloAsync(ct)).Single(m => m.Sistema == pq);
        Assert.Equal(new[] { "Fotos", "Soportes del solicitante", "Notas internas" }, mPq.Plantilla.Select(p => p.Nombre));

        // "Actualizar copropiedades" ya no le repone a la copropiedad lo que ella edito.
        var rProp = await new ModeloDirectorioAplicador(db).AplicarAsync(tA, null, ct);
        Assert.Equal(0, rProp.PlantillasAgregadas);
        db.ChangeTracker.Clear();
        Assert.Equal(3, await db.FolderPlantillaSubcarpetas.CountAsync(p => p.Sistema == pq, ct));

        // Un PQR nuevo nace con la plantilla editada (orden y permisos).
        var pqr1 = Guid.NewGuid();
        var e1 = await svc.AsegurarExpedienteAsync(pq, ExpedienteReglas.OrigenPqrsd, pqr1, "PQRSD-1", "PQRSD-1", ct);
        Assert.Equal(new[] { "Fotos", "Soportes del solicitante", "Notas internas" }, e1.Subcarpetas.Select(s => s.Nombre));
        Assert.Equal(new[] { RolVistaFolder.Lectura, RolVistaFolder.Escritura, RolVistaFolder.Interna }, e1.Subcarpetas.Select(s => s.RolVista));
        var raizVieja = (await db.Folders.AsNoTracking().SingleAsync(f => f.Id == e1.FolderId, ct)).ParentId;
        Assert.Equal(mPq.RaizId, raizVieja);

        // Permiso heredado: una subcarpeta sin permiso propio toma el del folder superior que lo fije.
        var dentroSoportes = await svc.CrearFolderAsync(new CrearFolderRequest("Escaneos", e1.Subcarpetas[1].Id), ct);
        var det = await svc.GetFolderAsync(dentroSoportes.Id, ct);
        Assert.Null(det!.RolVista);
        Assert.Equal(RolVistaFolder.Escritura, det.RolVistaEfectiva);
        Assert.Null((await svc.GetFolderAsync(e1.FolderId, ct))!.RolVistaEfectiva); // la raiz del expediente: navega sin subir
        var dentroInternas = await svc.CrearFolderAsync(new CrearFolderRequest("Borradores", e1.Subcarpetas[2].Id), ct);
        Assert.Null(await svc.GetFolderAsync(dentroInternas.Id, true, ct)); // dentro de una interna: oculta al solicitante
        Assert.NotNull(await svc.GetFolderAsync(dentroInternas.Id, false, ct));

        // Cambiar la raiz del modulo: solo folders de primer nivel libres; los expedientes viejos no se mueven.
        var nueva = await svc.CrearFolderAsync(new CrearFolderRequest("Atencion al residente"), ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CambiarRaizModuloAsync(pq, dentroSoportes.Id, ct));
        var raizContratos = mods.Single(m => m.Sistema == ExpedienteReglas.SistemaContrato).RaizId!.Value;
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CambiarRaizModuloAsync(pq, raizContratos, ct));
        Assert.True(await svc.CambiarRaizModuloAsync(pq, nueva.Id, ct));
        db.ChangeTracker.Clear();
        Assert.Null((await db.Folders.AsNoTracking().SingleAsync(f => f.Id == raizVieja, ct)).Sistema);
        var e2 = await svc.AsegurarExpedienteAsync(pq, ExpedienteReglas.OrigenPqrsd, Guid.NewGuid(), "PQRSD-2", "PQRSD-2", ct);
        Assert.Equal(nueva.Id, (await db.Folders.AsNoTracking().SingleAsync(f => f.Id == e2.FolderId, ct)).ParentId);
        Assert.Equal(raizVieja, (await db.Folders.AsNoTracking().SingleAsync(f => f.Id == e1.FolderId, ct)).ParentId);
        Assert.Equal(e1.FolderId, (await svc.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenPqrsd, pqr1, ct))!.FolderId);
        var tarj = await svc.TarjetasAsync(ct);
        Assert.Equal(pq, tarj.Single(t => t.Id == nueva.Id).Sistema);
        Assert.Null(tarj.Single(t => t.Id == raizVieja).Sistema);

        // La plantilla exige al menos una subcarpeta.
        mPq = (await svc.ExpedientesPorModuloAsync(ct)).Single(m => m.Sistema == pq);
        Assert.Equal(nueva.Id, mPq.RaizId);
        Assert.Equal(2, mPq.Expedientes);
        await svc.EliminarPlantillaSubcarpetaAsync(mPq.Plantilla[0].Id, ct);
        await svc.EliminarPlantillaSubcarpetaAsync(mPq.Plantilla[1].Id, ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EliminarPlantillaSubcarpetaAsync(mPq.Plantilla[2].Id, ct));

        // Aislamiento: la otra copropiedad conserva su plantilla y no ve las filas de A.
        var modsB = await svcB.ExpedientesPorModuloAsync(ct);
        Assert.Equal(3, modsB.Single(m => m.Sistema == pq).Plantilla.Count);
        Assert.False(await svcB.ActualizarPlantillaSubcarpetaAsync(mPq.Plantilla[2].Id, new ActualizarPlantillaSubcarpetaRequest(Nombre: "x"), ct));
        Assert.False(await svcB.CambiarRaizModuloAsync(pq, nueva.Id, ct));

        await CleanTenantAsync(tA);
        await CleanTenantAsync(tB);
    }

    private async Task<int> CountFoldersAsync(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        return await ctx.Folders.IgnoreQueryFilters().CountAsync(f => f.TenantId == tenantId);
    }

    // =======================================================================
    // Helpers
    // =======================================================================

    private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    [Fact]
    public async Task Modo_plano_lista_unica_con_acceso_poda_al_solicitante_y_aislamiento()
    {
        var tA = await SeedTenantAsync("[F] Plano A");
        var tB = await SeedTenantAsync("[F] Plano B");
        var (svcA, _, scA) = Build(tA);
        var (svcB, _, scB) = Build(tB);
        using var _a = scA; using var _b = scB;
        var ct = CancellationToken.None;

        // Default Carpetas; el Super Admin pasa la copropiedad A a Plano (B sigue en Carpetas).
        Assert.False((await svcA.ModeloAsync(ct)).Plano);
        await SetModeloAsync(tA, ModeloExpediente.Plano);
        Assert.True((await svcA.ModeloAsync(ct)).Plano);
        Assert.False((await svcB.ModeloAsync(ct)).Plano);

        // Expediente PQRSD con un archivo en cada subcarpeta (Ve y sube / Solo lee / Interna).
        var e = await svcA.AsegurarExpedienteAsync(ExpedienteReglas.SistemaPqrsd, ExpedienteReglas.OrigenPqrsd, Guid.NewGuid(), "PQRSD-2026-0100", "PQRSD-2026-0100", ct);
        await svcA.CargarDocumentoAsync(e.Subcarpetas[2].Id, Archivo("zeta-interno.pdf", "%PDF i"), ct);
        await svcA.CargarDocumentoAsync(e.Subcarpetas[1].Id, Archivo("respuesta.pdf", "%PDF r"), ct);
        await svcA.CargarDocumentoAsync(e.Subcarpetas[0].Id, Archivo("soporte.pdf", "%PDF s"), ct);

        // Gestor: UNA lista con los 3, ordenada rw -> ro -> int, con ACCESO y ubicacion; destinos = las 3 subcarpetas
        // (la carpeta-contenedor del expediente no recibe archivos).
        var g = await svcA.GetFolderPlanoAsync(e.FolderId, false, ct);
        Assert.NotNull(g);
        Assert.Equal(new[] { "soporte", "respuesta", "zeta-interno" }, g!.Documentos.Select(d => d.Nombre));
        Assert.Equal(new RolVistaFolder?[] { RolVistaFolder.Escritura, RolVistaFolder.Lectura, RolVistaFolder.Interna }, g.Documentos.Select(d => d.Acceso).ToArray());
        Assert.Equal(new[] { "Soportes del solicitante", "Respuestas y oficios", "Anexos internos" }, g.Documentos.Select(d => d.Ubicacion));
        Assert.Equal(3, g.Destinos!.Count);
        Assert.DoesNotContain(g.Destinos, d => d.Id == e.FolderId);
        Assert.All(g.Destinos, d => Assert.True(d.PuedeSubir));
        // El modo carpetas no cambia: el detalle de la raiz sigue sin documentos propios.
        Assert.Empty((await svcA.GetFolderAsync(e.FolderId, ct))!.Documentos);

        // Solicitante: no ve lo interno y solo sube en "Ve y sube".
        var s = await svcA.GetFolderPlanoAsync(e.FolderId, true, ct);
        Assert.Equal(new[] { "soporte", "respuesta" }, s!.Documentos.Select(d => d.Nombre));
        Assert.Equal(2, s.Destinos!.Count);
        Assert.Equal(new RolVistaFolder?[] { RolVistaFolder.Escritura }, s.Destinos.Where(d => d.PuedeSubir).Select(d => d.Acceso).ToArray());

        // Folder general (sin expediente): la raiz tambien es destino y cada documento trae su ubicacion RELATIVA al folder.
        var fin = (await svcA.TarjetasAsync(ct)).Single(t => t.Nombre == "Financieros");
        var pf = await svcA.GetFolderPlanoAsync(fin.Id, false, ct);
        Assert.Equal(3, pf!.Destinos!.Count);
        Assert.Contains(pf.Destinos, d => d.Id == fin.Id);
        Assert.Equal(fin.Total, pf.Documentos.Count);
        Assert.Equal(new[] { "Estados financieros", "Presupuestos" }, pf.Documentos.Select(x => x.Ubicacion).Distinct().OrderBy(x => x));

        // Destino del Archivo central: se crea una vez y se reutiliza.
        var dg = await svcA.DestinoGeneralAsync(ct);
        Assert.Equal(dg, await svcA.DestinoGeneralAsync(ct));
        Assert.Single(await svcA.TarjetasAsync(ct), t => t.Nombre == FoldersService.NombreDestinoGeneral);

        // Aislamiento: otra copropiedad no ve la lista plana del expediente.
        Assert.Null(await svcB.GetFolderPlanoAsync(e.FolderId, false, ct));

        await CleanTenantAsync(tA);
        await CleanTenantAsync(tB);
    }

    private async Task SetModeloAsync(Guid tenantId, ModeloExpediente modelo)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        await ctx.Tenants.Where(t => t.Id == tenantId).ExecuteUpdateAsync(u => u.SetProperty(t => t.ModeloExpediente, modelo));
    }

    private static CargarDocumentoRequest Archivo(string nombre, string contenido)
        => new(nombre, nombre.EndsWith(".pdf") ? "application/pdf" : "application/octet-stream", contenido.Length, B64(contenido));

    private (IFoldersService svc, PropiaDbContext db, IServiceScope scope) Build(Guid tenantId)
    {
        var scope = _services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        ctx.SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage>();
        return (new FoldersService(db, ctx, storage, http), db, scope);
    }

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    private async Task CleanTenantAsync(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documento_campo_valores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_campo_definiciones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documento_versiones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documentos WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_plantilla_subcarpetas WHERE tenant_id = {tenantId}");
        // Hojas primero (FK padre Restrict).
        for (var i = 0; i < 10; i++)
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folders f WHERE f.tenant_id = {tenantId} AND NOT EXISTS (SELECT 1 FROM folders h WHERE h.parent_id = f.id)");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }

    private sealed class InMemoryBlobStorage : IBlobStorage
    {
        private readonly Dictionary<string, byte[]> _store = new();

        public Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            _store[key] = ms.ToArray();
            return Task.FromResult(GetPublicUrl(key));
        }

        public Task DeleteAsync(string key, CancellationToken ct) { _store.Remove(key); return Task.CompletedTask; }
        public string GetPublicUrl(string key) => $"/mem/{key}";
        public string? ResolveUrl(string? storedValueOrKey) => storedValueOrKey;
        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct)
            => Task.FromResult(_store.TryGetValue(key, out var b) ? b : null);
    }
}
