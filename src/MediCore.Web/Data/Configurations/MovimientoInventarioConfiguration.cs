using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class MovimientoInventarioConfiguration : IEntityTypeConfiguration<MovimientoInventario>
{
    public const int LongitudMaximaObservacion = 300;

    public void Configure(EntityTypeBuilder<MovimientoInventario> builder)
    {
        builder.ToTable("MovimientosInventario", tabla =>
        {
            tabla.HasCheckConstraint("CK_Movimientos_Tipo", "[Tipo] IN ('Entrada', 'Salida', 'Ajuste')");

            // El signo debe coincidir con la clase de movimiento: una entrada suma, una salida resta y un ajuste puede ser cualquiera
            // (pero nunca cero). Así, ni un error de programación puede guardar, por ejemplo, una "salida" que en realidad suma stock.
            tabla.HasCheckConstraint(
                "CK_Movimientos_Cantidad_Signo",
                "([Tipo] = 'Entrada' AND [Cantidad] > 0) OR ([Tipo] = 'Salida' AND [Cantidad] < 0) OR ([Tipo] = 'Ajuste' AND [Cantidad] <> 0)");

            tabla.HasCheckConstraint(
                "CK_Movimientos_Cantidad_Maxima",
                $"[Cantidad] >= -{MedicamentoConfiguration.UnidadesMaximas} AND [Cantidad] <= {MedicamentoConfiguration.UnidadesMaximas}");

            // Un ajuste siempre se justifica (decisión T-39).
            tabla.HasCheckConstraint(
                "CK_Movimientos_Ajuste_Con_Motivo",
                "[Tipo] <> 'Ajuste' OR ([Observacion] IS NOT NULL AND LEN([Observacion]) > 0)");
        });

        // Texto en vez de número: "Salida" se entiende al leer la tabla; 2 no.
        builder.Property(m => m.Tipo).HasConversion<string>().HasMaxLength(20);

        // Se guardan sin fracciones de segundo (datetime2(0)).
        builder.Property(m => m.Fecha).HasColumnType("datetime2(0)");
        builder.Property(m => m.Observacion).HasMaxLength(LongitudMaximaObservacion);

        // Los movimientos son historial: no se borran con su lote ni con su usuario (los usuarios se dan de baja, no se borran).
        builder.HasOne(m => m.Lote).WithMany(l => l.Movimientos).HasForeignKey(m => m.LoteId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Usuario).WithMany().HasForeignKey(m => m.UsuarioId).OnDelete(DeleteBehavior.Restrict);

        // Este índice (que además hace de índice de la llave foránea LoteId) hace dos cosas. Acelera la suma de existencias de un lote:
        // incluye Cantidad, así la suma se lee del propio índice. Y, bajo una transacción Serializable, es lo que bloquea el rango
        // "los movimientos de este lote" para que dos salidas simultáneas no se pisen (RN-04).
        builder.HasIndex(m => new { m.LoteId, m.Fecha }).IncludeProperties(m => m.Cantidad);
    }
}
