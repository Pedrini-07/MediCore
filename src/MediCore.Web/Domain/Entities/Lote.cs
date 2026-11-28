namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Un lote de un medicamento (RF-23): un grupo de unidades que llegaron juntas y caducan el mismo día. El stock se controla POR LOTE (RN-04).
/// Un lote no se edita ni se borra (decisión T-39): si se capturó mal, se descarta con un ajuste negativo, que queda auditado, y se registra el correcto.
/// Al crearlo se genera su primer movimiento de entrada por <see cref="CantidadInicial"/>; las existencias salen de sumar sus movimientos.
/// </summary>
public class Lote
{
    public int Id { get; set; }

    public int MedicamentoId { get; set; }
    public Medicamento Medicamento { get; set; } = null!;

    /// <summary>El número impreso en el empaque. Único dentro del mismo medicamento.</summary>
    public string NumeroLote { get; set; } = string.Empty;

    /// <summary>
    /// Último día en que el lote se puede usar: está vigente HASTA el final de esta fecha y vencido desde el día siguiente (decisión T-39).
    /// Solo fecha, sin hora: se guarda como <c>date</c>.
    /// </summary>
    public DateOnly FechaCaducidad { get; set; }

    /// <summary>Unidades con las que se dio de alta. Solo informativo: las existencias reales salen de los movimientos.</summary>
    public int CantidadInicial { get; set; }

    public List<MovimientoInventario> Movimientos { get; set; } = [];
}
