using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Citas;

public record NuevaCita(int PacienteId, int MedicoId, DateTime Inicio);

/// <summary>
/// La cita que ocupa un hueco de la agenda, con el nombre del paciente ya armado para mostrarlo.
/// <see cref="ConsultaId"/> es el id de la consulta registrada en esa cita (nulo si todavía no tiene), para enlazar a ella desde la agenda del médico.
/// </summary>
public record CitaDelDia(int Id, int PacienteId, string Paciente, EstadoCita Estado, int? ConsultaId = null);

/// <summary>
/// Una cita con lo que necesitan las pantallas de cancelar y reprogramar. <see cref="Version"/> es la "huella" de la cita tal como se vio
/// (texto): al enviar la acción se devuelve, y si alguien más cambió la cita mientras tanto, la acción se rechaza.
/// <see cref="MotivoNoModificable"/> trae la explicación cuando la cita ya no se puede cancelar ni reprogramar (cancelada, atendida o pasada); es nulo si sí se puede.
/// </summary>
public record DetalleDeCita(
    int Id,
    int PacienteId,
    string Paciente,
    int MedicoId,
    string Medico,
    DateTime Inicio,
    DateTime Fin,
    EstadoCita Estado,
    string Version,
    string? MotivoNoModificable);

/// <summary>
/// Una media hora de la agenda de un médico. <see cref="Cita"/> es nulo cuando el hueco está libre.
/// <see cref="FueraDeHorario"/> marca una cita que ya no cae en el horario semanal actual del médico (se conserva a la vista).
/// </summary>
public record HuecoDeAgenda(DateTime Inicio, DateTime Fin, CitaDelDia? Cita, bool YaPaso, bool FueraDeHorario = false)
{
    public bool Libre => Cita is null;
}

/// <summary>Programación, cancelación y reprogramación de citas (RF-08, RF-09, RF-11), calendario por médico y día (RF-12) y aviso al médico (RF-13). Las escrituras se auditan (RF-34).</summary>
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
    /// La revisión, el guardado y el aviso al médico (RF-13) van en una transacción serializable.
    /// </summary>
    Task<Resultado> ProgramarAsync(NuevaCita datos, string actorId);

    /// <summary>La cita con su "huella" y, si ya no se puede modificar, el motivo. Nulo si no existe.</summary>
    Task<DetalleDeCita?> ObtenerAsync(int citaId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancela una cita (RF-11): queda como Cancelada, libera su horario, se audita y se avisa al médico (RF-13), todo en una transacción.
    /// Solo se cancela una cita Programada que todavía no empieza. <paramref name="version"/> es la <see cref="DetalleDeCita.Version"/>
    /// que vio quien cancela: si la cita cambió después (otra persona la cancelaba o movía a la vez), se rechaza.
    /// </summary>
    Task<Resultado> CancelarAsync(int citaId, string version, string actorId);

    /// <summary>
    /// Mueve la MISMA cita a otro día y hora con el mismo médico (RF-11): el horario anterior queda libre, se audita con el horario
    /// anterior y el nuevo, y se avisa al médico. Sigue las mismas reglas que programar (cuadrícula, no pasado, dentro del horario del
    /// médico, sin empalme) y las de cancelar (solo Programada y que no haya empezado). Mismo uso de <paramref name="version"/>.
    /// </summary>
    Task<Resultado> ReprogramarAsync(int citaId, DateTime nuevoInicio, string version, string actorId);
}
