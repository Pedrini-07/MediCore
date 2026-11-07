using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class EspecialidadConfiguration : IEntityTypeConfiguration<Especialidad>
{
    public const int LongitudMaximaNombre = 100;

    public void Configure(EntityTypeBuilder<Especialidad> builder)
    {
        builder.ToTable("Especialidades");

        builder.Property(e => e.Nombre).IsRequired().HasMaxLength(LongitudMaximaNombre);

        // Segunda línea de defensa: aunque falle la validación del servicio, la base de datos no admite dos
        // especialidades con el mismo nombre. SQL Server compara sin distinguir mayúsculas de minúsculas.
        builder.HasIndex(e => e.Nombre).IsUnique();
    }
}
