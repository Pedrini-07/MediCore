namespace MediCore.Web.Services.Notificaciones;

/// <summary>
/// Códigos del campo "Tipo" de una notificación. Se agregan aquí a medida que cada módulo genere avisos
/// (citas, inventario, y los que vengan).
/// </summary>
public static class TiposNotificacion
{
    // Citas (RF-13): se avisa al médico cuando le programan, le cancelan o le mueven una cita.
    public const string CitaProgramada = "CITA_PROGRAMADA";
    public const string CitaCancelada = "CITA_CANCELADA";
    public const string CitaReprogramada = "CITA_REPROGRAMADA";

    // Inventario (RF-27, RF-29): se avisa a Farmacia y a los Administradores. El de stock cubre tanto "stock bajo" como "sin existencias".
    public const string StockMinimo = "STOCK_MINIMO";
    public const string CaducidadProxima = "CADUCIDAD_PROXIMA";
}
