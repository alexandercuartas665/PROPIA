using Microsoft.EntityFrameworkCore;
using Npgsql;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Si la base no responde a tiempo, el usuario lee el aviso en espanol y no el de la libreria.</summary>
[Collection(nameof(PostgresCollection))]
public class EstrategiaSinReintentoTests
{
    private readonly PostgresFixture _fx;
    public EstrategiaSinReintentoTests(PostgresFixture fx) => _fx = fx;

    [Fact]
    public async Task Tabla_bloqueada_al_consultar_y_al_guardar_avisa_en_espanol_y_no_guarda()
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.OwnerConnectionString, n => n.CommandTimeout(1).ExecutionStrategy(d => new EstrategiaSinReintento(d))).Options;
        var fecha = new DateOnly(1999, 1, 2);
        await using (var con = new NpgsqlConnection(_fx.OwnerConnectionString))
        {
            await con.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand("LOCK TABLE festivos_colombianos IN ACCESS EXCLUSIVE MODE", con, tx)) await cmd.ExecuteNonQueryAsync();

            await using var db = new PropiaDbContext(opts, new TenantContext());
            var leer = await Assert.ThrowsAsync<InvalidOperationException>(() => db.FestivosColombianos.AsNoTracking().ToListAsync());
            Assert.Equal(EstrategiaSinReintento.Mensaje, leer.Message);
            db.FestivosColombianos.Add(new Propia.Domain.Entities.FestivoColombiano { Fecha = fecha, Descripcion = "Prueba" });
            var guardar = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Equal(EstrategiaSinReintento.Mensaje, guardar.Message);
            await tx.RollbackAsync();
        }
        await using var db2 = new PropiaDbContext(opts, new TenantContext());
        Assert.False(await db2.FestivosColombianos.AnyAsync(x => x.Fecha == fecha));
        // Lo que no es demora sigue llegando con su tipo: el indice repetido lo reconocen otros servicios.
        await Assert.ThrowsAsync<PostgresException>(() => db2.Database.ExecuteSqlRawAsync("SELECT 1/0"));
    }
}
