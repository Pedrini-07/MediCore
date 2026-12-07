using MediCore.Web.Authorization;
using MediCore.Web.Services.Habitaciones;
using MediCore.Web.ViewModels.Habitaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Catálogo de tipos de habitación (RF-17, T-49): crear, consultar, renombrar y dar de baja. Solo el Administrador entra, igual que a
/// las habitaciones. Se llega desde la pantalla de habitaciones (botón «Tipos de habitación») y desde la lista de tipos del formulario.
/// </summary>
[Authorize(Roles = Roles.Administrador)]
public class TiposHabitacionController(ITipoHabitacionService tipos) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        string? busqueda, bool incluirInactivos = false, int pagina = 1, CancellationToken cancellationToken = default)
    {
        return View(new ListaTiposHabitacionViewModel
        {
            Resultados = await tipos.ListarAsync(busqueda, incluirInactivos, pagina, cancellationToken),
            Busqueda = busqueda,
            IncluirInactivos = incluirInactivos,
        });
    }

    [HttpGet]
    public IActionResult Crear() => View(new TipoHabitacionFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Crear(TipoHabitacionFormViewModel modelo)
    {
        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await tipos.CrearAsync(modelo.Nombre);
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = "Tipo de habitación creado.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Editar(int id, CancellationToken cancellationToken)
    {
        var tipo = await tipos.ObtenerAsync(id, cancellationToken);
        if (tipo is null)
        {
            return NotFound();
        }

        return View(new TipoHabitacionFormViewModel { Id = tipo.Id, Nombre = tipo.Nombre });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(TipoHabitacionFormViewModel modelo)
    {
        if (await tipos.ObtenerAsync(modelo.Id) is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await tipos.RenombrarAsync(modelo.Id, modelo.Nombre);
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = "Tipo de habitación actualizado.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarEstado(int id, bool activo)
    {
        var resultado = await tipos.CambiarEstadoAsync(id, activo, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activo ? "Tipo de habitación activado." : "Tipo de habitación dado de baja.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        // Texto y no bool: un bool se escribiría "True" en la dirección y aquí, como en los enlaces y en la casilla, es "true".
        return RedirectToAction(nameof(Index), new { incluirInactivos = "true" });
    }
}
