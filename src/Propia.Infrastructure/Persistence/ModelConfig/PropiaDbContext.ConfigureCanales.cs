using Microsoft.EntityFrameworkCore;
using Propia.Domain.Entities;

namespace Propia.Infrastructure.Persistence;

// Modulo Canales (2026-12-05). Clase parcial: conserva acceso a _tenantContext para el HasQueryFilter.
// El bloque RLS (ENABLE + FORCE + policy + GRANT propia_app) va en la migracion AddCanales; RlsCoverageTests
// lo exige por ser TenantEntity con tenant_id.
public partial class PropiaDbContext
{
    private void ConfigureCanales(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Canal>(b =>
        {
            b.ToTable("canales");
            b.Property(x => x.Nombre).IsRequired().HasMaxLength(160);
            b.Property(x => x.Icono).HasMaxLength(60);
            b.Property(x => x.Fuentes).HasColumnType("jsonb");
            b.HasIndex(x => new { x.TenantId, x.Archivado, x.UltimoMensajeAt });
            b.Property(x => x.AnclaModulo).HasMaxLength(30);
            b.HasIndex(x => new { x.TenantId, x.AnclaModulo, x.AnclaRegistroId });
            b.HasMany(x => x.Miembros).WithOne(x => x.Canal).HasForeignKey(x => x.CanalId).OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<CanalMiembro>(b =>
        {
            b.ToTable("canal_miembros");
            b.Property(x => x.Nombre).IsRequired().HasMaxLength(200);
            b.Property(x => x.Rol).HasMaxLength(120);
            b.Property(x => x.RegistroScope).HasMaxLength(200);
            b.Property(x => x.EntidadTipo).HasMaxLength(20);
            b.Property(x => x.Telefono).HasMaxLength(30);
            b.HasIndex(x => new { x.TenantId, x.Telefono }).HasFilter("telefono IS NOT NULL");
            b.HasIndex(x => new { x.TenantId, x.PersonaId });
            b.HasIndex(x => new { x.CanalId, x.PersonaId }).IsUnique().HasFilter("persona_id IS NOT NULL");
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<CanalLecturaHilo>(b =>
        {
            b.ToTable("canal_lecturas_hilo");
            b.Property(x => x.Hilo).IsRequired().HasMaxLength(120);
            b.HasOne(x => x.Miembro).WithMany().HasForeignKey(x => x.MiembroId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.MiembroId, x.Hilo }).IsUnique();
            b.HasIndex(x => new { x.TenantId, x.CanalId });
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<CanalMensaje>(b =>
        {
            b.ToTable("canal_mensajes");
            b.Property(x => x.Hilo).IsRequired().HasMaxLength(120);
            b.Property(x => x.Texto).IsRequired().HasMaxLength(4000);
            b.Property(x => x.AutorNombre).HasMaxLength(200);
            b.Property(x => x.Icono).HasMaxLength(60);
            b.Property(x => x.ExternalId).HasMaxLength(120);
            b.Property(x => x.EstadoEnvio).HasMaxLength(20);
            b.Property(x => x.EnvioError).HasMaxLength(300);
            b.Property(x => x.PropuestaJson).HasMaxLength(8000);
            b.Property(x => x.PropuestaEstado).HasMaxLength(20);
            b.HasIndex(x => new { x.TenantId, x.ExternalId }).IsUnique().HasFilter("external_id IS NOT NULL");
            b.HasIndex(x => new { x.TenantId, x.EstadoEnvio }).HasFilter("estado_envio = 'pendiente'");
            b.HasOne(x => x.Canal).WithMany().HasForeignKey(x => x.CanalId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.TenantId, x.CanalId, x.Hilo, x.CreatedAt });
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });
    }
}
