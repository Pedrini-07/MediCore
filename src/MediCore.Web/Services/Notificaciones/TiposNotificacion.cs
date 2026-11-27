namespace MediCore.Web.Services.Notificaciones;

/// <summary>
/// Códigos del campo "Tipo" de una notificación. Se agregan aquí a medida que cada módulo genere avisos
/// (stock mínimo, medicamentos por vencer, camas...).
/// </summary>
public static class TiposNotificacion
{
    // Citas (RF-13): se avisa al médico cuando le programan, le cancelan o le mueven una cita.
    public const string CitaProgramada = "CITA_PROGRAMADA";
    public const string CitaCancelada = "CITA_CANCELADA";
    public const string CitaReprogramada = "CITA_REPROGRAMADA";
}
