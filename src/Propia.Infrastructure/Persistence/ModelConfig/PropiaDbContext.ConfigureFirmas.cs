using Microsoft.EntityFrameworkCore;
using Propia.Domain.Entities;

namespace Propia.Infrastructure.Persistence;

// Modulo Firmas (2026-12-16). Clase parcial: conserva acceso a _tenantContext para el HasQueryFilter.
// El bloque RLS (ENABLE + FORCE + policy + GRANT propia_app) va en la migracion AddFirmas; RlsCoverageTests
// lo exige por ser TenantEntity con tenant_id.
public partial class PropiaDbContext
{
    private void ConfigureFirmas(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SolicitudFirma>(b =>
        {
            b.ToTable("solicitudes_firma");
            b.Property(x => x.Codigo).IsRequired().HasMaxLength(30);
            b.Property(x => x.Titulo).IsRequired().HasMaxLength(200);
            b.Property(x => x.TipoDocumento).IsRequired().HasMaxLength(80);
            b.Property(x => x.CreadoPorNombre).IsRequired().HasMaxLength(200);
            b.Property(x => x.Mensaje).HasMaxLength(2000);
            b.Property(x => x.DocumentoNombre).IsRequired().HasMaxLength(260);
            b.Property(x => x.DocumentoKey).IsRequired().HasMaxLength(400);
            b.Property(x => x.DocumentoHash).IsRequired().HasMaxLength(64);
            b.Property(x => x.FirmadoKey).HasMaxLength(400);
            b.Property(x => x.FirmadoHash).HasMaxLength(64);
            b.Property(x => x.MotivoCancelacion).HasMaxLength(500);
            b.Property(x => x.RelacionadoModulo).HasMaxLength(30);
            b.Property(x => x.RelacionadoEtiqueta).HasMaxLength(200);
            b.HasIndex(x => new { x.TenantId, x.Codigo }).IsUnique();
            b.HasIndex(x => new { x.TenantId, x.Estado });
            b.HasIndex(x => new { x.TenantId, x.RelacionadoModulo, x.RelacionadoId });
            b.HasMany(x => x.Firmantes).WithOne(x => x.Solicitud).HasForeignKey(x => x.SolicitudId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Eventos).WithOne(x => x.Solicitud).HasForeignKey(x => x.SolicitudId).OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<FirmanteSolicitud>(b =>
        {
            b.ToTable("firmantes_solicitud");
            b.Property(x => x.Nombre).IsRequired().HasMaxLength(200);
            b.Property(x => x.Email).HasMaxLength(200);
            b.Property(x => x.Rol).IsRequired().HasMaxLength(80);
            b.Property(x => x.Ip).HasMaxLength(60);
            b.Property(x => x.UserAgent).HasMaxLength(400);
            b.Property(x => x.Motivo).HasMaxLength(1000);
            b.Property(x => x.FirmaKey).HasMaxLength(400);
            b.Property(x => x.FirmaTexto).HasMaxLength(200);
            b.Property(x => x.OtpHash).HasMaxLength(64);
            b.Property(x => x.TokenHash).HasMaxLength(64);
            b.HasIndex(x => new { x.SolicitudId, x.Orden });
            b.HasIndex(x => new { x.TenantId, x.PersonaId });
            b.HasIndex(x => x.TokenHash).HasFilter("token_hash IS NOT NULL");
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<EventoFirma>(b =>
        {
            b.ToTable("eventos_firma");
            b.Property(x => x.Quien).IsRequired().HasMaxLength(200);
            b.Property(x => x.Detalle).IsRequired().HasMaxLength(1000);
            b.Property(x => x.Ip).HasMaxLength(60);
            b.HasIndex(x => new { x.SolicitudId, x.Secuencia });
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<FirmaConfiguracion>(b =>
        {
            b.ToTable("firma_configuracion");
            b.HasIndex(x => x.TenantId).IsUnique();
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });
    }
}
