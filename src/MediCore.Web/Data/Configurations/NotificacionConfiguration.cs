using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class NotificacionConfiguration : IEntityTypeConfiguration<Notificacion>
{
    public void Configure(EntityTypeBuilder<Notificacion> builder)
    {
        builder.ToTable("Notificaciones");
        builder.HasKey(n => n.Id);

        builder.Property(n => n.Tipo).IsRequired().HasMaxLength(50);
        builder.Property(n => n.Mensaje).IsRequired().HasMaxLength(500);
        builder.Property(n => n.Fecha).IsRequired();
        builder.Property(n => n.ClaveDeduplicacion).HasMaxLength(100);
        builder.Property(n => n.EntidadTipo).HasMaxLength(50);
        builder.Property(n => n.EntidadId).HasMaxLength(50);

        builder.HasOne(n => n.UsuarioDestino)
            .WithMany()
            .HasForeignKey(n => n.UsuarioDestinoId)
            .OnDelete(DeleteBehavior.Restrict);

        // RN-06 (segunda línea de defensa): aunque el servicio ya revisa, la base de datos garantiza que
        // no existan dos notificaciones SIN LEER con la misma clave para el mismo usuario.
        // El filtro hace que las ya leídas, o las que no tienen clave, no cuenten para la unicidad.
        builder.HasIndex(n => new { n.UsuarioDestinoId, n.ClaveDeduplicacion })
            .IsUnique()
            .HasFilter("[Leida] = 0 AND [ClaveDeduplicacion] IS NOT NULL")
            .HasDatabaseName("UX_Notificaciones_Destino_Clave_SinLeer");
    }
}
