using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class HabitacionConfiguration : IEntityTypeConfiguration<Habitacion>
{
    public const int LongitudMaximaCodigo = 20;

    public void Configure(EntityTypeBuilder<Habitacion> builder)
    {
        builder.ToTable("Habitaciones", tabla =>
        {
            tabla.HasCheckConstraint("CK_Habitaciones_Codigo_NoVacio", "LEN([Codigo]) > 0");
        });

        builder.Property(h => h.Codigo).IsRequired().HasMaxLength(LongitudMaximaCodigo);

        // El tipo es una tabla aparte (TiposHabitacion), no un texto repetido en cada fila (decisión T-49). Restrict: un tipo con
        // habitaciones no se puede borrar de la base de datos; en la aplicación solo se da de baja.
        builder.HasOne(h => h.Tipo)
            .WithMany(t => t.Habitaciones)
            .HasForeignKey(h => h.TipoHabitacionId)
            .OnDelete(DeleteBehavior.Restrict);

        // Segunda línea de defensa: aunque falle la revisión del servicio, la base de datos no admite dos habitaciones con el
        // mismo código. SQL Server compara sin distinguir mayúsculas de minúsculas.
        builder.HasIndex(h => h.Codigo).IsUnique();
    }
}
