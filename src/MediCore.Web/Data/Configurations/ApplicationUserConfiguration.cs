using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public const int LongitudMaximaNombreCompleto = 150;

    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        // RNF-04: los campos obligatorios y sus longitudes se definen con precisión.
        builder.Property(u => u.NombreCompleto).IsRequired().HasMaxLength(LongitudMaximaNombreCompleto);
    }
}
