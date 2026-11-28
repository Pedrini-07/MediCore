using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class MedicamentoConfiguration : IEntityTypeConfiguration<Medicamento>
{
    public const int LongitudMaximaNombre = 150;

    /// <summary>Tope de unidades en un solo movimiento o como stock mínimo. Evita errores de captura (un cero de más) y que la suma desborde.</summary>
    public const int UnidadesMaximas = 1_000_000;

    public void Configure(EntityTypeBuilder<Medicamento> builder)
    {
        builder.ToTable("Medicamentos", tabla =>
        {
            tabla.HasCheckConstraint("CK_Medicamentos_Nombre_NoVacio", "LEN([Nombre]) > 0");
            tabla.HasCheckConstraint("CK_Medicamentos_StockMinimo", $"[StockMinimo] >= 0 AND [StockMinimo] <= {UnidadesMaximas}");
        });

        builder.Property(m => m.Nombre).IsRequired().HasMaxLength(LongitudMaximaNombre);

        // Segunda línea de defensa: aunque falle la revisión del servicio, la base de datos no admite dos medicamentos con el mismo
        // nombre. SQL Server compara sin distinguir mayúsculas de minúsculas.
        builder.HasIndex(m => m.Nombre).IsUnique();
    }
}
