using Microsoft.EntityFrameworkCore;
using Propia.Application.Seguros;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Seguros;
using Propia.Infrastructure.Storage;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// K-09: el API aceptaba polizas imposibles. La unica validacion era "la aseguradora es
/// obligatoria", asi que una poliza con la vigencia al reves, con valor asegurado negativo o con
/// cero cuotas se guardaba sin protestar; y una reclamacion se podia abrir por cero pesos, fuera de
/// la vigencia, o cerrarse reconociendo un monto negativo.
///
/// K-07: ademas la fecha de inicio pasa a ser obligatoria, y el semaforo de una poliza lo define un
/// unico metodo (SegurosService.SemaforoPoliza). Antes habia tres formulas distintas para una
/// poliza sin fecha de inicio: la pagina la pintaba verde y el job y el dashboard, roja.
///
/// Este modulo no tenia NINGUN test (hallazgo K-06).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class SegurosValidacionTests
{
    private readonly PostgresFixture _fx;

    public SegurosValidacionTests(PostgresFixture fx) => _fx = fx;

    // Poliza valida de referencia; cada test rompe solo lo que quiere probar.
    private static CrearPolizaRequest PolizaValida(
        DateOnly? inicio = null, DateOnly? fin = null, decimal? valor = 500_000_000m,
        string? numero = null, int? cuotas = null, bool pagoMensual = true)
        => new(
            "[SELLO] Aseguradora de prueba",
            NumeroPoliza: numero,
            FechaInicio: inicio ?? new DateOnly(2026, 1, 1),
            FechaFin: fin ?? new DateOnly(2026, 12, 31),
            ValorPoliza: valor,
            FormaPagoCuotas: cuotas,
            PagoMensual: pagoMensual);

    // ----------------------------- Polizas -----------------------------

    [Fact]
    public async Task Poliza_valida_se_crea()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG valida");
        var svc = BuildService(tenantId);

        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);

        Assert.Equal("[SELLO] Aseguradora de prueba", p.Aseguradora);
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Crear_sin_fecha_de_inicio_falla()
    {
        // K-07: sin inicio el semaforo por porcentaje no se puede calcular y cada consumidor se
        // inventaba un valor distinto.
        var tenantId = await SeedTenantAsync("[SELLO] SG sin inicio");
        var svc = BuildService(tenantId);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearPolizaAsync(
                new CrearPolizaRequest("[SELLO] Aseguradora", FechaFin: new DateOnly(2026, 12, 31)),
                CancellationToken.None));

        Assert.Contains("fecha de inicio", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await svc.ListPolizasAsync(CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Crear_con_vigencia_al_reves_falla()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG vigencia");
        var svc = BuildService(tenantId);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearPolizaAsync(
                PolizaValida(inicio: new DateOnly(2026, 6, 1), fin: new DateOnly(2026, 1, 1)),
                CancellationToken.None));

        Assert.Contains("fecha de fin", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await svc.ListPolizasAsync(CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Crear_con_valor_asegurado_negativo_falla()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG valor");
        var svc = BuildService(tenantId);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearPolizaAsync(PolizaValida(valor: -5m), CancellationToken.None));

        Assert.Contains("negativo", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await svc.ListPolizasAsync(CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Crear_sin_pago_mensual_y_con_cero_cuotas_falla()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG cuotas");
        var svc = BuildService(tenantId);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearPolizaAsync(PolizaValida(pagoMensual: false, cuotas: 0), CancellationToken.None));

        Assert.Contains("cuotas", ex.Message, StringComparison.OrdinalIgnoreCase);
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Numero_de_poliza_repetido_en_la_misma_copropiedad_falla()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG numero");
        var svc = BuildService(tenantId);

        await svc.CrearPolizaAsync(PolizaValida(numero: "POL-001"), CancellationToken.None);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearPolizaAsync(PolizaValida(numero: "POL-001"), CancellationToken.None));

        Assert.Contains("POL-001", ex.Message);
        Assert.Single(await svc.ListPolizasAsync(CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Mismo_numero_de_poliza_en_otra_copropiedad_se_permite()
    {
        // El numero identifica a la poliza DENTRO de la copropiedad, no en toda la plataforma.
        var tA = await SeedTenantAsync("[SELLO] SG numero A");
        var tB = await SeedTenantAsync("[SELLO] SG numero B");

        await BuildService(tA).CrearPolizaAsync(PolizaValida(numero: "POL-777"), CancellationToken.None);
        var enB = await BuildService(tB).CrearPolizaAsync(PolizaValida(numero: "POL-777"), CancellationToken.None);

        Assert.NotEqual(Guid.Empty, enB.Id);
        await CleanupTenantAsync(tA);
        await CleanupTenantAsync(tB);
    }

    [Fact]
    public async Task Actualizar_con_solo_fechaFin_conserva_la_fechaInicio_MERGE()
    {
        // N-02: el PUT es MERGE. Un update que no manda fechaInicio la CONSERVA (no la borra), asi que
        // el estado resultante sigue teniendo inicio valido y la actualizacion pasa. (Antes, con el
        // reemplazo total, omitir la fecha de inicio la ponia en null y fallaba.)
        var tenantId = await SeedTenantAsync("[SELLO] SG upd inicio");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);

        var ok = await svc.ActualizarPolizaAsync(p.Id,
            new ActualizarPolizaRequest(FechaFin: new DateOnly(2027, 6, 30)), CancellationToken.None);

        Assert.True(ok);
        var actual = (await svc.ListPolizasAsync(CancellationToken.None)).Single();
        Assert.Equal(new DateOnly(2026, 1, 1), actual.FechaInicio);   // conservada
        Assert.Equal(new DateOnly(2027, 6, 30), actual.FechaFin);      // aplicada
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Actualizar_solo_un_campo_no_pisa_el_resto_MERGE()
    {
        // N-02: un PUT que solo cambia el valor no borra corredor, numero, cobertura, etc.
        var tenantId = await SeedTenantAsync("[SELLO] SG merge");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(
            new CrearPolizaRequest("[SELLO] Aseguradora de prueba",
                NumeroPoliza: "[SELLO]-POL-M", Corredor: "[SELLO] Corredor X",
                FechaInicio: new DateOnly(2026, 1, 1), FechaFin: new DateOnly(2026, 12, 31),
                ValorPoliza: 100m, Cobertura: "[SELLO] Todo riesgo"),
            CancellationToken.None);

        await svc.ActualizarPolizaAsync(p.Id,
            new ActualizarPolizaRequest(ValorPoliza: 999m), CancellationToken.None);

        var a = (await svc.ListPolizasAsync(CancellationToken.None)).Single();
        Assert.Equal(999m, a.ValorPoliza);                 // aplicado
        Assert.Equal("[SELLO] Corredor X", a.Corredor);    // conservado
        Assert.Equal("[SELLO]-POL-M", a.NumeroPoliza);     // conservado
        Assert.Equal("[SELLO] Todo riesgo", a.Cobertura);  // conservado
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Vaciar_fecha_fin_y_montos_nombrandolos_en_Limpiar_los_borra_MERGE()
    {
        // Seguros Ola B: en el MERGE, null = "no enviado"; antes vaciar la fecha fin o un monto en la ficha no
        // borraba nada. Ahora el cliente nombra lo que vacio y el servidor lo borra; lo no nombrado se conserva.
        var tenantId = await SeedTenantAsync("[SELLO] SG limpiar");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(
            new CrearPolizaRequest("[SELLO] Aseguradora de prueba",
                FechaInicio: new DateOnly(2026, 1, 1), FechaFin: new DateOnly(2026, 12, 31),
                ValorPoliza: 100m, FormaPagoCuotas: 2, ValorAsegurado: 5_000m, Prima: 100m),
            CancellationToken.None);

        var ok = await svc.ActualizarPolizaAsync(p.Id, new ActualizarPolizaRequest(
            Limpiar: new[] { PolizaCamposLimpiables.FechaFin, PolizaCamposLimpiables.ValorPoliza, PolizaCamposLimpiables.Prima }),
            CancellationToken.None);

        Assert.True(ok);
        var a = (await svc.ListPolizasAsync(CancellationToken.None)).Single();
        Assert.Null(a.FechaFin);
        Assert.Null(a.ValorPoliza);
        Assert.Null(a.Prima);
        Assert.Equal(5_000m, a.ValorAsegurado);              // no nombrado: se conserva
        Assert.Equal(2, a.FormaPagoCuotas);                  // no nombrado: se conserva
        Assert.Equal(new DateOnly(2026, 1, 1), a.FechaInicio);
        await CleanupTenantAsync(tenantId);
    }

    [Theory]
    [InlineData("valor_asegurado", "valor asegurado")]
    [InlineData("prima", "prima")]
    [InlineData("valor_poliza", "valor de la p")]
    public async Task Montos_negativos_fallan_con_su_propio_mensaje(string campo, string enMensaje)
    {
        // Seguros Ola B: antes solo se validaba el valor de la poliza (y el mensaje decia "valor asegurado").
        var tenantId = await SeedTenantAsync("[SELLO] SG negativo " + campo);
        var svc = BuildService(tenantId);
        var req = new CrearPolizaRequest("[SELLO] Aseguradora de prueba",
            FechaInicio: new DateOnly(2026, 1, 1), FechaFin: new DateOnly(2026, 12, 31),
            ValorPoliza: campo == "valor_poliza" ? -1m : 1m,
            ValorAsegurado: campo == "valor_asegurado" ? -1m : 1m,
            Prima: campo == "prima" ? -1m : 1m);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearPolizaAsync(req, CancellationToken.None));

        Assert.Contains(enMensaje, ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await svc.ListPolizasAsync(CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Eliminar_poliza_conserva_su_expediente_marcado_como_eliminada()
    {
        // Seguros Ola B (decision de Alex): el expediente (carpetas y documentos) no se borra ni queda huerfano
        // sin aviso: se conserva en Documentos con " (poliza eliminada)" en el nombre.
        var tenantId = await SeedTenantAsync("[SELLO] SG expediente");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(numero: "[SELLO]-EXP-1"), CancellationToken.None);
        Guid folderId;
        await using (var db = AppDb(tenantId))
        {
            var f = new Folder
            {
                Nombre = "[SELLO]-EXP-1 - Aseguradora", Codigo = "[SELLO]-EXP-1", Orden = 0, EsExpedienteRaiz = true,
                OrigenTipo = Propia.Application.Documentos.ExpedienteReglas.OrigenPoliza, OrigenId = p.Id
            };
            db.Folders.Add(f);
            await db.SaveChangesAsync();
            folderId = f.Id;
        }

        Assert.True(await svc.EliminarPolizaAsync(p.Id, CancellationToken.None));

        await using (var db = AppDb(tenantId))
        {
            var f = await db.Folders.AsNoTracking().SingleAsync(x => x.Id == folderId);
            Assert.EndsWith(SegurosService.MarcaPolizaEliminada, f.Nombre);
        }
        Assert.Empty(await svc.ListPolizasAsync(CancellationToken.None));
        await using (var own = OwnerDb())
            await own.Database.ExecuteSqlAsync($"DELETE FROM folders WHERE id = {folderId}");
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task PUT_sin_cambiar_la_vigencia_NO_resetea_la_alerta()
    {
        // N-02 (como K-08): el contador de alerta solo se reinicia si cambia la vigencia.
        var tenantId = await SeedTenantAsync("[SELLO] SG alerta conserva");
        var p = await BuildService(tenantId).CrearPolizaAsync(PolizaValida(), CancellationToken.None);
        await SetPctNotificadoAsync(p.Id, 10);

        // Servicio nuevo (contexto nuevo) para que vea el pct=10 y no el valor trackeado por la creacion.
        await BuildService(tenantId).ActualizarPolizaAsync(p.Id,
            new ActualizarPolizaRequest(ValorPoliza: 123m), CancellationToken.None);

        Assert.Equal(10, await GetPctNotificadoAsync(p.Id));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task PUT_que_cambia_la_vigencia_SI_resetea_la_alerta()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG alerta reset");
        var p = await BuildService(tenantId).CrearPolizaAsync(PolizaValida(), CancellationToken.None);
        await SetPctNotificadoAsync(p.Id, 10);

        await BuildService(tenantId).ActualizarPolizaAsync(p.Id,
            new ActualizarPolizaRequest(FechaFin: new DateOnly(2027, 6, 30)), CancellationToken.None);

        Assert.Null(await GetPctNotificadoAsync(p.Id));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Actualizar_con_vigencia_al_reves_falla_y_no_persiste()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG upd vigencia");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(
            PolizaValida(inicio: new DateOnly(2026, 6, 1), fin: new DateOnly(2026, 12, 31)),
            CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ActualizarPolizaAsync(p.Id,
                new ActualizarPolizaRequest("[SELLO] Aseguradora de prueba",
                    FechaInicio: new DateOnly(2026, 6, 1), FechaFin: new DateOnly(2026, 1, 15)),
                CancellationToken.None));

        var actual = (await svc.ListPolizasAsync(CancellationToken.None)).Single();
        Assert.Equal(new DateOnly(2026, 12, 31), actual.FechaFin);
        await CleanupTenantAsync(tenantId);
    }

    // ----------------------------- Reclamaciones -----------------------------

    [Fact]
    public async Task Reclamacion_con_monto_cero_falla()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG recl monto");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearReclamacionAsync(p.Id,
                new CrearReclamacionRequest(new DateOnly(2026, 3, 1), 0m, "[SELLO] Dano en fachada"),
                CancellationToken.None));

        Assert.Contains("mayor que cero", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await svc.ListReclamacionesAsync(p.Id, CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Reclamacion_fuera_de_la_vigencia_falla()
    {
        // Un siniestro ocurrido fuera de la vigencia no lo cubre la poliza.
        var tenantId = await SeedTenantAsync("[SELLO] SG recl fecha");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearReclamacionAsync(p.Id,
                new CrearReclamacionRequest(new DateOnly(2027, 5, 1), 1_000_000m, "[SELLO] Dano en fachada"),
                CancellationToken.None));

        Assert.Contains("vigencia", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await svc.ListReclamacionesAsync(p.Id, CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Reclamacion_dentro_de_la_vigencia_se_crea()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG recl ok");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);

        var r = await svc.CrearReclamacionAsync(p.Id,
            new CrearReclamacionRequest(new DateOnly(2026, 3, 1), 1_000_000m, "[SELLO] Dano en fachada"),
            CancellationToken.None);

        Assert.Equal(EstadoReclamacion.Vigente, r.Estado);
        Assert.Single(await svc.ListReclamacionesAsync(p.Id, CancellationToken.None));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Cerrar_reclamacion_con_monto_reconocido_negativo_falla()
    {
        var tenantId = await SeedTenantAsync("[SELLO] SG recl cierre");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);
        var r = await svc.CrearReclamacionAsync(p.Id,
            new CrearReclamacionRequest(new DateOnly(2026, 3, 1), 1_000_000m, "[SELLO] Dano en fachada"),
            CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CerrarReclamacionAsync(r.Id, new CerrarReclamacionRequest(-1m), CancellationToken.None));

        Assert.Contains("negativo", ex.Message, StringComparison.OrdinalIgnoreCase);
        var actual = (await svc.ListReclamacionesAsync(p.Id, CancellationToken.None)).Single();
        Assert.Equal(EstadoReclamacion.Vigente, actual.Estado);
        await CleanupTenantAsync(tenantId);
    }

    // ----------------------------- K-07: un solo semaforo -----------------------------

    [Fact]
    public void Semaforo_de_poliza_sin_inicio_ya_no_depende_de_quien_pregunte()
    {
        // Antes: la pagina pasaba (inicio ?? hoy) -> pct 1 -> siempre VERDE, y el job y el dashboard
        // pasaban (inicio ?? fin) -> total 0 dias -> siempre ROJO. Con la vigencia anual asumida,
        // una poliza que vence en 30 dias esta en rojo y una que vence en 100, en verde.
        var hoy = new DateOnly(2026, 6, 1);

        Assert.Equal(SemaforoContrato.Rojo, SegurosService.SemaforoPoliza(null, hoy.AddDays(30), hoy));
        Assert.Equal(SemaforoContrato.Verde, SegurosService.SemaforoPoliza(null, hoy.AddDays(100), hoy));
        Assert.Equal(SemaforoContrato.Rojo, SegurosService.SemaforoPoliza(null, hoy.AddDays(-1), hoy));
        Assert.Equal(SemaforoContrato.Ninguno, SegurosService.SemaforoPoliza(null, null, hoy));
    }

    [Fact]
    public async Task Poliza_vieja_sin_inicio_ya_no_sale_verde_en_la_pagina()
    {
        // Repro de K-07 del lado de /seguros: una poliza que vence en 30 dias se listaba VERDE.
        var tenantId = await SeedTenantAsync("[SELLO] SG k07");
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        await SeedPolizaSinInicioAsync(tenantId, hoy.AddDays(30));

        var dto = (await BuildService(tenantId).ListPolizasAsync(CancellationToken.None)).Single();

        Assert.Null(dto.FechaInicio);
        Assert.Equal(SemaforoContrato.Rojo, dto.Semaforo);
        Assert.Equal(SegurosService.SemaforoPoliza(null, hoy.AddDays(30), hoy), dto.Semaforo);
        await CleanupTenantAsync(tenantId);
    }

    // ----------------------------- K-11: campos personalizados de polizas -----------------------------

    [Fact]
    public async Task Guardar_valor_de_un_campo_inexistente_devuelve_false()
    {
        // K-11: antes se creaba un valor colgando de un campoId que no existe.
        var tenantId = await SeedTenantAsync("[SELLO] SG campo inexistente");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);

        var ok = await svc.GuardarCampoValorAsync(p.Id, Guid.NewGuid(),
            new GuardarPolizaCampoValorRequest("algo"), CancellationToken.None);

        Assert.False(ok);
        Assert.Equal(0, await ContarValoresAsync(p.Id));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Guardar_valor_de_un_campo_inactivo_devuelve_false()
    {
        // Un campo dado de baja (soft-delete) no debe aceptar valores nuevos.
        var tenantId = await SeedTenantAsync("[SELLO] SG campo inactivo");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);
        var campo = await svc.CrearCampoAsync(
            new CrearPolizaCampoRequest("[SELLO] Deducible", TipoCampoTablero.Texto, null, null), CancellationToken.None);
        await svc.EliminarCampoAsync(campo.Id, CancellationToken.None);

        var ok = await svc.GuardarCampoValorAsync(p.Id, campo.Id,
            new GuardarPolizaCampoValorRequest("5%"), CancellationToken.None);

        Assert.False(ok);
        Assert.Equal(0, await ContarValoresAsync(p.Id));
        await CleanupTenantAsync(tenantId);
    }

    [Fact]
    public async Task Guardar_valor_en_blanco_borra_el_valor_en_vez_de_guardar_vacio()
    {
        // K-11: antes se guardaba "" (basura). Ahora un valor en blanco borra la fila.
        var tenantId = await SeedTenantAsync("[SELLO] SG campo blanco");
        var svc = BuildService(tenantId);
        var p = await svc.CrearPolizaAsync(PolizaValida(), CancellationToken.None);
        var campo = await svc.CrearCampoAsync(
            new CrearPolizaCampoRequest("[SELLO] Deducible", TipoCampoTablero.Texto, null, null), CancellationToken.None);

        Assert.True(await svc.GuardarCampoValorAsync(p.Id, campo.Id,
            new GuardarPolizaCampoValorRequest("5%"), CancellationToken.None));
        Assert.Equal(1, await ContarValoresAsync(p.Id));

        Assert.True(await svc.GuardarCampoValorAsync(p.Id, campo.Id,
            new GuardarPolizaCampoValorRequest("   "), CancellationToken.None));
        Assert.Equal(0, await ContarValoresAsync(p.Id));
        await CleanupTenantAsync(tenantId);
    }

    private async Task<int> ContarValoresAsync(Guid polizaId)
    {
        await using var ctx = OwnerDb();
        return await ctx.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM poliza_campo_valores WHERE poliza_id = {polizaId}")
            .SingleAsync();
    }

    // ----------------------------- infraestructura de los tests -----------------------------

    private ISegurosService BuildService(Guid tenantId) => new SegurosService(AppDb(tenantId), new NoopBlobStorage(), new Microsoft.AspNetCore.Http.HttpContextAccessor());

    private PropiaDbContext AppDb(Guid tenantId)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx))
            .Options;
        return new PropiaDbContext(options, tenantCtx);
    }

    private PropiaDbContext OwnerDb(Guid? tenantId = null)
    {
        var tenantCtx = new TenantContext();
        if (tenantId is { } t) tenantCtx.SetTenant(t);
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.OwnerConnectionString)
            .Options;
        return new PropiaDbContext(options, tenantCtx);
    }

    private async Task SetPctNotificadoAsync(Guid polizaId, int pct)
    {
        await using var ctx = OwnerDb();
        await ctx.Database.ExecuteSqlAsync($"UPDATE polizas SET alerta_vencimiento_pct_notificado = {pct} WHERE id = {polizaId}");
    }

    private async Task<int?> GetPctNotificadoAsync(Guid polizaId)
    {
        await using var ctx = OwnerDb();
        var p = await ctx.Polizas.IgnoreQueryFilters().AsNoTracking().FirstAsync(x => x.Id == polizaId);
        return p.AlertaVencimientoPctNotificado;
    }

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        await using var ctx = OwnerDb();
        var t = new Tenant
        {
            Nombre = nombre,
            Estado = EstadoCopropiedad.Activa,
            EstadoCustodia = EstadoCustodia.SinAdmin
        };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    /// <summary>Inserta una poliza SIN fecha de inicio saltandose el servicio: desde K-09 ya no se
    /// puede crear una asi, pero en la base hay filas anteriores y son las de K-07.</summary>
    private async Task SeedPolizaSinInicioAsync(Guid tenantId, DateOnly fin)
    {
        await using var ctx = OwnerDb(tenantId);
        ctx.Polizas.Add(new Poliza
        {
            Aseguradora = "[SELLO] Aseguradora sin inicio",
            FechaInicio = null,
            FechaFin = fin
        });
        await ctx.SaveChangesAsync();
    }

    private async Task CleanupTenantAsync(Guid tenantId)
    {
        await using var ctx = OwnerDb();
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM poliza_reclamaciones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM poliza_campo_valores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM polizas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }

    private sealed class NoopBlobStorage : IBlobStorage
    {
        public Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
            => Task.FromResult($"/mem/{key}");
        public Task DeleteAsync(string key, CancellationToken ct) => Task.CompletedTask;
        public string GetPublicUrl(string key) => $"/mem/{key}";
        public string? ResolveUrl(string? storedValueOrKey) => storedValueOrKey;
        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct) => Task.FromResult<byte[]?>(null);
    }
}
