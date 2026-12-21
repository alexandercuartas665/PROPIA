using Microsoft.EntityFrameworkCore;
using Propia.Application.Asambleas;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Voto secreto en el salon (hallazgo del manual de Asambleas, 2026-12-21): el administrador no marca la plancha de
/// cada unidad; registra quienes depositaron papeleta y los totales por opcion de la comision escrutadora.
/// </summary>
public partial class AsambleaFlowTests
{
    [Fact]
    public async Task Escrutinio_de_papeletas_suma_al_voto_por_enlace_sin_guardar_la_plancha_de_cada_unidad()
    {
        var tenantId = await SeedTenantAsync("Asam Escrutinio");
        await SeedPersonaConApplicationUser(tenantId);
        var u = await SeedUnidadesAsync(tenantId, 5, coeficientes: new[] { 0.2m, 0.2m, 0.2m, 0.2m, 0.2m });
        var planchas = new[] { "Plancha 1", "Plancha 2" };
        var (svc, sid) = await SesionEnCursoAsync(tenantId, TipoSesion.AsambleaOrdinaria,
            new CrearPuntoRequest(1, "Eleccion del consejo", null, true, TipoMayoria.Simple, 50m, ModalidadVoto.Secreto, null, planchas),
            PuntoReq(2, "Presupuesto"));
        foreach (var x in u) await svc.CheckInParticipanteAsync(sid, new CheckInParticipanteRequest(x, true), Ct);
        await svc.InstalarAsync(sid, new InstalarSesionRequest(u[0], null), Ct);
        var ses = (await svc.GetSesionAsync(sid, Ct))!;
        var duenoU0 = ses.Participantes.First(p => p.UnidadPrivadaId == u[0]).PersonaId;

        var v = await svc.AbrirVotacionAsync(sid, new AbrirVotacionRequest(ses.Puntos[0].Id), Ct);
        // La unidad 0 vota por su enlace (celular): eso si sigue funcionando en secreto.
        Assert.True(await svc.MiVotoAsync(sid, v.Id, duenoU0, u[0], "Plancha 2", Ct));

        // La administracion ya no puede marcar la plancha de una unidad (voto asistido ni bloque).
        var asistido = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.EmitirVotoAsync(v.Id, new EmitirVotoRequest(u[1], "Plancha 1"), Ct));
        Assert.Contains("escrutinio", asistido.Message);
        var bloque = await svc.VotarBloqueAsync(v.Id, new VotarBloqueRequest(new[] { new VotoBloqueItem(u[1], "Plancha 1"), new VotoBloqueItem(u[2], "Plancha 1") }), Ct);
        Assert.Equal(0, bloque.Registrados);
        Assert.Contains("escrutinio", Assert.Single(bloque.Errores));

        EscrutinioOpcionDto T(string o, int n, decimal c) => new(o, n, c);
        // Quien voto por su enlace no deposita papeleta.
        var doble = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrarEscrutinioSalaAsync(v.Id,
            new EscrutinioSalaRequest(new[] { u[0], u[1] }, new[] { T("Plancha 1", 2, 0.4m) }), Ct));
        Assert.Contains("enlace", doble.Message);
        // No cuadra el numero de papeletas.
        var papeletas = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrarEscrutinioSalaAsync(v.Id,
            new EscrutinioSalaRequest(u.Skip(1).ToList(), new[] { T("Plancha 1", 2, 0.4m), T("Plancha 2", 1, 0.2m) }), Ct));
        Assert.Contains("papeletas", papeletas.Message);
        // No cuadra el coeficiente.
        var coef = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrarEscrutinioSalaAsync(v.Id,
            new EscrutinioSalaRequest(u.Skip(1).ToList(), new[] { T("Plancha 1", 3, 0.6m), T("Plancha 2", 1, 0.3m) }), Ct));
        Assert.Contains("coeficiente", coef.Message);

        // Cuadra: 4 papeletas del salon (2 y 2).
        Assert.True(await svc.RegistrarEscrutinioSalaAsync(v.Id,
            new EscrutinioSalaRequest(u.Skip(1).ToList(), new[] { T("Plancha 1", 2, 0.4m), T("Plancha 2", 2, 0.4m) }), Ct));
        var abierta = (await svc.GetSesionAsync(sid, Ct))!.Puntos[0].Votacion!;
        Assert.Equal(5, abierta.Votos.Count);
        Assert.Equal(4, abierta.Votos.Count(x => x.Opcion == OpcionesVotoBase.Papeleta));
        Assert.Equal("", abierta.Votos.Single(x => x.UnidadPrivadaId == u[0]).Opcion);
        Assert.Equal(2, abierta.EscrutinioSala!.Count);

        // Correccion mientras sigue abierta: solo 3 papeletas, todas para la Plancha 1.
        Assert.True(await svc.RegistrarEscrutinioSalaAsync(v.Id,
            new EscrutinioSalaRequest(new[] { u[1], u[2], u[3] }, new[] { T("Plancha 1", 3, 0.6m), T("Plancha 2", 0, 0m) }), Ct));

        var c = await svc.CerrarVotacionAsync(v.Id, new CerrarVotacionRequest(), Ct);
        Assert.Equal(ResultadoVotacion.Elegido, c.ResultadoFinal);
        Assert.Equal("Plancha 1", c.ResultadoOpcion);
        Assert.Equal(60m, c.ResultadoPct);  // 0.6 de 1.0 presente
        Assert.Equal(new[] { ("Plancha 1", 3, 60m), ("Plancha 2", 1, 20m) },
            c.Desglose!.Select(x => (x.Opcion, x.Votos, x.Pct)).ToArray());
        Assert.Equal(4, c.Votos.Count);
        // Cerrada no se corrige.
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrarEscrutinioSalaAsync(v.Id,
            new EscrutinioSalaRequest(new[] { u[4] }, new[] { T("Plancha 2", 1, 0.2m) }), Ct));

        // En la BD ninguna unidad del salon tiene plancha: solo la marca de papeleta.
        await using (var ctx = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext()))
        {
            var votos = await ctx.Votos.IgnoreQueryFilters().Where(x => x.VotacionId == v.Id).ToListAsync();
            Assert.Equal(new[] { u[1], u[2], u[3] }.OrderBy(x => x), votos.Where(x => x.Opcion == OpcionesVotoBase.Papeleta).Select(x => x.UnidadPrivadaId).OrderBy(x => x));
            Assert.Equal("Plancha 2", votos.Single(x => x.UnidadPrivadaId == u[0]).Opcion);
            Assert.All(votos, x => Assert.True(x.EsSecreto));
        }

        // Una votacion publica no usa escrutinio.
        var vp = await svc.AbrirVotacionAsync(sid, new AbrirVotacionRequest(ses.Puntos[1].Id), Ct);
        var publica = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrarEscrutinioSalaAsync(vp.Id,
            new EscrutinioSalaRequest(new[] { u[1] }, new[] { T(OpcionesVotoBase.Si, 1, 0.2m) }), Ct));
        Assert.Contains("secretas", publica.Message);

        await CleanTenant(tenantId);
    }
}
