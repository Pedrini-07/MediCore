using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class DiagnosticoConfiguration : IEntityTypeConfiguration<Diagnostico>
{
    public const int LongitudMaximaDescripcion = 200;

    /// <summary>Cuántos diagnósticos se aceptan en una misma consulta. Es un tope del servicio (el documento no fija un número): evita formularios absurdos.</summary>
    public const int MaximoPorConsulta = 10;

    public void Configure(EntityTypeBuilder<Diagnostico> builder)
    {
        builder.ToTable("Diagnosticos", tabla =>
        {
            tabla.HasCheckConstraint("CK_Diagnosticos_Descripcion_NoVacia", "LEN([Descripcion]) > 0");
        });

        builder.Property(d => d.Descripcion).IsRequired().HasMaxLength(LongitudMaximaDescripcion);

        // Un diagnóstico no existe sin su consulta: si algún día se borrara la consulta, se van con ella. (Hoy nada borra consultas.)
        builder.HasOne(d => d.Consulta).WithMany(c => c.Diagnosticos).HasForeignKey(d => d.ConsultaId).OnDelete(DeleteBehavior.Cascade);
    }
}
