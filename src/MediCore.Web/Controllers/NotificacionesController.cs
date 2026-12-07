using MediCore.Web.Authorization;
using MediCore.Web.Services.Notificaciones;
using MediCore.Web.ViewModels.Notificaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Bandeja de notificaciones del propio usuario (RF-30): ver las suyas, marcarlas como leídas y descartarlas (baja lógica, T-49).
/// Las notificaciones solo las CREA el sistema (citas e inventario), nunca una persona. Cualquier rol la usa, pero cada persona
/// solo ve y toca SUS notificaciones: el servicio siempre filtra por el usuario con sesión, nunca por lo que diga la dirección.
/// </summary>
public class NotificacionesController(INotificacionService notificaciones) : Controller
{
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.TodosLosRoles)]
    public async Task<IActionResult> Index(bool soloSinLeer, int pagina = 1, CancellationToken cancellationToken = default)
    {
        var usuarioId = User.ObtenerIdUsuario();

        return View(new NotificacionesViewModel
        {
            Notificaciones = await notificaciones.ListarAsync(usuarioId, soloSinLeer, pagina, cancellationToken),
            SoloSinLeer = soloSinLeer,
            SinLeer = await notificaciones.ContarSinLeerAsync(usuarioId, cancellationToken),
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = GruposDeRoles.TodosLosRoles)]
    public async Task<IActionResult> MarcarLeida(long id, bool soloSinLeer, int pagina = 1)
    {
        var resultado = await notificaciones.MarcarLeidaAsync(id, User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index), new { soloSinLeer, pagina });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = GruposDeRoles.TodosLosRoles)]
    public async Task<IActionResult> Descartar(long id, bool soloSinLeer, int pagina = 1)
    {
        var resultado = await notificaciones.DescartarAsync(id, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = "Notificación descartada.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        // Si se descartó la última de la página, la lista se ajusta sola a la última página que exista.
        return RedirectToAction(nameof(Index), new { soloSinLeer, pagina });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = GruposDeRoles.TodosLosRoles)]
    public async Task<IActionResult> MarcarTodasLeidas(bool soloSinLeer)
    {
        var cantidad = await notificaciones.MarcarTodasLeidasAsync(User.ObtenerIdUsuario());

        TempData["Mensaje"] = cantidad switch
        {
            0 => "No tenías notificaciones sin leer.",
            1 => "Marcaste 1 notificación como leída.",
            _ => $"Marcaste {cantidad} notificaciones como leídas.",
        };

        return RedirectToAction(nameof(Index), new { soloSinLeer });
    }
}
