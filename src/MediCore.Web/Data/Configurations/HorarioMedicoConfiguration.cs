using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class HorarioMedicoConfiguration : IEntityTypeConfiguration<HorarioMedico>
{
    public void Configure(EntityTypeBuilder<HorarioMedico> builder)
    {
        builder.ToTable("HorariosMedico", tabla =>
        {
            // El bloque debe terminar después de empezar, y el día debe ser un valor válido de DayOfWeek (0 = domingo ... 6 = sábado).
            tabla.HasCheckConstraint("CK_HorariosMedico_HoraFin_Mayor", "[HoraFin] > [HoraInicio]");
            tabla.HasCheckConstraint("CK_HorariosMedico_DiaSemana", "[DiaSemana] BETWEEN 0 AND 6");
        });

        // Las horas se guardan con precisión de segundos (time(0)): no hacen falta fracciones.
        builder.Property(h => h.HoraInicio).HasColumnType("time(0)");
        builder.Property(h => h.HoraFin).HasColumnType("time(0)");

        // Los horarios no tienen sentido sin su médico.
        builder.HasOne(h => h.Medico)
            .WithMany(m => m.Horarios)
            .HasForeignKey(h => h.MedicoId)
            .OnDelete(DeleteBehavior.Cascade);

        // Dos bloques del mismo médico y día que empiezan a la misma hora siempre se empalman: la base de datos lo impide.
        // (El resto de los empalmes los revisa HorarioMedicoService.)
        builder.HasIndex(h => new { h.MedicoId, h.DiaSemana, h.HoraInicio }).IsUnique();
    }
}
