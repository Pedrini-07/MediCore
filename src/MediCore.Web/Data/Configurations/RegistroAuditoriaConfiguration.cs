using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class RegistroAuditoriaConfiguration : IEntityTypeConfiguration<RegistroAuditoria>
{
    public void Configure(EntityTypeBuilder<RegistroAuditoria> builder)
    {
        builder.ToTable("Auditoria");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.Accion).IsRequired().HasMaxLength(50);
        builder.Property(a => a.Entidad).IsRequired().HasMaxLength(100);
        builder.Property(a => a.EntidadId).HasMaxLength(50);
        builder.Property(a => a.Detalle).HasMaxLength(2000);
        builder.Property(a => a.Fecha).IsRequired();

        // El historial no se borra aunque se borre un usuario (los usuarios, de todos modos, solo se desactivan).
        builder.HasOne(a => a.Usuario)
            .WithMany()
            .HasForeignKey(a => a.UsuarioId)
            .OnDelete(DeleteBehavior.Restrict);

        // Índices para las consultas típicas: "lo más reciente" y "historial de un dato concreto".
        builder.HasIndex(a => a.Fecha);
        builder.HasIndex(a => new { a.Entidad, a.EntidadId });
    }
}
