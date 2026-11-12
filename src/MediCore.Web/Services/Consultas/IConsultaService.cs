using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Consultas;

/// <summary>Lo que el médico captura en el formulario. <paramref name="Diagnosticos"/> trae las cajas tal cual (las vacías se ignoran).</summary>
public record NuevaConsulta(int CitaId, string? Notas, IReadOnlyCollection<string?> Diagnosticos);

/// <summary>
/// La cita sobre la que se va a registrar una consulta, con lo que la pantalla necesita mostrar. <see cref="MotivoNoRegistrable"/> trae la
/// explicación cuando la consulta ya no se puede (o todavía no se puede) registrar; es nulo si sí se puede.
/// <see cref="Edad"/> es la edad del paciente el día de la cita.
/// </summary>
public record CitaParaConsulta(
    int CitaId,
    int PacienteId,
    string Paciente,
    int Edad,
    DateTime Inicio,
    EstadoCita Estado,
    string? MotivoNoRegistrable)
{
    public bool SePuedeRegistrar => MotivoNoRegistrable is null;
}

/// <summary>Una fila de "Mis consultas".</summary>
public record ResumenDeConsulta(
    int Id,
    int CitaId,
    string Paciente,
    DateTime FechaCita,
    DateTime FechaRegistro,
    IReadOnlyList<string> Diagnosticos);

/// <summary>Una consulta completa, con sus notas y diagnósticos (RF-14, RF-15).</summary>
public record DetalleDeConsulta(
    int Id,
    int CitaId,
    int PacienteId,
    string Paciente,
    int Edad,
    string Medico,
    DateTime FechaCita,
    DateTime FechaRegistro,
    string Notas,
    IReadOnlyList<string> Diagnosticos);

/// <summary>
/// Registro y consulta de consultas médicas (RF-14, RF-15, RF-16, CU-06). Cada método recibe el id del USUARIO que tiene la sesión
/// abierta y solo trabaja con las citas y consultas de SU perfil de médico: una consulta ajena se trata como inexistente (RF-16).
/// El registro se audita (RF-34), sin guardar el contenido clínico en la auditoría (RNF-03).
/// </summary>
public interface IConsultaService
{
    /// <summary>
    /// La cita (solo si es del médico indicado) con el motivo por el que no se puede registrar su consulta, si lo hay.
    /// Nulo si la cita no existe o es de otro médico: no se distingue, para no revelar que existe.
    /// </summary>
    Task<CitaParaConsulta?> ObtenerParaRegistrarAsync(int citaId, string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registra la consulta de una cita (RF-14) con sus diagnósticos (RF-15). Falla si: faltan notas o diagnósticos o pasan los largos permitidos,
    /// la cita no es de este médico, su perfil está dado de baja, la cita está cancelada o ya tiene consulta (RN-02), o todavía no llega
    /// el día de la cita (se puede registrar el mismo día aunque la hora ya pasó, o días después). Todo (consulta, diagnósticos, cita
    /// Atendida y auditoría) va en una sola transacción (RNF-05); si dos intentos chocan, solo uno gana.
    /// </summary>
    Task<Resultado> RegistrarAsync(NuevaConsulta datos, string usuarioId);

    /// <summary>La consulta completa, solo si es de una cita de este médico (RF-16). Nulo si no existe o es ajena.</summary>
    Task<DetalleDeConsulta?> ObtenerAsync(int consultaId, string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Las consultas de este médico, de la cita más reciente a la más antigua, paginadas (RNF-06). <paramref name="busqueda"/> filtra por
    /// nombre del paciente.
    /// </summary>
    Task<Paginado<ResumenDeConsulta>> ListarAsync(
        string usuarioId, string? busqueda, int pagina, CancellationToken cancellationToken = default);
}
