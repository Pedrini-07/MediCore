using System.Security.Claims;
using MediCore.Web.Services.Notificaciones;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.ViewComponents;

/// <summary>
/// El contador de notificaciones sin leer que aparece junto a "Notificaciones" en el menú. Es un componente aparte porque el menú está en
/// el layout, que no tiene un controlador propio que le pase los datos: así cada pantalla no tiene que preocuparse por esto.
/// </summary>
public class NotificacionesPendientesViewComponent(INotificacionService notificaciones) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var usuarioId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
        var sinLeer = usuarioId is null ? 0 : await notificaciones.ContarSinLeerAsync(usuarioId);
        return View(sinLeer);
    }
}
