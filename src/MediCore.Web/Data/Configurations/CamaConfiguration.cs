using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class CamaConfiguration : IEntityTypeConfiguration<Cama>
{
    public const int LongitudMaximaCodigo = 20;

    public void Configure(EntityTypeBuilder<Cama> builder)
    {
        builder.ToTable("Camas", tabla =>
        {
            tabla.HasCheckConstraint("CK_Camas_Codigo_NoVacio", "LEN([Codigo]) > 0");
        });

        builder.Property(c => c.Codigo).IsRequired().HasMaxLength(LongitudMaximaCodigo);

        // Una cama no se borra con su habitación: las habitaciones se dan de baja, no se eliminan.
        builder.HasOne(c => c.Habitacion)
            .WithMany(h => h.Camas)
            .HasForeignKey(c => c.HabitacionId)
            .OnDelete(DeleteBehavior.Restrict);

        // Dentro de una habitación no se repite el código de cama (la "A" puede existir en habitaciones distintas).
        builder.HasIndex(c => new { c.HabitacionId, c.Codigo })
            .IsUnique()
            .HasDatabaseName("UX_Camas_HabitacionId_Codigo");
    }
}
