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
            tabla.HasCheckConstraint("CK_Habitaciones_Tipo", "[Tipo] IN ('General', 'Individual', 'CuidadosIntensivos')");
        });

        builder.Property(h => h.Codigo).IsRequired().HasMaxLength(LongitudMaximaCodigo);

        // Texto en vez de número: "Individual" se entiende al leer la tabla; 2 no.
        builder.Property(h => h.Tipo).HasConversion<string>().HasMaxLength(30);

        // Segunda línea de defensa: aunque falle la revisión del servicio, la base de datos no admite dos habitaciones con el
        // mismo código. SQL Server compara sin distinguir mayúsculas de minúsculas.
        builder.HasIndex(h => h.Codigo).IsUnique();
    }
}
