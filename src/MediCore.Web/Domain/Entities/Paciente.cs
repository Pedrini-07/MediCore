namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Paciente (RF-04). Todos los datos son ficticios. No se borra: se da de baja con <see cref="Activo"/> = false,
/// porque más adelante las citas, consultas y hospitalizaciones lo referencian.
/// Dos pacientes pueden tener el mismo nombre y fecha de nacimiento (el documento no pide impedirlo): lo único
/// que identifica a un paciente es su <see cref="Id"/>.
/// </summary>
public class Paciente
{
    public int Id { get; set; }

    public string Nombre { get; set; } = string.Empty;

    public string Apellidos { get; set; } = string.Empty;

    /// <summary>Solo fecha (sin hora): se guarda como <c>date</c>. La edad se calcula, no se guarda.</summary>
    public DateOnly FechaNacimiento { get; set; }

    public string Telefono { get; set; } = string.Empty;

    /// <summary>Opcional. Nulo cuando no se capturó.</summary>
    public string? Correo { get; set; }

    public bool Activo { get; set; } = true;
}
