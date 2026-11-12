using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Citas;

public record NuevaCita(int PacienteId, int MedicoId, DateTime Inicio);

/// <summary>La cita que ocupa un hueco de la agenda, con el nombre del paciente ya armado para mostrarlo.</summary>
public record CitaDelDia(int Id, int PacienteId, string Paciente, EstadoCita Estado);

/// <summary>
/// Una media hora de la agenda de un médico. <see cref="Cita"/> es nulo cuando el hueco está libre.
/// <see cref="FueraDeHorario"/> marca una cita que ya no cae en el horario semanal actual del médico (se conserva a la vista).
/// </summary>
public record HuecoDeAgenda(DateTime Inicio, DateTime Fin, CitaDelDia? Cita, bool YaPaso, bool FueraDeHorario = false)
{
    public bool Libre => Cita is null;
}

/// <summary>Programación de citas (RF-08, RF-09) y calendario por médico y día (RF-12). Las escrituras se auditan (RF-34).</summary>
public interface ICitaService
{
    /// <summary>
    /// Los huecos de media hora del médico en ese día, de la mañana a la tarde, según su horario semanal, con la cita que
    /// ocupa cada uno (si la hay). Las citas canceladas no aparecen: su hueco queda libre. Vacío si ese día no atiende.
    /// </summary>
    Task<IReadOnlyList<HuecoDeAgenda>> ObtenerAgendaAsync(int medicoId, DateOnly fecha, CancellationToken cancellationToken = default);

    /// <summary>
    /// Programa una cita (RN-01). Falla si: la hora no es en punto o y media, ya pasó, el paciente o el médico no existen o no están
    /// disponibles, la cita no cae dentro de un bloque del horario del médico, o se empalma con otra cita de ese médico.
    /// La revisión y el guardado van en una transacción serializable.
    /// </summary>
    Task<Resultado> ProgramarAsync(NuevaCita datos, string actorId);
}
