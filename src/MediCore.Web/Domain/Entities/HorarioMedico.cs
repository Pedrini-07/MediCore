namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Un bloque de atención semanal de un médico (RF-07), por ejemplo "lunes de 08:00 a 12:00".
/// Un médico puede tener varios bloques el mismo día, siempre que no se empalmen.
/// </summary>
public class HorarioMedico
{
    public int Id { get; set; }

    public int MedicoId { get; set; }
    public Medico Medico { get; set; } = null!;

    public DayOfWeek DiaSemana { get; set; }

    public TimeOnly HoraInicio { get; set; }

    public TimeOnly HoraFin { get; set; }
}
