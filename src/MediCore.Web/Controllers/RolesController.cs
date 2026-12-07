using MediCore.Web.Authorization;
using MediCore.Web.Services.Usuarios;
using MediCore.Web.ViewModels.Usuarios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Administración de roles (T-49): agregar, renombrar y eliminar roles PERSONALIZADOS. Solo el Administrador entra. Se llega desde el
/// formulario de usuarios (botón «Administrar roles» junto a la lista de roles). Los seis roles del sistema se ven pero no se tocan.
/// </summary>
[Authorize(Roles = Roles.Administrador)]
public class RolesController(IRolService roles) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new ListaRolesViewModel { Roles = await roles.ListarAsync(cancellationToken) });

    /// <summary>El «mini texto» de la pantalla de roles: un campo y un botón para agregar uno nuevo.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Crear(string? nombre)
    {
        var resultado = await roles.CrearAsync(nombre ?? string.Empty, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = "Rol creado.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Editar(string? id, CancellationToken cancellationToken)
    {
        var rol = await roles.ObtenerAsync(id, cancellationToken);
        if (rol is null)
        {
            return NotFound();
        }

        // Los roles del sistema no se renombran: se vuelve a la lista con el motivo en lugar de mostrar un formulario que fallaría.
        if (rol.EsDelSistema)
        {
            TempData["Error"] = "Los seis roles del sistema no se pueden renombrar: los permisos de cada uno dependen de su nombre (RN-07).";
            return RedirectToAction(nameof(Index));
        }

        return View(new RolFormViewModel { Id = rol.Id, Nombre = rol.Nombre });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(RolFormViewModel modelo)
    {
        if (await roles.ObtenerAsync(modelo.Id) is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await roles.RenombrarAsync(modelo.Id, modelo.Nombre, User.ObtenerIdUsuario());
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = "Rol actualizado.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Eliminar(string? id)
    {
        var resultado = await roles.EliminarAsync(id, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = "Rol eliminado.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index));
    }
}
