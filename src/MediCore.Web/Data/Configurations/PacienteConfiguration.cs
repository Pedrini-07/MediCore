using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MediCore.Web.Data.Configurations;

public class PacienteConfiguration : IEntityTypeConfiguration<Paciente>
{
    public const int LongitudMaximaNombre = 80;
    public const int LongitudMaximaApellidos = 100;
    public const int LongitudMaximaTelefono = 20;
    public const int LongitudMaximaCorreo = 256;

    /// <summary>Fecha de nacimiento más antigua que se acepta. Debe coincidir con el CHECK de abajo.</summary>
    public static readonly DateOnly FechaNacimientoMinima = new(1900, 1, 1);

    public void Configure(EntityTypeBuilder<Paciente> builder)
    {
        builder.ToTable("Pacientes", tabla =>
        {
            // Segunda línea de defensa (la primera es PacienteService): la base de datos rechaza textos vacíos o solo con
            // espacios (LEN ignora los espacios finales, así que "   " cuenta como vacío) y fechas imposibles.
            // La regla "no puede ser futura" depende de la fecha de hoy, así que solo la puede revisar el servicio.
            tabla.HasCheckConstraint("CK_Pacientes_Nombre_NoVacio", "LEN([Nombre]) > 0");
            tabla.HasCheckConstraint("CK_Pacientes_Apellidos_NoVacio", "LEN([Apellidos]) > 0");
            tabla.HasCheckConstraint("CK_Pacientes_Telefono_NoVacio", "LEN([Telefono]) > 0");
            tabla.HasCheckConstraint("CK_Pacientes_FechaNacimiento_Minima", "[FechaNacimiento] >= '1900-01-01'");
        });

        builder.Property(p => p.Nombre).IsRequired().HasMaxLength(LongitudMaximaNombre);
        builder.Property(p => p.Apellidos).IsRequired().HasMaxLength(LongitudMaximaApellidos);
        builder.Property(p => p.FechaNacimiento).HasColumnType("date");
        builder.Property(p => p.Telefono).IsRequired().HasMaxLength(LongitudMaximaTelefono);
        builder.Property(p => p.Correo).HasMaxLength(LongitudMaximaCorreo); // opcional: sin IsRequired

        // La lista siempre se ordena por apellidos y nombre; este índice evita ordenar toda la tabla en cada consulta (RNF-07).
        // NO es único a propósito: pueden existir homónimos.
        builder.HasIndex(p => new { p.Apellidos, p.Nombre });
    }
}
