namespace MediCore.Web.Domain.Entities;

/// <summary>
/// La atención que un médico dio en una cita (RF-14). Una cita tiene como máximo UNA consulta (RN-02): lo garantiza el servicio y,
/// como segunda defensa, un índice único sobre <see cref="CitaId"/>. Al registrarla, la cita pasa a Atendida.
/// Las notas de una consulta no se editan ni se borran una vez registrada; sus diagnósticos sí se pueden agregar, editar y retirar
/// (T-51). Todos los datos son ficticios.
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

    /// <summary>
    /// Los diagnósticos de prueba de la consulta (RF-15), activos y retirados. Una consulta siempre tiene al menos UNO ACTIVO y como máximo
    /// diez activos (lo exige el servicio); los retirados no cuentan para esos límites.
    /// </summary>
    public List<Diagnostico> Diagnosticos { get; set; } = [];
}

/// <summary>
/// Un diagnóstico de prueba de una consulta (RF-15): solo texto, sin catálogo de códigos en la versión 1. El médico lo puede editar y
/// retirar (T-51). Retirar es una baja lógica: la fila se conserva con <see cref="Activo"/> en falso y deja de contar.
/// </summary>
public class Diagnostico
{
    public int Id { get; set; }

    public int ConsultaId { get; set; }
    public Consulta Consulta { get; set; } = null!;

    public string Descripcion { get; set; } = string.Empty;

    /// <summary>Falso cuando el médico lo retiró. Un diagnóstico retirado se sigue viendo (aparte), pero no cuenta ni se edita.</summary>
    public bool Activo { get; set; } = true;
}
