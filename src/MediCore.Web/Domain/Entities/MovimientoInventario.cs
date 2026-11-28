namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Clase de movimiento de inventario (RF-24). En la base de datos se guarda como texto ("Entrada"), para entenderlo al mirar la tabla en SSMS.
/// </summary>
public enum TipoMovimiento
{
    /// <summary>Llegan unidades al lote (suma).</summary>
    Entrada = 1,

    /// <summary>Se retiran unidades del lote para surtir (resta). Solo de lotes vigentes (RN-05).</summary>
    Salida = 2,

    /// <summary>Corrección del conteo: puede sumar o restar. Siempre lleva un motivo.</summary>
    Ajuste = 3,
}

/// <summary>
/// Un movimiento de inventario sobre un lote (RF-24). Los movimientos NUNCA se editan ni se borran: son el historial del que se calculan
/// las existencias (RF-25). Una equivocación se corrige con otro movimiento (un ajuste), nunca reescribiendo el pasado.
/// </summary>
public class MovimientoInventario
{
    public long Id { get; set; }

    public int LoteId { get; set; }
    public Lote Lote { get; set; } = null!;

    public TipoMovimiento Tipo { get; set; }

    /// <summary>
    /// Con signo: positiva suma al lote y negativa resta. Una entrada siempre es positiva, una salida siempre es negativa y un ajuste puede ser
    /// cualquiera de las dos. Nunca es cero. Las existencias de un lote son la suma de este campo en todos sus movimientos.
    /// </summary>
    public int Cantidad { get; set; }

    /// <summary>Hora local del hospital, sin fracciones de segundo.</summary>
    public DateTime Fecha { get; set; }

    /// <summary>Quién lo registró.</summary>
    public string UsuarioId { get; set; } = string.Empty;
    public ApplicationUser Usuario { get; set; } = null!;

    /// <summary>Obligatoria en los ajustes; opcional en entradas y salidas. Sin datos de pacientes (RNF-03).</summary>
    public string? Observacion { get; set; }
}
