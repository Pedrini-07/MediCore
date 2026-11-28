using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class LoteConfiguration : IEntityTypeConfiguration<Lote>
{
    public const int LongitudMaximaNumero = 50;

    public void Configure(EntityTypeBuilder<Lote> builder)
    {
        builder.ToTable("Lotes", tabla =>
        {
            tabla.HasCheckConstraint("CK_Lotes_NumeroLote_NoVacio", "LEN([NumeroLote]) > 0");
            tabla.HasCheckConstraint(
                "CK_Lotes_CantidadInicial",
                $"[CantidadInicial] > 0 AND [CantidadInicial] <= {MedicamentoConfiguration.UnidadesMaximas}");
        });

        builder.Property(l => l.NumeroLote).IsRequired().HasMaxLength(LongitudMaximaNumero);
        builder.Property(l => l.FechaCaducidad).HasColumnType("date");

        // Un lote no se borra con su medicamento: el medicamento tampoco se borra (se da de baja).
        builder.HasOne(l => l.Medicamento).WithMany(m => m.Lotes).HasForeignKey(l => l.MedicamentoId).OnDelete(DeleteBehavior.Restrict);

        // Segunda línea de defensa: el mismo número de lote no se repite dentro de un medicamento (en otro medicamento sí puede coincidir).
        builder.HasIndex(l => new { l.MedicamentoId, l.NumeroLote })
            .IsUnique()
            .HasDatabaseName("UX_Lotes_Medicamento_Numero");
    }
}
