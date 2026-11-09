using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class MedicoConfiguration : IEntityTypeConfiguration<Medico>
{
    public void Configure(EntityTypeBuilder<Medico> builder)
    {
        builder.ToTable("Medicos");

        // Restrict: un usuario no puede borrarse mientras un médico lo use.
        // (Las especialidades del médico se configuran en MedicoEspecialidadConfiguration.)
        builder.HasOne(m => m.Usuario)
            .WithMany()
            .HasForeignKey(m => m.UsuarioId)
            .OnDelete(DeleteBehavior.Restrict);

        // Un usuario es, como máximo, un médico (decisión: vínculo obligatorio y único).
        // Es la segunda línea de defensa: aunque falle la revisión del servicio, la base de datos lo impide.
        builder.HasIndex(m => m.UsuarioId).IsUnique();
    }
}
