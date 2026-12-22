using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Integraciones;
using Propia.Application.Notificaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Cartera;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Integraciones;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Paty Studio, Ola 5: integraciones. Credencial fuera del modelo, el historial y las respuestas; sin prueba en seco ni
/// Administrador no se activa; solo dominios autorizados y nunca la red interna; los pagos no mueven saldos hasta
/// confirmarlos. PostgreSQL real y un sistema de mentira en localhost.
/// </summary>
public partial class CanalesFlowTests
{
    private const string SecretoPrueba = "valor-inventado-para-la-prueba-01";
    private static readonly HashSet<string> TodosLosCasos = IntegracionesCatalogo.Casos.Select(c => c.Clave).ToHashSet();
    private static IntegracionActor Admin(Guid u) => new(u, true, TodosLosCasos);
    private static IntegracionActor Auxiliar(Guid u, params string[] casos) => new(u, false, casos.ToHashSet());

    [Fact]
    public async Task Integraciones_ciclo_completo_sin_exponer_la_credencial()
    {
        Guid t = await SeedPatyAsync("[INT] ciclo"), otro = await SeedPatyAsync("[INT] ciclo B");
        Guid ana = Guid.NewGuid(), jefe = Guid.NewGuid();
        using var sistema = new SistemaFalso(_ => (200, "[{\"referencia\":\"1\",\"valor\":10,\"fecha\":\"2026-01-05\"}]"));
        try
        {
            // 1. Paty solo deja un borrador, y lo que parezca una clave no llega al modelo ni al historial.
            var svc = Integ(t);
            var bloque = $"Listo.\n[INTEGRACION caso=\"pagos_banco\" nombre=\"Pagos\" sistema=\"Banco X\" url=\"{sistema.Url}\" auth=\"Bearer\" cada=\"5\"]{{\"valor\":\"monto\"}}[/INTEGRACION]";
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest($"Conecta el banco, el token es {SecretoPrueba}"), Ct);
            Assert.DoesNotContain(SecretoPrueba, c.Titulo);
            var ia = new IaPatyFalsa(bloque);
            var conv = PatyInteg(t, ia);
            var r = (await conv.ResponderAsync(ana, Pregunta(c.Id, $"Conecta el banco, el token es {SecretoPrueba}"), "tok", Ct, TodosLosCasos))!;
            Assert.Equal("Listo.", r.Texto);
            var id = r.Integracion!.Id;
            Assert.Contains("pagos_banco", ia.Prompt);
            var guardada = (await conv.ObtenerAsync(ana, c.Id, Ct))!;
            Assert.DoesNotContain(guardada.Mensajes, m => m.Texto.Contains(SecretoPrueba));
            Assert.Contains(guardada.Mensajes, m => m.Texto.Contains(PatyConversaciones.CredencialOculta));
            Assert.Equal(id, guardada.Mensajes[^1].Integracion!.Id);

            // Sin permiso sobre el modulo no se crea nada, aunque el modelo mande el bloque.
            r = (await conv.ResponderAsync(ana, Pregunta(c.Id, "Otra"), "tok", Ct, new[] { IntegracionesCatalogo.PqrsdRadicada }))!;
            Assert.Null(r.Integracion);
            Assert.Contains("No pude armar esa integraci\u00f3n", r.Texto);

            var a = Auxiliar(ana, IntegracionesCatalogo.PagosBanco);
            var d = (await svc.ObtenerAsync(a, id, Ct))!;
            Assert.Equal((IntegracionEstado.Borrador, "monto", "referencia", 60, false), (d.Estado, d.Mapeo["valor"], d.Mapeo["referencia"], d.FrecuenciaMinutos, d.TieneSecreto));

            // 2. La credencial entra por el formulario, queda cifrada y no vuelve a salir.
            d = (await svc.GuardarAsync(a, id, new GuardarIntegracionRequest(Secreto: SecretoPrueba, Mapeo: new Dictionary<string, string> { ["valor"] = "valor" }), Ct))!;
            Assert.True(d.TieneSecreto);
            Assert.DoesNotContain(SecretoPrueba, JsonSerializer.Serialize(d));
            Assert.DoesNotContain(SecretoPrueba, await svc.TextoAbiertaAsync(ana, id, Ct));
            await using (var db = AppDb(t))
                Assert.DoesNotContain(SecretoPrueba, (await db.Integraciones.AsNoTracking().SingleAsync()).SecretoCifrado);

            // 3. Sin dominio autorizado no se llama a nadie; solo el Administrador autoriza.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ProbarAsync(a, id, Ct));
            Assert.False(await svc.AutorizarDominioAsync(a, "localhost", Ct));
            Assert.Empty(sistema.Recibidas);
            Assert.True(await svc.AutorizarDominioAsync(Admin(jefe), "localhost", Ct));

            // 4. Sin prueba no se solicita; sin solicitud no se aprueba; sin ser Administrador, nunca.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SolicitarActivacionAsync(a, id, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AprobarAsync(Admin(jefe), id, Ct));
            d = (await svc.ProbarAsync(a, id, Ct))!;
            Assert.Equal((IntegracionEstado.Probada, true, 1), (d.Estado, d.Prueba!.Ok, d.Prueba.Registros));
            Assert.Equal("Bearer " + SecretoPrueba, Assert.Single(sistema.Recibidas).Cabeceras["Authorization"]);
            Assert.Equal(IntegracionEstado.PendienteAprobacion, (await svc.SolicitarActivacionAsync(a, id, Ct))!.Estado);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AprobarAsync(a, id, Ct));
            Assert.Equal(IntegracionEstado.Activa, (await svc.AprobarAsync(Admin(jefe), id, Ct))!.Estado);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EliminarAsync(a, id, Ct));

            // 5. Cambiar de dominio la devuelve a borrador y borra la credencial: no puede viajar a otro sistema.
            d = (await svc.GuardarAsync(a, id, new GuardarIntegracionRequest(Url: sistema.Url.Replace("localhost", "127.0.0.1")), Ct))!;
            Assert.Equal((IntegracionEstado.Borrador, false, (IntegracionPruebaDto?)null), (d.Estado, d.TieneSecreto, d.Prueba));

            // 6. Nadie mas la ve: otro usuario, sin permiso de Cartera, u otra copropiedad.
            Assert.Null(await svc.ObtenerAsync(Auxiliar(Guid.NewGuid(), IntegracionesCatalogo.PagosBanco), id, Ct));
            Assert.Null(await svc.ObtenerAsync(Auxiliar(ana, IntegracionesCatalogo.PqrsdRadicada), id, Ct));
            Assert.Null(await Integ(otro).ObtenerAsync(Admin(jefe), id, Ct));
            Assert.Empty(await Integ(otro).ListarAsync(Admin(jefe), Ct));
            Assert.True(await svc.EliminarAsync(a, id, Ct));
        }
        finally { await LimpiarIntegAsync(t); await LimpiarIntegAsync(otro); await LimpiarPatyAsync(t, otro); }
    }

    [Fact]
    public async Task Integraciones_los_pagos_quedan_por_confirmar_y_solo_al_confirmar_baja_la_deuda()
    {
        var t = await SeedPatyAsync("[INT] pagos");
        var jefe = Guid.NewGuid();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        var respuesta = JsonSerializer.Serialize(new
        {
            data = new
            {
                movimientos = new object[]
                {
                    new { id = "m1", referencia = "00-101", valor = 150000.50m, fecha = $"{hoy:yyyy-MM-dd}T10:00:00Z", descripcion = "PSE Persona Inventada" },
                    new { id = "m2", referencia = "999", valor = "$ 80.000", fecha = $"{hoy:dd/MM/yyyy}" },
                    new { id = "m3", referencia = "101", valor = "-20000", fecha = $"{hoy:yyyy-MM-dd}" },   // sale de la cuenta: no es un pago
                    new { id = "m4", referencia = "101", valor = "x", fecha = $"{hoy:yyyy-MM-dd}" },
                }
            }
        });
        using var sistema = new SistemaFalso(_ => (200, respuesta));
        try
        {
            Guid u1, u2;
            await using (var db = AppDb(t))
            {
                var a = new UnidadPrivada { TenantId = t, Numero = "101", ReferenciaPago = "101", CoeficientePropiedad = 1 };
                var b = new UnidadPrivada { TenantId = t, Numero = "102", CoeficientePropiedad = 1 };
                var pre = new Presupuesto { TenantId = t, Nombre = "P", VigenciaInicio = new(2026, 1, 1), VigenciaFin = new(2026, 12, 31), Estado = EstadoPresupuesto.EnEjecucion, MontoTotal = 1 };
                db.AddRange(a, b, pre);
                foreach (var mes in new[] { 2, 1 })
                    db.LiquidacionUnidades.Add(new LiquidacionUnidad
                    {
                        TenantId = t, UnidadPrivadaId = a.Id, Monto = 100000, Desglose = "{}", EstadoPago = EstadoPagoLiquidacion.Vencido,
                        Liquidacion = new Liquidacion { TenantId = t, Presupuesto = pre, Periodo = new(2026, mes, 1), Estado = EstadoLiquidacion.Emitida, MontoTotal = 1, SnapshotCalculo = "{}" }
                    });
                await db.SaveChangesAsync();
                (u1, u2) = (a.Id, b.Id);
            }
            var svc = Integ(t);
            var id = await ActivarAsync(svc, jefe, new IntegracionBloque(IntegracionesCatalogo.PagosBanco, "Pagos", "Banco X", sistema.Url, null, "Ninguna", null, "data.movimientos", new Dictionary<string, string>()));

            // La prueba en seco cruzo, pero no guardo pagos ni mostro la descripcion del banco.
            var prueba = (await svc.ObtenerAsync(Admin(jefe), id, Ct))!.Prueba!;
            Assert.Equal((3, 1), (prueba.Registros, prueba.Correctos));
            Assert.DoesNotContain("Persona Inventada", JsonSerializer.Serialize(prueba));
            Assert.Empty(await svc.PagosPorConfirmarAsync(Ct));

            Assert.Equal((0, 2, 0), await svc.ProcesarPendientesAsync(Ct));
            Assert.Equal((0, 0, 0), await svc.ProcesarPendientesAsync(Ct));   // aun no le toca otra vez
            await using (var db = AppDb(t)) await db.Integraciones.ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
            Assert.Equal((0, 0, 0), await svc.ProcesarPendientesAsync(Ct));   // le toco, pero los movimientos ya estaban
            var pagos = await svc.PagosPorConfirmarAsync(Ct);
            Assert.Equal(2, pagos.Count);
            var bueno = pagos.Single(p => p.Unidad == "101");
            var suelto = pagos.Single(p => p.UnidadId is null);
            Assert.Equal((150000.50m, 80000m), (bueno.Valor, suelto.Valor));
            await using (var db = AppDb(t)) { Assert.Empty(await db.PagosCuotas.ToListAsync()); Assert.Empty(await db.DeudaDetalles.ToListAsync()); }

            // Confirmar: primero la cuota mas antigua; dos clics a la vez registran UN pago.
            var intentos = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
            { try { return await Integ(t).ConfirmarPagoAsync(jefe, bueno.Id, null, Ct); } catch (InvalidOperationException) { return null; } }));
            var ok = Assert.Single(intentos.OfType<ConfirmarPagoResultadoDto>());
            Assert.Equal(("101", 150000.50m, 0m, 49999.50m), (ok.Unidad, ok.Aplicado, ok.Excedente, ok.SaldoCapital));
            await using (var db = AppDb(t))
            {
                Assert.Equal(150000.50m, await db.PagosCuotas.SumAsync(p => p.Monto));
                var deudas = await db.DeudaDetalles.AsNoTracking().OrderBy(x => x.Periodo).ToListAsync();
                Assert.Equal(new[] { (0m, EstadoDeudaDetalle.Pagado), (49999.50m, EstadoDeudaDetalle.Parcial) }, deudas.Select(x => (x.CapitalPendiente, x.Estado)).ToArray());
                Assert.Equal(1, await db.LiquidacionUnidades.CountAsync(l => l.EstadoPago == EstadoPagoLiquidacion.Pagado));
            }

            // Sin identificar: hay que elegir la unidad, y tiene que ser de esta copropiedad. Lo que sobra queda como excedente.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ConfirmarPagoAsync(jefe, suelto.Id, null, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ConfirmarPagoAsync(jefe, suelto.Id, Guid.NewGuid(), Ct));
            ok = (await Integ(t).ConfirmarPagoAsync(jefe, suelto.Id, u1, Ct))!;
            Assert.Equal((49999.50m, 30000.50m, 0m), (ok.Aplicado, ok.Excedente, ok.SaldoCapital));
            Assert.False(await svc.DescartarPagoAsync(jefe, suelto.Id, "tarde", Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EliminarAsync(Admin(jefe), id, Ct));   // activa y con pagos
            _ = u2;
        }
        finally { await LimpiarIntegAsync(t); await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task Integraciones_avisa_cada_pqrsd_una_vez_firmada_sin_datos_personales_y_reintenta()
    {
        var t = await SeedPatyAsync("[INT] avisos");
        var jefe = Guid.NewGuid();
        var codigo = 200;
        using var sistema = new SistemaFalso(_ => (codigo, "{}"));
        try
        {
            var svc = Integ(t);
            Guid unidad, categoria;
            var residente = new Persona { Nombres = "Residente", Apellidos = "Inventado" };
            await using (var owner = OwnerDb()) { owner.Personas.Add(residente); await owner.SaveChangesAsync(); }
            _personas.Add(residente.Id);
            await using (var db = AppDb(t))
            {
                var un = new UnidadPrivada { TenantId = t, Numero = "T1-505", CoeficientePropiedad = 1 };
                var cat = new PqrsdCategoria { TenantId = t, Nombre = "General", Activa = true };
                db.AddRange(un, cat);
                await db.SaveChangesAsync();
                (unidad, categoria) = (un.Id, cat.Id);
            }
            async Task<Guid> Radicar(string numero, bool reservada = false)
            {
                await using var db = AppDb(t);
                var e = new PqrsdExpediente
                {
                    TenantId = t, NumeroRadicado = numero, Tipo = TipoPqrsd.Queja, CategoriaId = categoria, RadicadorPersonaId = residente.Id, UnidadPrivadaId = unidad, IdentidadReservada = reservada,
                    Descripcion = "Texto privado de Residente Inventado", FechaVencimiento = new DateOnly(2027, 1, 20),
                };
                db.PqrsdExpedientes.Add(e);
                await db.SaveChangesAsync();
                return e.Id;
            }
            await Radicar("PQ-ANTES");
            var id = await ActivarAsync(svc, jefe, new IntegracionBloque(IntegracionesCatalogo.PqrsdRadicada, "Avisos", "Sistema Y", sistema.Url, "POST", "Hmac", null, null, new Dictionary<string, string> { ["radicado"] = "ticket", ["unidad"] = "apto" }), SecretoPrueba);
            var ejemplo = Assert.Single(sistema.Recibidas);
            Assert.Contains("PRUEBA-0001", ejemplo.Cuerpo);
            Assert.DoesNotContain("PQ-ANTES", ejemplo.Cuerpo);
            sistema.Recibidas.Clear();

            await Radicar("PQ-1");
            await Radicar("PQ-2", reservada: true);
            Assert.Equal((2, 0, 0), await svc.ProcesarPendientesAsync(Ct));
            Assert.Equal((0, 0, 0), await svc.ProcesarPendientesAsync(Ct));   // una sola vez cada una
            Assert.Equal(2, sistema.Recibidas.Count);                          // la de antes de activar no se avisa
            foreach (var x in sistema.Recibidas)
            {
                Assert.Equal("sha256=" + ClienteIntegraciones.Firmar(SecretoPrueba, x.Cabeceras["X-Propia-Fecha"], x.Cuerpo), x.Cabeceras["X-Propia-Firma"]);
                Assert.DoesNotContain("Residente", x.Cuerpo);
                Assert.DoesNotContain("Texto privado", x.Cuerpo);
            }
            Assert.Contains("\"ticket\":\"PQ-1\"", sistema.Recibidas[0].Cuerpo);
            Assert.Contains("\"apto\":\"T1-505\"", sistema.Recibidas[0].Cuerpo);
            Assert.DoesNotContain("vence", sistema.Recibidas[0].Cuerpo);       // no se pidio: no viaja
            Assert.DoesNotContain("T1-505", sistema.Recibidas[1].Cuerpo);      // reserva de identidad

            // Varias entre dos rondas: salen en el orden en que se radicaron.
            sistema.Recibidas.Clear();
            var tanda = Enumerable.Range(10, 8).Select(n => $"PQ-{n}").ToList();
            foreach (var n in tanda) await Radicar(n);
            Assert.Equal((8, 0, 0), await svc.ProcesarPendientesAsync(Ct));
            Assert.Equal(tanda, sistema.Recibidas.Select(x => JsonDocument.Parse(x.Cuerpo).RootElement.GetProperty("datos").GetProperty("ticket").GetString()!).ToList());

            // Caida: se reintenta con espera creciente, con el mismo identificador de entrega; al quinto fallo se rinde.
            sistema.Recibidas.Clear();
            codigo = 500;
            await Radicar("PQ-3");
            for (var n = 1; n <= 5; n++)
            {
                Assert.Equal((0, 0, 1), await svc.ProcesarPendientesAsync(Ct));
                await using var db = AppDb(t);
                var fila = await db.IntegracionEjecuciones.AsNoTracking().SingleAsync(e => e.Correctos == 0 && !e.EsPrueba);
                Assert.Equal((n, n == 5 ? "Error" : "Pendiente"), (fila.Intentos, fila.Estado));
                Assert.DoesNotContain(SecretoPrueba, fila.Detalle);
                await db.IntegracionEjecuciones.Where(e => e.Id == fila.Id && e.Estado == "Pendiente").ExecuteUpdateAsync(s => s.SetProperty(e => e.ProximoIntentoAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
            }
            Assert.Equal(5, sistema.Recibidas.Count);
            Assert.Single(sistema.Recibidas.Select(x => x.Cabeceras["X-Propia-Entrega"]).Distinct());

            // Muchos fallos seguidos: se pausa sola.
            await using (var db = AppDb(t)) await db.Integraciones.ExecuteUpdateAsync(s => s.SetProperty(i => i.FallosSeguidos, 4));
            await Radicar("PQ-4");
            await svc.ProcesarPendientesAsync(Ct);
            await using (var db = AppDb(t)) await db.IntegracionEjecuciones.Where(e => e.Estado == "Pendiente").ExecuteUpdateAsync(s => s.SetProperty(e => e.Intentos, 4).SetProperty(e => e.ProximoIntentoAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
            await svc.ProcesarPendientesAsync(Ct);
            Assert.Equal(IntegracionEstado.Pausada, (await svc.ObtenerAsync(Admin(jefe), id, Ct))!.Estado);
        }
        finally { await LimpiarIntegAsync(t); await LimpiarPatyAsync(t); await CleanupGlobalesAsync(); }
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]   // metadatos de la nube
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:a00:1::1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("2606:4700::1111", true)]
    public void Integraciones_solo_direcciones_publicas(string ip, bool publica) => Assert.Equal(publica, ClienteIntegraciones.EsPublica(IPAddress.Parse(ip)));

    [Fact]
    public async Task Integraciones_no_llama_a_la_red_interna_ni_sigue_redirecciones()
    {
        using var sistema = new SistemaFalso(_ => (302, ""));
        var real = new ClienteIntegraciones(new SecretoFalso(), permitirRedLocal: false);
        foreach (var mala in new[] { "http://ejemplo.test/a", "https://10.0.0.5/a", "https://[::1]/a", "https://u:p@ejemplo.test/a", "https://ejemplo.test/a?token=x1", "ftp://ejemplo.test", "" })
            Assert.NotNull(real.ValidarUrl(mala, out _));
        Assert.Null(real.ValidarUrl("https://api.ejemplo.test/pagos?desde={desde}", out _));
        // El nombre pasa la validacion de texto, pero resuelve a la red interna: se corta al conectar.
        var r = await real.LlamarAsync(new Integracion { Url = "https://localhost:" + new Uri(sistema.Url).Port + "/x", AuthTipo = "Ninguna" }, null, "", Ct);
        Assert.False(r.Ok);
        Assert.Contains("red interna", r.Error);
        Assert.Empty(sistema.Recibidas);
        r = await new ClienteIntegraciones(new SecretoFalso(), permitirRedLocal: true).LlamarAsync(new Integracion { Url = sistema.Url, AuthTipo = "Ninguna" }, null, "", Ct);
        Assert.Equal((false, 302), (r.Ok, r.Codigo));
        Assert.Single(sistema.Recibidas);
    }

    // =============================== ayudas ===============================

    private static async Task<Guid> ActivarAsync(IIntegracionesService svc, Guid jefe, IntegracionBloque b, string? secreto = null)
    {
        var id = (await svc.GuardarBorradorAsync(jefe, null, b, null, Ct)).Id;
        await svc.AutorizarDominioAsync(Admin(jefe), "localhost", Ct);
        if (secreto is not null) await svc.GuardarAsync(Admin(jefe), id, new GuardarIntegracionRequest(Secreto: secreto), Ct);
        Assert.True((await svc.ProbarAsync(Admin(jefe), id, Ct))!.Prueba!.Ok);
        await svc.SolicitarActivacionAsync(Admin(jefe), id, Ct);
        await svc.AprobarAsync(Admin(jefe), id, Ct);
        return id;
    }

    private IntegracionesService Integ(Guid tenant)
    {
        var tc = new TenantContext();
        tc.SetTenant(tenant);
        var db = AppDb(tenant);
        var (noti, ctl) = Falso<INotificacionDispatcher>.Crear();
        ctl.Metodos["EnviarEventoUsuarioAsync"] = _ => Task.CompletedTask;
        return new IntegracionesService(db, tc, new SecretoFalso(), new ClienteIntegraciones(new SecretoFalso(), permitirRedLocal: true),
            new CarteraService(db, tc, new HttpContextAccessor(), noti), noti, NullLogger<IntegracionesService>.Instance);
    }

    private IPatyConversacionesService PatyInteg(Guid tenant, IAiInferenceService ia)
    {
        var tc = new TenantContext();
        tc.SetTenant(tenant);
        return new AsistentePatyService(AppDb(tenant), tc, ia, integraciones: Integ(tenant));
    }

    private async Task LimpiarIntegAsync(Guid t)
    {
        await using var ctx = OwnerDb();
        await ctx.Database.OpenConnectionAsync();
        var tid = t.ToString();
        await ctx.Database.ExecuteSqlAsync($"SELECT set_config('app.tenant_id', {tid}, false)");
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE cartera_historial DISABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM cartera_historial WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE cartera_historial ENABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM pagos_por_confirmar WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM integraciones WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM integracion_dominios WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM pagos_cuotas WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM deuda_detalle WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM cartera_unidades WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM cartera_config WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM estados_cartera_config WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM liquidacion_unidades WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM liquidaciones WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM presupuestos WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM pqrsd_expedientes WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM pqrsd_categorias WHERE tenant_id = {t}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidades_privadas WHERE tenant_id = {t}");
    }

    private sealed class SecretoFalso : ISecretProtector
    {
        public string Protect(string plaintext) => "v1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext));
        public string Unprotect(string ciphertext) => Encoding.UTF8.GetString(Convert.FromBase64String(ciphertext[3..]));
    }

    /// <summary>El "otro sistema": anota lo que recibe y contesta lo que diga la prueba.</summary>
    private sealed class SistemaFalso : IDisposable
    {
        public sealed record Peticion(string Cuerpo, Dictionary<string, string> Cabeceras);
        private readonly HttpListener _l = new();
        public string Url { get; }
        public List<Peticion> Recibidas { get; } = new();

        public SistemaFalso(Func<Peticion, (int Codigo, string Cuerpo)> responder)
        {
            var s = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            s.Start();
            var puerto = ((IPEndPoint)s.LocalEndpoint).Port;
            s.Stop();
            Url = $"http://localhost:{puerto}/api";
            _l.Prefixes.Add($"http://localhost:{puerto}/");
            _l.Start();
            _ = Task.Run(async () =>
            {
                while (_l.IsListening)
                {
                    HttpListenerContext c;
                    try { c = await _l.GetContextAsync(); } catch (Exception) { return; }
                    using var lector = new StreamReader(c.Request.InputStream, Encoding.UTF8);
                    var p = new Peticion(await lector.ReadToEndAsync(), c.Request.Headers.AllKeys.OfType<string>().ToDictionary(k => k, k => c.Request.Headers[k]!, StringComparer.OrdinalIgnoreCase));
                    Recibidas.Add(p);
                    var (codigo, cuerpo) = responder(p);
                    c.Response.StatusCode = codigo;
                    if (codigo == 302) c.Response.Headers["Location"] = Url + "/otra";
                    await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(cuerpo));
                    c.Response.Close();
                }
            });
        }

        public void Dispose() => ((IDisposable)_l).Dispose();
    }
}
