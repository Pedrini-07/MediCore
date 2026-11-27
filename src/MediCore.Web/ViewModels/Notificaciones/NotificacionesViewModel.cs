using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Notificaciones;

namespace MediCore.Web.ViewModels.Notificaciones;

/// <summary>La bandeja del usuario (RF-30): una página de sus notificaciones y cuántas tiene sin leer en total.</summary>
public class NotificacionesViewModel
{
    public required Paginado<NotificacionResumen> Notificaciones { get; init; }

    /// <summary>Si es verdadero, la lista omite las que ya están leídas.</summary>
    public bool SoloSinLeer { get; init; }

    /// <summary>Todas las pendientes del usuario, no solo las de esta página.</summary>
    public int SinLeer { get; init; }
}
