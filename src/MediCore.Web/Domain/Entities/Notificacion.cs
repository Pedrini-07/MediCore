namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Notificación interna para un usuario (RF-29, RF-30).
/// Privacidad (RNF-03): el mensaje nunca debe incluir datos clínicos innecesarios.
/// </summary>
public class Notificacion
{
    public long Id { get; set; }

    public string UsuarioDestinoId { get; set; } = string.Empty;
    public ApplicationUser UsuarioDestino { get; set; } = null!;

    /// <summary>Categoría, por ejemplo "STOCK_MINIMO" o "CITA_CANCELADA".</summary>
    public string Tipo { get; set; } = string.Empty;

    public string Mensaje { get; set; } = string.Empty;

    public DateTime Fecha { get; set; }

    public bool Leida { get; set; }

    /// <summary>
    /// "Descartar" (baja lógica, T-49): la persona quitó la notificación de su bandeja. La fila NO se borra: así la deduplicación (RN-06) y
    /// el aviso diario de inventario siguen sabiendo que ya se avisó, y el mismo aviso no vuelve a aparecer. Una notificación descartada no
    /// se lista, no cuenta como "sin leer" y ya no se puede marcar como leída.
    /// </summary>
    public bool Descartada { get; set; }

    /// <summary>
    /// Evita duplicados (RN-06): no pueden existir dos notificaciones SIN LEER con la misma clave para el mismo usuario.
    /// Ejemplo: "STOCK_MINIMO:15" para el medicamento 15. Es nula si la notificación no necesita deduplicarse.
    /// </summary>
    public string? ClaveDeduplicacion { get; set; }

    /// <summary>Dato relacionado, para poder enlazarlo después (p. ej. "Cita" y el id de la cita).</summary>
    public string? EntidadTipo { get; set; }
    public string? EntidadId { get; set; }
}
