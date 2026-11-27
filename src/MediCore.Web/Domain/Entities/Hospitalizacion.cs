namespace MediCore.Web.Domain.Entities;

/// <summary>
/// La estancia de un paciente en una cama (RF-18, RF-20). Está <b>activa</b> mientras <see cref="FechaEgreso"/> sea nula.
/// Una cama tiene como máximo una hospitalización activa (RN-03) y un paciente también: ambas reglas las vigilan el servicio
/// y dos índices únicos filtrados de la base de datos. No se borra: el egreso la cierra y la cama queda libre.
/// Las fechas son la hora local del hospital, sin zona horaria.
/// </summary>
public class Hospitalizacion
{
    public int Id { get; set; }

    public int PacienteId { get; set; }
    public Paciente Paciente { get; set; } = null!;

    public int CamaId { get; set; }
    public Cama Cama { get; set; } = null!;

    public DateTime FechaIngreso { get; set; }

    /// <summary>Nula mientras el paciente siga hospitalizado.</summary>
    public DateTime? FechaEgreso { get; set; }

    /// <summary>Versión de la fila: si dos personas registran el egreso a la vez, solo la primera se guarda.</summary>
    public byte[] RowVersion { get; set; } = [];
}
