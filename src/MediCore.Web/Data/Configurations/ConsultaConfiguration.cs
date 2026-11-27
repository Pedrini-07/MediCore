using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class ConsultaConfiguration : IEntityTypeConfiguration<Consulta>
{
    public const int LongitudMaximaNotas = 2000;

    public void Configure(EntityTypeBuilder<Consulta> builder)
    {
        builder.ToTable("Consultas", tabla =>
        {
            // Segunda línea de defensa (la primera es ConsultaService): las notas no pueden quedar vacías.
            tabla.HasCheckConstraint("CK_Consultas_Notas_NoVacias", "LEN([Notas]) > 0");
        });

        builder.Property(c => c.Notas).IsRequired().HasMaxLength(LongitudMaximaNotas);
        builder.Property(c => c.FechaRegistro).HasColumnType("datetime2(0)");

        // Una consulta no se borra con su cita (las citas no se borran: se cancelan).
        builder.HasOne(c => c.Cita).WithOne(c => c.Consulta).HasForeignKey<Consulta>(c => c.CitaId).OnDelete(DeleteBehavior.Restrict);

        // RN-02, segunda capa de defensa: una cita tiene como máximo una consulta. Si dos registros de la misma cita llegan a la vez,
        // la base de datos rechaza al segundo aunque el servicio no lo haya notado.
        builder.HasIndex(c => c.CitaId).IsUnique().HasDatabaseName("UX_Consultas_CitaId");
    }
}
