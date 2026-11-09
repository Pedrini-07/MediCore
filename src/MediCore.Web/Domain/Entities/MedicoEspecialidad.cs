namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Una especialidad de un médico. Es la tabla intermedia de la relación "muchos a muchos": un médico puede tener varias
/// especialidades y una especialidad la tienen varios médicos. La clave es la pareja (médico, especialidad), así que
/// la misma especialidad no se puede asignar dos veces al mismo médico.
/// </summary>
public class MedicoEspecialidad
{
    public int MedicoId { get; set; }
    public Medico Medico { get; set; } = null!;

    public int EspecialidadId { get; set; }
    public Especialidad Especialidad { get; set; } = null!;
}
