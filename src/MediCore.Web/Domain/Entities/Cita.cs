namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Estados de una cita. Son los tres que usa el documento (el dashboard cuenta programadas, atendidas y canceladas, RF-31).
/// En la base de datos se guardan como texto ("Programada"), para que se entiendan al mirar la tabla en SSMS.
/// </summary>
public enum EstadoCita
{
    Programada = 1,
    Cancelada = 2,
    Atendida = 3,
}

/// <summary>
/// Una cita de un paciente con un médico (RF-08). Dura <c>Agenda.MinutosPorCita</c> minutos, así que se guardan inicio y fin.
/// Las fechas son la hora local del hospital (sin zona horaria). No se borra: se cancela, para conservar el historial.
/// </summary>
public class Cita
{
    public int Id { get; set; }

    public int PacienteId { get; set; }
    public Paciente Paciente { get; set; } = null!;

    public int MedicoId { get; set; }
    public Medico Medico { get; set; } = null!;

    public DateTime Inicio { get; set; }
    public DateTime Fin { get; set; }

    public EstadoCita Estado { get; set; } = EstadoCita.Programada;

    public DateTime FechaCreacion { get; set; }

    /// <summary>Quién la programó (siempre alguien de Recepción).</summary>
    public string CreadaPorId { get; set; } = string.Empty;
    public ApplicationUser CreadaPor { get; set; } = null!;

    /// <summary>Versión de la fila: SQL Server la cambia en cada modificación. Sirve para detectar dos ediciones simultáneas de la misma cita (se usa al cancelar y reprogramar).</summary>
    public byte[] RowVersion { get; set; } = [];

    /// <summary>La consulta que se registró en esta cita; nula mientras no se atienda. Como máximo una (RN-02).</summary>
    public Consulta? Consulta { get; set; }
}
