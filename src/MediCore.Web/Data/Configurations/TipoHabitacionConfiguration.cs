using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class TipoHabitacionConfiguration : IEntityTypeConfiguration<TipoHabitacion>
{
    public const int LongitudMaximaNombre = 50;

    public void Configure(EntityTypeBuilder<TipoHabitacion> builder)
    {
        builder.ToTable("TiposHabitacion", tabla =>
        {
            tabla.HasCheckConstraint("CK_TiposHabitacion_Nombre_NoVacio", "LEN([Nombre]) > 0");
        });

        builder.Property(t => t.Nombre).IsRequired().HasMaxLength(LongitudMaximaNombre);

        // Segunda línea de defensa: aunque falle la revisión del servicio, la base de datos no admite dos tipos con el mismo
        // nombre. SQL Server compara sin distinguir mayúsculas de minúsculas.
        builder.HasIndex(t => t.Nombre).IsUnique();
    }
}
