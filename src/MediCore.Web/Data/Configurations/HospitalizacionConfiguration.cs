using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class HospitalizacionConfiguration : IEntityTypeConfiguration<Hospitalizacion>
{
    public void Configure(EntityTypeBuilder<Hospitalizacion> builder)
    {
        builder.ToTable("Hospitalizaciones", tabla =>
        {
            // No se puede egresar a alguien antes de haberlo ingresado.
            tabla.HasCheckConstraint("CK_Hospitalizaciones_Egreso_Despues_Ingreso", "[FechaEgreso] IS NULL OR [FechaEgreso] >= [FechaIngreso]");
        });

        // Se guardan sin fracciones de segundo (datetime2(0)).
        builder.Property(h => h.FechaIngreso).HasColumnType("datetime2(0)");
        builder.Property(h => h.FechaEgreso).HasColumnType("datetime2(0)");

        builder.Property(h => h.RowVersion).IsRowVersion();

        // Una hospitalización no se borra con su paciente ni con su cama: ellos tampoco se borran (se dan de baja).
        builder.HasOne(h => h.Paciente).WithMany().HasForeignKey(h => h.PacienteId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(h => h.Cama).WithMany(c => c.Hospitalizaciones).HasForeignKey(h => h.CamaId).OnDelete(DeleteBehavior.Restrict);

        // RN-03, segunda capa de defensa: una cama no puede tener dos hospitalizaciones ACTIVAS (sin egreso). Si dos personas
        // ocupan la misma cama a la vez, la base de datos rechaza a la segunda aunque el servicio no lo haya notado. El filtro deja
        // fuera las que ya tienen egreso: el egreso libera la cama.
        builder.HasIndex(h => h.CamaId)
            .IsUnique()
            .HasFilter("[FechaEgreso] IS NULL")
            .HasDatabaseName("UX_Hospitalizaciones_CamaId_Activa");

        // Mismo criterio para el paciente: no puede estar hospitalizado en dos camas a la vez (docs/decisiones.md, sección 4).
        builder.HasIndex(h => h.PacienteId)
            .IsUnique()
            .HasFilter("[FechaEgreso] IS NULL")
            .HasDatabaseName("UX_Hospitalizaciones_PacienteId_Activa");
    }
}
