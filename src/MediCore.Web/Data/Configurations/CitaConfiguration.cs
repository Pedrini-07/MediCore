using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class CitaConfiguration : IEntityTypeConfiguration<Cita>
{
    public void Configure(EntityTypeBuilder<Cita> builder)
    {
        builder.ToTable("Citas", tabla =>
        {
            // La cita debe terminar después de empezar, y el estado debe ser uno de los tres conocidos (RN-01).
            tabla.HasCheckConstraint("CK_Citas_Fin_Mayor", "[Fin] > [Inicio]");
            tabla.HasCheckConstraint("CK_Citas_Estado", "[Estado] IN ('Programada', 'Cancelada', 'Atendida')");
        });

        // Se guardan sin fracciones de segundo (datetime2(0)).
        builder.Property(c => c.Inicio).HasColumnType("datetime2(0)");
        builder.Property(c => c.Fin).HasColumnType("datetime2(0)");
        builder.Property(c => c.FechaCreacion).HasColumnType("datetime2(0)");

        // Texto en vez de número: "Programada" se entiende al leer la tabla; 1 no.
        builder.Property(c => c.Estado).HasConversion<string>().HasMaxLength(20);

        builder.Property(c => c.RowVersion).IsRowVersion();

        // Una cita no se borra con su paciente, su médico ni su creador: ellos tampoco se borran (se dan de baja).
        builder.HasOne(c => c.Paciente).WithMany().HasForeignKey(c => c.PacienteId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(c => c.Medico).WithMany().HasForeignKey(c => c.MedicoId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(c => c.CreadaPor).WithMany().HasForeignKey(c => c.CreadaPorId).OnDelete(DeleteBehavior.Restrict);

        // RN-01, segunda capa de defensa: un médico no puede tener dos citas PROGRAMADAS que empiecen a la misma hora.
        // Como las citas duran lo mismo y empiezan en punto o y media, todo empalme es una cita que empieza a la misma hora;
        // si dos recepcionistas reservan a la vez, la base de datos rechaza a la segunda aunque el servicio no lo haya notado.
        // El filtro deja fuera las canceladas: cancelar una cita libera su horario.
        builder.HasIndex(c => new { c.MedicoId, c.Inicio })
            .IsUnique()
            .HasFilter("[Estado] = 'Programada'")
            .HasDatabaseName("UX_Citas_MedicoId_Inicio_Programada");

        // Para consultar las citas de un paciente (y para revisar si tiene citas futuras antes de darlo de baja).
        builder.HasIndex(c => new { c.PacienteId, c.Inicio });
    }
}
