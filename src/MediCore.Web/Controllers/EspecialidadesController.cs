using MediCore.Web.Authorization;
using MediCore.Web.Services.Catalogos;
using MediCore.Web.ViewModels.Especialidades;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Catálogo de especialidades (RF-06). Administrador, Recepción y Médico lo consultan; solo el Administrador lo modifica.
/// Cada acción declara su propio [Authorize]: varios [Authorize] juntos se suman (se exigen todos), así que un
/// atributo de administrador en la clase no se podría "ampliar" en la acción de consulta.
/// </summary>
public class EspecialidadesController(IEspecialidadService especialidades) : Controller
{
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaPersonalMedico)]
    public async Task<IActionResult> Index(
        string? busqueda, bool incluirInactivas = false, int pagina = 1, CancellationToken cancellationToken = default)
    {
        var resultados = await especialidades.ListarAsync(busqueda, incluirInactivas, pagina, cancellationToken);

        return View(new ListaEspecialidadesViewModel
        {
            Resultados = resultados,
            Busqueda = busqueda,
            IncluirInactivas = incluirInactivas,
        });
    }

    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public IActionResult Create() => View(new EspecialidadFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Create(EspecialidadFormViewModel modelo)
    {
        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await especialidades.CrearAsync(modelo.Nombre);
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = "Especialidad creada.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Edit(int id)
    {
        var especialidad = await especialidades.ObtenerAsync(id);
        if (especialidad is null)
        {
            return NotFound();
        }

        return View(new EspecialidadFormViewModel { Id = especialidad.Id, Nombre = especialidad.Nombre });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Edit(EspecialidadFormViewModel modelo)
    {
        if (await especialidades.ObtenerAsync(modelo.Id) is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await especialidades.RenombrarAsync(modelo.Id, modelo.Nombre);
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = "Especialidad actualizada.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> CambiarEstado(int id, bool activa)
    {
        var resultado = await especialidades.CambiarEstadoAsync(id, activa, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activa ? "Especialidad activada." : "Especialidad desactivada.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index));
    }
}
