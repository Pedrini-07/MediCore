namespace MediCore.Web.Domain.Entities;

/// <summary>
/// La atención que un médico dio en una cita (RF-14). Una cita tiene como máximo UNA consulta (RN-02): lo garantiza el servicio y,
/// como segunda defensa, un índice único sobre <see cref="CitaId"/>. Al registrarla, la cita pasa a Atendida.
/// En esta versión una consulta no se edita ni se borra una vez registrada. Todos los datos son ficticios.
/// </summary>
public class Consulta
{
    public int Id { get; set; }

    public int CitaId { get; set; }
    public Cita Cita { get; set; } = null!;

    /// <summary>Notas de la atención, texto libre (con saltos de línea). Obligatorias.</summary>
    public string Notas { get; set; } = string.Empty;

    /// <summary>Cuándo se capturó la consulta. Puede ser después de la hora de la cita (se permite registrarla el mismo día o días después).</summary>
    public DateTime FechaRegistro { get; set; }

    /// <summary>Uno o varios diagnósticos de prueba (RF-15); una consulta siempre tiene al menos uno (lo exige el servicio).</summary>
    public List<Diagnostico> Diagnosticos { get; set; } = [];
}

/// <summary>Un diagnóstico de prueba de una consulta (RF-15): solo texto, sin catálogo de códigos en la versión 1.</summary>
public class Diagnostico
{
    public int Id { get; set; }

    public int ConsultaId { get; set; }
    public Consulta Consulta { get; set; } = null!;

    public string Descripcion { get; set; } = string.Empty;
}
