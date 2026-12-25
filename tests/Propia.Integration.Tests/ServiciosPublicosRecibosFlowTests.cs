using Microsoft.EntityFrameworkCore;
using Propia.Application.MiCopropiedad;
using Propia.Application.ServiciosPublicos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.MiCopropiedad;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.ServiciosPublicos;
using Propia.Infrastructure.Storage;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Servicios publicos (2.17) con recibos leidos por IA: la referencia del contrato es unica y se compara
/// normalizada; evaluar NO guarda; confirmar guarda con Origen = IA y desglose, reemplaza el recibo del mismo
/// periodo y alerta por topes sin duplicar; "Es nuestro" crea el servicio; nada cruza entre copropiedades.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class ServiciosPublicosRecibosFlowTests
{
    private readonly PostgresFixture _fx;
    public ServiciosPublicosRecibosFlowTests(PostgresFixture fx) => _fx = fx;

    private static ReciboLeidoRequest Recibo(string referencia, decimal valor, decimal? consumo = null, int mes = 10)
        => new(referencia, "EPM", "890904996-1", "Conjunto de prueba", null, "energia",
            new DateOnly(2026, mes - 1, 17), new DateOnly(2026, mes, 16), new DateOnly(2026, mes, 20), new DateOnly(2026, mes + 1, 15),
            10000m, 10000m + (consumo ?? 0), consumo, "kWh", valor, 0m, valor,
            new[] { new ConceptoReciboDto("Consumo de energía", valor * 0.9m), new ConceptoReciboDto("Alumbrado público", valor * 0.1m) },
            "tenants/x/extracciones/r.pdf", "Factura.pdf");

    [Fact]
    public async Task Referencia_unica_y_comparada_normalizada()
    {
        var t = await SeedTenantAsync("[SPX] referencia");
        var svc = Build(t);
        var c = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energía", "EPM", "9001234-5", null, null, 25), default);
        Assert.Equal("kWh", c.UnidadMedida);   // unidad por defecto del tipo

        // Mismo contrato y mismo TIPO: no. Mismo contrato y otro tipo (factura combinada): si.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Otro", "EPM", "9001.234 5", null, null, 25), default));
        var gasMismoContrato = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Gas, "Gas EPM", "EPM", "9001.234 5", null, null, 25), default);
        // ...y no se puede volver de energia si el contrato ya tiene uno de energia.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ActualizarCuentaAsync(gasMismoContrato.Id, new ActualizarCuentaServicioRequest(Tipo: TipoServicioPublico.EnergiaElectrica), default));
        var otra = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energía 2", "EPM", "777", null, null, 25), default);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ActualizarCuentaAsync(otra.Id, new ActualizarCuentaServicioRequest(NumeroCuenta: "90012345"), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ActualizarCuentaAsync(otra.Id, new ActualizarCuentaServicioRequest(DiaPago: 32), default));

        // PUT MERGE: solo lo enviado; Limpiar borra un opcional.
        var r = await svc.ActualizarCuentaAsync(c.Id, new ActualizarCuentaServicioRequest(ValorMax: 4_200_000m, DiaPago: 15), default);
        Assert.Equal("EPM", r!.Prestador);
        Assert.Equal(4_200_000m, r.ValorMax);
        r = await svc.ActualizarCuentaAsync(c.Id, new ActualizarCuentaServicioRequest(Limpiar: new[] { "valorMax" }), default);
        Assert.Null(r!.ValorMax);
        Assert.Equal(15, r.DiaPago);

        await CleanupTenantAsync(t);
    }

    [Fact]
    public async Task Evaluar_no_guarda_y_confirmar_reemplaza_el_periodo_y_alerta_una_vez()
    {
        var t = await SeedTenantAsync("[SPX] recibos");
        var svc = Build(t);
        var c = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energía zonas comunes", "EPM",
            "1029384756", null, "kWh", 25, PeriodicidadServicio.Mensual, 15, 3_200_000m, 4_200_000m, 3600m, 4800m), default);

        // Coincide (aunque el recibo traiga la referencia con espacios) y sale de los topes.
        var ev = await svc.EvaluarReciboAsync(Recibo("1029 384 756", 5_297_300m, 5952m), default);
        Assert.Equal(c.Id, ev.CuentaId);
        Assert.Equal(RangoRecibo.Alto, ev.Rango);
        Assert.Equal("oct 2026", ev.PeriodoLabel);
        Assert.False(ev.Duplicado);
        Assert.True(ev.CuadraDesglose);
        Assert.Contains("El valor $5.297.300 supera el máximo de $4.200.000 (+26.1%).", ev.Motivos);
        await using (var ctx = OwnerDb()) Assert.Equal(0, await ctx.RegistrosConsumoServicio.IgnoreQueryFilters().CountAsync(x => x.TenantId == t));

        var reg = await svc.ConfirmarReciboAsync(Recibo("1029384756", 5_297_300m, 5952m) with { CuentaId = c.Id }, default);
        Assert.Equal(OrigenRegistroConsumo.IA, reg.Origen);
        Assert.Equal(2, reg.Conceptos!.Count);
        Assert.Equal(new DateOnly(2026, 11, 15), reg.FechaLimitePago);
        Assert.Equal("Factura.pdf", reg.ArchivoNombre);

        // Mismo periodo: evaluar avisa duplicado; confirmar reemplaza (un solo registro) y NO duplica la alerta.
        var ev2 = await svc.EvaluarReciboAsync(Recibo("1029384756", 5_400_000m, 6000m), default);
        Assert.True(ev2.Duplicado);
        await svc.ConfirmarReciboAsync(Recibo("1029384756", 5_400_000m, 6000m), default);
        await using (var ctx = OwnerDb())
        {
            var regs = await ctx.RegistrosConsumoServicio.IgnoreQueryFilters().Where(x => x.TenantId == t).ToListAsync();
            Assert.Single(regs);
            Assert.Equal(5_400_000m, regs[0].Valor);
            Assert.Equal(2, await ctx.RegistrosConsumoConceptos.IgnoreQueryFilters().CountAsync(x => x.TenantId == t));
            var alertas = await ctx.AlertasCopropiedad.IgnoreQueryFilters().Where(a => a.TenantId == t && a.ModuloOrigenCodigo == "servicios-publicos").ToListAsync();
            Assert.Single(alertas);
            Assert.Equal("Recibo fuera de tope: Energía zonas comunes", alertas[0].Titulo);
            Assert.Equal(SeveridadAlerta.Advertencia, alertas[0].Severidad);
        }

        // +50% sobre el maximo -> Critica (otro periodo, otra alerta).
        await svc.ConfirmarReciboAsync(Recibo("1029384756", 6_400_000m, 4000m, mes: 11), default);
        await using (var ctx = OwnerDb())
            Assert.Contains(await ctx.AlertasCopropiedad.IgnoreQueryFilters().Where(a => a.TenantId == t).ToListAsync(), a => a.Severidad == SeveridadAlerta.Critica);

        var lista = await svc.ListCuentasAsync(default);
        Assert.Equal(RangoRecibo.Alto, lista.Single().Rango);
        Assert.NotNull(lista.Single().ProximoPago);

        await CleanupTenantAsync(t);
    }

    [Fact]
    public async Task Recibo_ajeno_o_de_cuenta_inactiva_no_se_registra_y_es_nuestro_lo_agrega()
    {
        var t = await SeedTenantAsync("[SPX] ajeno");
        var svc = Build(t);
        var inactiva = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Acueducto, "Vieja", "EPM", "5566", null, null, 25), default);
        await svc.ActualizarCuentaAsync(inactiva.Id, new ActualizarCuentaServicioRequest(Activa: false), default);

        var ev = await svc.EvaluarReciboAsync(Recibo("5566", 100_000m), default);
        Assert.Null(ev.CuentaId);
        Assert.True(ev.CuentaInactiva);
        var ajeno = await svc.EvaluarReciboAsync(Recibo("4455667788", 3_800_000m), default);
        Assert.Null(ajeno.CuentaId);
        Assert.False(ajeno.CuentaInactiva);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ConfirmarReciboAsync(Recibo("4455667788", 3_800_000m), default));

        var agregado = await svc.AgregarServicioDesdeReciboAsync(Recibo("4455667788", 3_800_000m), default);
        Assert.NotNull(agregado.CuentaId);
        Assert.Equal(RangoRecibo.Sin, agregado.Rango);   // sin topes todavia
        var nueva = (await svc.ListCuentasAsync(default)).Single(x => x.Id == agregado.CuentaId);
        Assert.Equal("Energía eléctrica - 4455667788", nueva.Alias);
        Assert.Equal(TipoServicioPublico.EnergiaElectrica, nueva.Tipo);
        Assert.Equal(15, nueva.DiaPago);   // dia de la fecha limite del recibo

        await CleanupTenantAsync(t);
    }

    [Fact]
    public async Task Servicios_recibos_y_campos_no_cruzan_entre_copropiedades()
    {
        var tA = await SeedTenantAsync("[SPX] ISO A");
        var tB = await SeedTenantAsync("[SPX] ISO B");
        var a = Build(tA); var b = Build(tB);
        var cA = await a.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Gas, "Gas A", "Vanti", "7788123", null, null, 25), default);
        // La MISMA referencia en otra copropiedad es valida (unica por tenant) y el recibo de A no es de B.
        var cB = await b.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Gas, "Gas B", "Vanti", "7788123", null, null, 25), default);
        Assert.Equal(cB.Id, (await b.EvaluarReciboAsync(Recibo("7788123", 500_000m) with { TipoServicio = "gas" }, default)).CuentaId);
        Assert.Equal(cA.Id, (await a.EvaluarReciboAsync(Recibo("7788123", 500_000m) with { TipoServicio = "gas" }, default)).CuentaId);

        Assert.Null(await b.GetCuentaAsync(cA.Id, default));
        Assert.Null(await b.ActualizarCuentaAsync(cA.Id, new ActualizarCuentaServicioRequest(Alias: "Hackeada"), default));
        Assert.False(await b.EliminarCuentaAsync(cA.Id, default));

        var campo = await a.CrearCampoAsync(new CrearCampoDefinicionRequest("Medidor", TipoCampoTablero.Texto, null, null), default);
        Assert.True(await a.SetValorAsync(cA.Id, campo.Id, "M-1", default));
        Assert.Empty(await b.ListarCamposAsync(default));
        Assert.Empty(await b.ListarValoresAsync(default));
        Assert.False(await b.SetValorAsync(cA.Id, campo.Id, "x", default));

        await CleanupTenantAsync(tA);
        await CleanupTenantAsync(tB);
    }

    [Fact]
    public async Task El_contrato_se_relaciona_con_un_servicio_publico_de_la_copropiedad()
    {
        var tA = await SeedTenantAsync("[SPX] contrato A");
        var tB = await SeedTenantAsync("[SPX] contrato B");
        var cuentaA = await Build(tA).CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Internet, "Internet", "Claro", "3345221", null, null, 25), default);
        var cuentaB = await Build(tB).CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Internet, "Internet B", "Claro", "1", null, null, 25), default);

        var mi = BuildMiCopropiedad(tA);
        var ctr = await mi.CrearContratoAsync(new CrearContratoServicioRequest(TipoServicio.Otros, "Claro", null, null,
            new DateOnly(2026, 1, 1), null, 189_900m, null, CuentaServicioPublicoId: cuentaA.Id), default);
        Assert.Equal(cuentaA.Id, ctr.CuentaServicioPublicoId);

        // Un servicio de OTRA copropiedad se ignora (queda sin vinculo).
        var ctr2 = await mi.CrearContratoAsync(new CrearContratoServicioRequest(TipoServicio.Otros, "Claro 2", null, null,
            new DateOnly(2026, 1, 1), null, null, null, CuentaServicioPublicoId: cuentaB.Id), default);
        Assert.Null(ctr2.CuentaServicioPublicoId);

        // Borrar el servicio deja el contrato sin vinculo (SetNull), no lo borra.
        Assert.True(await Build(tA).EliminarCuentaAsync(cuentaA.Id, default));
        await using (var ctx = OwnerDb())
        {
            var c = await ctx.ContratosServicio.IgnoreQueryFilters().SingleAsync(x => x.Id == ctr.Id);
            Assert.Null(c.CuentaServicioPublicoId);
        }

        await CleanupTenantAsync(tA);
        await CleanupTenantAsync(tB);
    }

    [Fact]
    public async Task El_recibo_original_se_descarga_por_la_app_y_solo_en_su_copropiedad()
    {
        var (t, otro) = (await SeedTenantAsync("[SPX] documento"), await SeedTenantAsync("[SPX] documento B"));
        var blob = new NoopBlobStorage();
        var svc = Build(t, blob);
        var c = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energ\u00eda", "EPM", "5550001", null, "kWh", 25), default);
        string key = $"tenants/{t}/extracciones/a.jpg", ajena = $"tenants/{otro}/extracciones/b.pdf", perdida = $"tenants/{t}/extracciones/c.pdf";
        blob.Guardados[key] = new byte[] { 1, 2, 3 };
        blob.Guardados[ajena] = new byte[] { 9 };
        async Task<RegistroConsumoDto> Con(string? k, string? nombre, int mes) => await svc.ConfirmarReciboAsync(Recibo("5550001", 100_000m, 120m, mes) with { CuentaId = c.Id, ArchivoKey = k, ArchivoNombre = nombre }, default);
        var bueno = await Con(key, @"C:\fotos\recibo octubre.jpg", 10);
        Assert.True(bueno.TieneDocumento);
        var d = (await svc.DocumentoDeRegistroAsync(bueno.Id, default))!;
        Assert.Equal(("recibo octubre.jpg", "image/jpeg", 3), (Path.GetFileName(d.Nombre.Replace('\\', '/')), d.Mime, d.Contenido.Length));
        // El archivo de otra copropiedad (key puesta a mano), el que se perdio y el que nunca se guardo.
        Assert.Null(await svc.DocumentoDeRegistroAsync((await Con(ajena, "b.pdf", 9)).Id, default));
        Assert.Null(await svc.DocumentoDeRegistroAsync((await Con($"tenants/{t}/../{otro}/extracciones/b.pdf", "b.pdf", 8)).Id, default));
        Assert.Null(await svc.DocumentoDeRegistroAsync((await Con(perdida, "c.pdf", 7)).Id, default));
        var sin = await Con(null, null, 6);
        Assert.False(sin.TieneDocumento);
        Assert.Null(await svc.DocumentoDeRegistroAsync(sin.Id, default));
        Assert.Null(await Build(otro, blob).DocumentoDeRegistroAsync(bueno.Id, default));
        await CleanupTenantAsync(t);
        await CleanupTenantAsync(otro);
    }

    [Fact]
    public async Task Eliminar_un_recibo_borra_el_mes_su_desglose_y_su_documento_si_nadie_mas_lo_usa()
    {
        var t = await SeedTenantAsync("[SPX] eliminar recibo");
        var blob = new NoopBlobStorage();
        var svc = Build(t, blob);
        var energia = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energía", "EPM", "5550001", null, "kWh", 25), default);
        var gas = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Gas, "Gas", "Vanti", "5550002", null, "m3", 25), default);

        // Dos meses de energia (cada uno con su documento) y un recibo de gas que COMPARTE el documento de octubre.
        var oct = await svc.ConfirmarReciboAsync(Recibo("5550001", 100_000m, 120m, 10) with { CuentaId = energia.Id, ArchivoKey = "tenants/x/oct.pdf" }, default);
        var sep = await svc.ConfirmarReciboAsync(Recibo("5550001", 90_000m, 110m, 9) with { CuentaId = energia.Id, ArchivoKey = "tenants/x/sep.pdf" }, default);
        await svc.ConfirmarReciboAsync(Recibo("5550002", 40_000m, 20m, 10) with { CuentaId = gas.Id, ArchivoKey = "tenants/x/oct.pdf" }, default);

        // Septiembre: se va el mes, su desglose y su documento; el servicio y octubre quedan.
        Assert.True(await svc.EliminarRegistroAsync(sep.Id, default));
        Assert.Equal(new[] { "tenants/x/sep.pdf" }, blob.Borrados);
        await using (var ctx = OwnerDb())
        {
            Assert.False(await ctx.RegistrosConsumoServicio.IgnoreQueryFilters().AnyAsync(x => x.Id == sep.Id));
            Assert.False(await ctx.RegistrosConsumoConceptos.IgnoreQueryFilters().AnyAsync(x => x.RegistroConsumoId == sep.Id));
            Assert.True(await ctx.RegistrosConsumoServicio.IgnoreQueryFilters().AnyAsync(x => x.Id == oct.Id));
            Assert.True(await ctx.CuentasServicioPublico.IgnoreQueryFilters().AnyAsync(x => x.Id == energia.Id));
        }

        // Octubre: su documento lo usa tambien el gas => NO se borra del storage.
        Assert.True(await svc.EliminarRegistroAsync(oct.Id, default));
        Assert.Equal(new[] { "tenants/x/sep.pdf" }, blob.Borrados);

        // Otra copropiedad no puede borrar un recibo ajeno.
        var tB = await SeedTenantAsync("[SPX] eliminar recibo B");
        var gasOct = (await Build(t).GetCuentaAsync(gas.Id, default))!.Registros.Single();
        Assert.False(await Build(tB).EliminarRegistroAsync(gasOct.Id, default));

        await CleanupTenantAsync(t);
        await CleanupTenantAsync(tB);
    }

    [Fact]
    public async Task Borrar_un_recibo_o_el_servicio_apaga_su_alerta_del_inicio()
    {
        var t = await SeedTenantAsync("[SPX] alertas huerfanas");
        var svc = Build(t);
        var c = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energía", "EPM",
            "5550101", null, "kWh", 25, PeriodicidadServicio.Mensual, 15, 3_000_000m, 4_000_000m, null, null), default);
        await svc.ConfirmarReciboAsync(Recibo("5550101", 5_000_000m, 100m, 10) with { CuentaId = c.Id }, default);
        var nov = await svc.ConfirmarReciboAsync(Recibo("5550101", 5_200_000m, 100m, 11) with { CuentaId = c.Id }, default);

        async Task<List<AlertaCopropiedad>> Alertas()
        {
            await using var ctx = OwnerDb();
            return await ctx.AlertasCopropiedad.IgnoreQueryFilters()
                .Where(a => a.TenantId == t && a.ModuloOrigenCodigo == "servicios-publicos").ToListAsync();
        }
        var antes = await Alertas();
        Assert.Equal(2, antes.Count(a => a.Activa));
        Assert.All(antes, a => Assert.Equal(TipoAlertaDashboard.ServiciosPublicos, a.Tipo));

        // Borrar noviembre apaga SOLO la alerta de noviembre.
        Assert.True(await svc.EliminarRegistroAsync(nov.Id, default));
        var tras = await Alertas();
        Assert.False(tras.Single(a => a.Descripcion.Contains("nov 2026")).Activa);
        Assert.True(tras.Single(a => a.Descripcion.Contains("oct 2026")).Activa);

        // Borrar el servicio apaga las que queden.
        Assert.True(await svc.EliminarCuentaAsync(c.Id, default));
        Assert.DoesNotContain(await Alertas(), a => a.Activa);

        await CleanupTenantAsync(t);
    }

    [Fact]
    public async Task Recibo_de_otro_tipo_se_avisa_y_el_consumo_sale_de_las_lecturas()
    {
        var t = await SeedTenantAsync("[SPX] coherencia");
        var svc = Build(t);
        var energia = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energia", "EMCALI", "133611", null, "kWh", 25), default);

        // Recibo de ASEO con el mismo contrato (EMCALI): el contrato es nuestro pero no hay servicio de aseo -> se ofrece crearlo.
        var aseo = Recibo("133611", 63_186m, 0.19m, 10) with { TipoServicio = "aseo", UnidadMedida = "M3", LecturaAnterior = null, LecturaActual = null, ArchivoKey = "tenants/x/emcali.pdf" };
        var ev = await svc.EvaluarReciboAsync(aseo, default);
        Assert.Null(ev.CuentaId);
        Assert.Equal(TipoServicioPublico.Aseo, ev.FaltaServicioTipo);
        Assert.False(ev.CuentaInactiva);

        // "Crear servicio de aseo": nace con el mismo contrato y el recibo pasa a ser de ese servicio, sin avisos de tipo.
        ev = await svc.AgregarServicioDesdeReciboAsync(aseo, default);
        Assert.NotNull(ev.CuentaId);
        Assert.NotEqual(energia.Id, ev.CuentaId);
        Assert.DoesNotContain(ev.Motivos, m => m.Contains("parece de"));
        var regAseo = await svc.ConfirmarReciboAsync(aseo with { CuentaId = ev.CuentaId }, default);
        Assert.Equal(0.19m, regAseo.Consumo);

        // Otra parte de la MISMA factura (energia) va a la cuenta de energia y comparte el documento.
        var parteEnergia = Recibo("133611", 120_000m, 150m, 10) with { TipoServicio = "energia", ArchivoKey = "tenants/x/emcali.pdf" };
        var evE = await svc.EvaluarReciboAsync(parteEnergia, default);
        Assert.Equal(energia.Id, evE.CuentaId);
        await svc.ConfirmarReciboAsync(parteEnergia with { CuentaId = energia.Id }, default);
        await using (var ctx = OwnerDb())
            Assert.Equal(2, await ctx.RegistrosConsumoServicio.IgnoreQueryFilters().CountAsync(x => x.TenantId == t && x.ArchivoKey == "tenants/x/emcali.pdf"));

        // Recibo de energia sin consumo pero con lecturas: se registra la diferencia.
        var sinConsumo = Recibo("133611", 210_000m, null, 9) with { TipoServicio = "energia", LecturaAnterior = 45_210m, LecturaActual = 45_398m };
        Assert.DoesNotContain((await svc.EvaluarReciboAsync(sinConsumo, default)).Motivos, m => m.Contains("parece de"));
        var reg = await svc.ConfirmarReciboAsync(sinConsumo with { CuentaId = energia.Id }, default);
        Assert.Equal(188m, reg.Consumo);

        await CleanupTenantAsync(t);
    }

    [Fact]
    public async Task Recibo_fuera_de_tope_avisa_en_la_campana_solo_a_los_administradores_y_una_vez()
    {
        var t = await SeedTenantAsync("[SPX] campana");
        Guid admin, consejero, retirado;
        await using (var ctx = OwnerDb())
        {
            Persona P(string n) => new() { Nombres = n, Apellidos = "Prueba", Documento = Guid.NewGuid().ToString("N")[..12] };
            var (a, c, r) = (P("Admin SPX"), P("Consejero SPX"), P("Retirado SPX"));
            ctx.Personas.AddRange(a, c, r);
            ctx.UsuariosTenant.AddRange(
                new UsuarioTenant { TenantId = t, PersonaId = a.Id, Rol = "Administrador", Estado = EstadoUsuarioTenant.Activo },
                new UsuarioTenant { TenantId = t, PersonaId = c.Id, Rol = "Consejero", Estado = EstadoUsuarioTenant.Activo },
                new UsuarioTenant { TenantId = t, PersonaId = r.Id, Rol = "Administrador", Estado = EstadoUsuarioTenant.Inactivo });
            await ctx.SaveChangesAsync();
            (admin, consejero, retirado) = (a.Id, c.Id, r.Id);
        }
        var noti = new FakeNotificacionDispatcher();
        var svc = Build(t, noti: noti);
        var cta = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.EnergiaElectrica, "Energ\u00eda", "EPM",
            "777", null, "kWh", 25, PeriodicidadServicio.Mensual, 15, null, 1_000_000m), default);

        await svc.ConfirmarReciboAsync(Recibo("777", 900_000m, 100m, 9) with { CuentaId = cta.Id }, default);
        Assert.Empty(noti.Enviadas);   // en rango: no avisa

        await svc.ConfirmarReciboAsync(Recibo("777", 1_200_000m, 100m, 10) with { CuentaId = cta.Id }, default);
        var aviso = Assert.Single(noti.Enviadas);
        Assert.Equal(admin, aviso.PersonaDestinatariaId);
        Assert.Equal(CanalNotificacion.InApp, aviso.Canal);
        Assert.Equal("Recibo fuera de tope: Energ\u00eda", aviso.Asunto);
        Assert.Equal("2.17", aviso.ModuloOrigenCodigo);
        Assert.Equal(cta.Id, aviso.EntidadOrigenId);

        // Volver a cargar el mismo mes no repite el aviso.
        await svc.ConfirmarReciboAsync(Recibo("777", 1_300_000m, 100m, 10) with { CuentaId = cta.Id }, default);
        Assert.Single(noti.Enviadas);

        await using (var ctx = OwnerDb())
        {
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM usuarios_tenant WHERE tenant_id = {t}");
            await ctx.Personas.Where(p => p.Id == admin || p.Id == consejero || p.Id == retirado).ExecuteDeleteAsync();
        }
        await CleanupTenantAsync(t);
    }

    [Fact]
    public async Task El_gasto_es_de_un_solo_mes_y_no_mezcla_meses()
    {
        var t = await SeedTenantAsync("[SPX] gasto");
        var svc = Build(t);
        var vacio = await svc.GetResumenAsync(default);
        Assert.Equal(0m, vacio.GastoUltimoMes);
        Assert.Null(vacio.GastoMes);
        async Task<CuentaServicioDto> Cta(TipoServicioPublico tipo, string refe) => await svc.CrearCuentaAsync(
            new CrearCuentaServicioRequest(tipo, "S " + refe, "EPM", refe, null, "kWh", 25, PeriodicidadServicio.Mensual, 15), default);
        var luz = await Cta(TipoServicioPublico.EnergiaElectrica, "1");
        var agua = await Cta(TipoServicioPublico.Acueducto, "2");
        var gas = await Cta(TipoServicioPublico.Gas, "3");
        async Task Reg(Guid id, int mes, decimal v) => await svc.AgregarRegistroAsync(id, new CrearRegistroConsumoRequest(2026, mes, 10m, v, EstadoRegistroConsumo.Confirmado, null), default);
        await Reg(luz.Id, 10, 500m); await Reg(luz.Id, 11, 700m);
        await Reg(agua.Id, 10, 300m);
        await Reg(gas.Id, 11, 100m);

        var r = await svc.GetResumenAsync(default);
        Assert.Equal((2026, 11), (r.GastoAnio, r.GastoMes));
        Assert.Equal(800m, r.GastoUltimoMes);   // luz + gas de noviembre; el agua de octubre no se suma

        await CleanupTenantAsync(t);
    }

    [Fact]
    public async Task La_reclamacion_cambia_de_estado_y_no_cruza_de_copropiedad()
    {
        var t = await SeedTenantAsync("[SPX] recl");
        var otro = await SeedTenantAsync("[SPX] recl otro");
        var svc = Build(t);
        var cta = await svc.CrearCuentaAsync(new CrearCuentaServicioRequest(TipoServicioPublico.Gas, "Gas", "EPM", "9", null, "m3", 25, PeriodicidadServicio.Mensual, 15), default);
        var rc = await svc.AgregarReclamacionAsync(cta.Id, new CrearReclamacionRequest("Cobro excesivo", "R-1", null), default);
        Assert.Equal(EstadoReclamacionServicio.Radicada, rc.Estado);
        Assert.Equal(1, (await svc.GetResumenAsync(default)).ReclamacionesAbiertas);

        Assert.Null(await Build(otro).CambiarEstadoReclamacionAsync(rc.Id, EstadoReclamacionServicio.Resuelta, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CambiarEstadoReclamacionAsync(rc.Id, (EstadoReclamacionServicio)99, default));

        var ok = await svc.CambiarEstadoReclamacionAsync(rc.Id, EstadoReclamacionServicio.Rechazada, default);
        Assert.Equal(EstadoReclamacionServicio.Rechazada, ok!.Estado);
        Assert.Equal(EstadoReclamacionServicio.Rechazada, (await Build(t).GetCuentaAsync(cta.Id, default))!.Reclamaciones.Single().Estado);
        Assert.Equal(0, (await svc.GetResumenAsync(default)).ReclamacionesAbiertas);

        await CleanupTenantAsync(t);
        await CleanupTenantAsync(otro);
    }

    // ---------- helpers ----------
    private IServiciosPublicosService Build(Guid tenantId, NoopBlobStorage? blob = null, FakeNotificacionDispatcher? noti = null)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx))
            .Options;
        return new ServiciosPublicosService(new PropiaDbContext(options, tenantCtx), tenantCtx, blob ?? new NoopBlobStorage(), noti ?? new FakeNotificacionDispatcher());
    }
    private IMiCopropiedadService BuildMiCopropiedad(Guid tenantId)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx))
            .Options;
        var db = new PropiaDbContext(options, tenantCtx);
        var directorio = new Propia.Infrastructure.Directorio.DirectorioService(db, tenantCtx, new NoopBlobStorage());
        return new MiCopropiedadService(db, tenantCtx, new NoopBlobStorage(), new StubSeedUsuarioRolService(), directorio);
    }
    private PropiaDbContext OwnerDb()
    {
        var options = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        return new PropiaDbContext(options, new TenantContext());
    }
    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        await using var ctx = OwnerDb();
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }
    private async Task CleanupTenantAsync(Guid tenantId)
    {
        await using var ctx = OwnerDb();
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM alertas_copropiedad WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM contratos_servicio WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM servicio_publico_campo_valores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM servicio_publico_campo_definiciones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM registros_consumo_conceptos WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM registros_consumo_servicio WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM reclamaciones_servicio WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM cuentas_servicio_publico WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }

    private sealed class NoopBlobStorage : IBlobStorage
    {
        public Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct) => Task.FromResult($"/mem/{key}");
        public List<string> Borrados { get; } = new();
        public Task DeleteAsync(string key, CancellationToken ct) { Borrados.Add(key); return Task.CompletedTask; }
        public string GetPublicUrl(string key) => $"/mem/{key}";
        public string? ResolveUrl(string? storedValueOrKey) => storedValueOrKey;
        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct) => Task.FromResult(Guardados.GetValueOrDefault(key));
        public Dictionary<string, byte[]> Guardados { get; } = new();
    }
}
