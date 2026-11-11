using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class MedicoEspecialidadConfiguration : IEntityTypeConfiguration<MedicoEspecialidad>
{
    public void Configure(EntityTypeBuilder<MedicoEspecialidad> builder)
    {
        builder.ToTable("MedicoEspecialidades");

        // La clave compuesta impide, en la base de datos, repetir la misma especialidad en el mismo médico.
        builder.HasKey(me => new { me.MedicoId, me.EspecialidadId });

        // Si algún día se borra un médico, se van con él sus asignaciones (Cascade). En cambio una especialidad
        // no puede borrarse mientras algún médico la tenga (Restrict).
        builder.HasOne(me => me.Medico)
            .WithMany(m => m.Especialidades)
            .HasForeignKey(me => me.MedicoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(me => me.Especialidad)
            .WithMany()
            .HasForeignKey(me => me.EspecialidadId)
            .OnDelete(DeleteBehavior.Restrict);

        // La clave ya sirve para buscar por médico; este índice sirve para la búsqueda inversa
        // ("¿qué médicos tienen esta especialidad?", usada al desactivar una especialidad y, más adelante, al agendar).
        builder.HasIndex(me => me.EspecialidadId);
    }
}
