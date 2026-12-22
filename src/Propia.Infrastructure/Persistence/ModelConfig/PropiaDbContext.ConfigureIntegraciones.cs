using Microsoft.EntityFrameworkCore;
using Propia.Domain.Entities;

namespace Propia.Infrastructure.Persistence;

// Integraciones con otros sistemas (Paty Studio, Ola 5). El bloque RLS va en la migracion AddIntegraciones.
public partial class PropiaDbContext
{
    public DbSet<Integracion> Integraciones => Set<Integracion>();
    public DbSet<IntegracionEjecucion> IntegracionEjecuciones => Set<IntegracionEjecucion>();
    public DbSet<IntegracionDominio> IntegracionDominios => Set<IntegracionDominio>();
    public DbSet<PagoPorConfirmar> PagosPorConfirmar => Set<PagoPorConfirmar>();

    private void ConfigureIntegraciones(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Integracion>(b =>
        {
            b.ToTable("integraciones");
            b.Property(x => x.Caso).IsRequired().HasMaxLength(40);
            b.Property(x => x.Nombre).IsRequired().HasMaxLength(120);
            b.Property(x => x.Sistema).IsRequired().HasMaxLength(80);
            b.Property(x => x.Metodo).IsRequired().HasMaxLength(10);
            b.Property(x => x.Url).IsRequired().HasMaxLength(500);
            b.Property(x => x.AuthTipo).IsRequired().HasMaxLength(20);
            b.Property(x => x.AuthCabecera).HasMaxLength(60);
            b.Property(x => x.SecretoCifrado).HasColumnType("text");
            b.Property(x => x.MapeoJson).IsRequired().HasColumnType("text");
            b.Property(x => x.RutaDatos).HasMaxLength(200);
            b.Property(x => x.Estado).IsRequired().HasMaxLength(30);
            b.Property(x => x.PruebaJson).HasColumnType("text");
            b.Property(x => x.MotivoEstado).HasMaxLength(300);
            b.HasIndex(x => new { x.TenantId, x.Estado });
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<IntegracionEjecucion>(b =>
        {
            b.ToTable("integracion_ejecuciones");
            b.Property(x => x.Estado).IsRequired().HasMaxLength(20);
            b.Property(x => x.Detalle).HasMaxLength(500);
            b.HasIndex(x => new { x.IntegracionId, x.CreatedAt });
            b.HasIndex(x => new { x.IntegracionId, x.EntidadId }).IsUnique().HasFilter("entidad_id IS NOT NULL");
            b.HasOne(x => x.Integracion).WithMany().HasForeignKey(x => x.IntegracionId).OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<IntegracionDominio>(b =>
        {
            b.ToTable("integracion_dominios");
            b.Property(x => x.Dominio).IsRequired().HasMaxLength(255);
            b.HasIndex(x => new { x.TenantId, x.Dominio }).IsUnique();
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<PagoPorConfirmar>(b =>
        {
            b.ToTable("pagos_por_confirmar");
            b.Property(x => x.ClaveExterna).IsRequired().HasMaxLength(120);
            b.Property(x => x.Referencia).IsRequired().HasMaxLength(100);
            b.Property(x => x.Descripcion).HasMaxLength(300);
            b.Property(x => x.Valor).HasPrecision(18, 2);
            b.Property(x => x.Estado).IsRequired().HasMaxLength(20);
            b.Property(x => x.Motivo).HasMaxLength(250);
            b.HasIndex(x => new { x.IntegracionId, x.ClaveExterna }).IsUnique();
            b.HasIndex(x => new { x.TenantId, x.Estado });
            b.HasOne(x => x.Integracion).WithMany().HasForeignKey(x => x.IntegracionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.UnidadPrivada).WithMany().HasForeignKey(x => x.UnidadPrivadaId).OnDelete(DeleteBehavior.SetNull);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });
    }
}
