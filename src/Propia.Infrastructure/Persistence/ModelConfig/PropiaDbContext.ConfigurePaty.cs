using Microsoft.EntityFrameworkCore;
using Propia.Domain.Entities;

namespace Propia.Infrastructure.Persistence;

// Paty Studio (2026-12-21). El bloque RLS (ENABLE + FORCE + policy + GRANT propia_app) va en la migracion
// AddPatyConversaciones; RlsCoverageTests lo exige. El aislamiento por USUARIO lo aplica AsistentePatyService.
public partial class PropiaDbContext
{
    private void ConfigurePaty(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PatyConversacion>(b =>
        {
            b.ToTable("paty_conversaciones");
            b.Property(x => x.Titulo).IsRequired().HasMaxLength(120);
            b.Property(x => x.Modo).HasMaxLength(20);
            b.Property(x => x.ToolsApagadasJson).HasColumnType("text");
            b.Property(x => x.Modulo).HasMaxLength(60);
            b.HasIndex(x => new { x.TenantId, x.UsuarioId, x.ActividadAt });
            b.HasIndex(x => new { x.TenantId, x.UsuarioId, x.Modulo, x.ActividadAt });
            b.HasMany(x => x.Mensajes).WithOne(x => x.Conversacion).HasForeignKey(x => x.ConversacionId).OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<PatyMensaje>(b =>
        {
            b.ToTable("paty_mensajes");
            b.Property(x => x.Rol).IsRequired().HasMaxLength(20);
            b.Property(x => x.Contenido).IsRequired().HasColumnType("text");
            b.Property(x => x.HerramientasJson).HasColumnType("text");
            b.Property(x => x.PropuestaJson).HasColumnType("text");
            b.HasIndex(x => new { x.ConversacionId, x.Orden });
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<PatyDocumento>(b =>
        {
            b.ToTable("paty_documentos");
            b.Property(x => x.Tipo).IsRequired().HasMaxLength(20);
            b.Property(x => x.Titulo).IsRequired().HasMaxLength(150);
            b.Property(x => x.AccionTexto).HasMaxLength(300);
            b.Property(x => x.AccionUrl).HasMaxLength(300);
            b.HasIndex(x => x.ConversacionId);
            b.HasOne(x => x.Conversacion).WithMany().HasForeignKey(x => x.ConversacionId).OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<PatyDocumentoVersion>(b =>
        {
            b.ToTable("paty_documento_versiones");
            b.Property(x => x.Html).IsRequired().HasColumnType("text");
            b.Property(x => x.Nota).IsRequired().HasMaxLength(80);
            b.HasIndex(x => new { x.DocumentoId, x.N }).IsUnique();
            b.HasOne(x => x.Documento).WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<PatyWidget>(b =>
        {
            b.ToTable("paty_widgets");
            b.Property(x => x.Titulo).IsRequired().HasMaxLength(150);
            b.Property(x => x.Tool).IsRequired().HasMaxLength(80);
            b.Property(x => x.ParametrosJson).IsRequired().HasMaxLength(1000);
            b.Property(x => x.Vista).IsRequired().HasMaxLength(20);
            b.Property(x => x.VersionesJson).IsRequired().HasColumnType("text");
            b.HasIndex(x => new { x.TenantId, x.UsuarioId, x.Fijado });
            b.HasIndex(x => x.ConversacionId);
            b.HasOne(x => x.Conversacion).WithMany().HasForeignKey(x => x.ConversacionId).OnDelete(DeleteBehavior.SetNull);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<PatyMemoria>(b =>
        {
            b.ToTable("paty_memoria");
            b.Property(x => x.Texto).IsRequired().HasMaxLength(300);
            b.HasIndex(x => new { x.TenantId, x.UsuarioId });
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });

        modelBuilder.Entity<PatyAdjunto>(b =>
        {
            b.ToTable("paty_adjuntos");
            b.Property(x => x.Nombre).IsRequired().HasMaxLength(260);
            b.Property(x => x.Texto).HasColumnType("text");
            b.Property(x => x.DatosJson).HasColumnType("text");
            b.Property(x => x.ArchivoKey).HasMaxLength(500);
            b.Property(x => x.ArchivoMime).HasMaxLength(100);
            b.HasIndex(x => x.ConversacionId);
            b.HasOne(x => x.Conversacion).WithMany().HasForeignKey(x => x.ConversacionId).OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(x => _tenantContext.CurrentTenantId == null || x.TenantId == _tenantContext.CurrentTenantId);
        });
    }
}
