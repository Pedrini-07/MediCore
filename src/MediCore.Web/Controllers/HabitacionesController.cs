using MediCore.Web.Authorization;
using MediCore.Web.Services.Habitaciones;
using MediCore.Web.ViewModels.Habitaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Administración de habitaciones y camas (RF-17). Solo el Administrador entra. La Enfermería no necesita esta pantalla: ve las camas
/// en el tablero de Hospitalización. Cada acción declara su propio [Authorize] (ver EspecialidadesController).
/// </summary>
public class HabitacionesController(IHabitacionService habitaciones, ITipoHabitacionService tipos) : Controller
{
    /// <summary>De regreso a la pantalla de la habitación, donde se ven sus camas.</summary>
    private RedirectToActionResult VolverALaHabitacion(int habitacionId) =>
        RedirectToAction(nameof(Editar), new { id = habitacionId });

    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Index(
        string? busqueda, bool incluirInactivas = false, int pagina = 1, CancellationToken cancellationToken = default)
    {
        return View(new ListaHabitacionesViewModel
        {
            Resultados = await habitaciones.ListarAsync(busqueda, incluirInactivas, pagina, cancellationToken),
            Busqueda = busqueda,
            IncluirInactivas = incluirInactivas,
        });
    }

    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Crear(CancellationToken cancellationToken) =>
        View(new HabitacionFormViewModel { Tipos = await tipos.ListarActivosAsync(cancellationToken: cancellationToken) });

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Crear(HabitacionFormViewModel modelo)
    {
        // Los tipos de la lista no vienen del navegador: se leen de nuevo cada vez que se dibuja el formulario.
        modelo.Tipos = await tipos.ListarActivosAsync();

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await habitaciones.CrearAsync(new DatosHabitacion(modelo.Codigo, modelo.TipoHabitacionId));
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        // La habitación nueva no tiene camas: se vuelve a la lista filtrada por su código, donde está el botón para agregárselas.
        TempData["Mensaje"] = "Habitación creada. Usa «Editar y camas» para agregarle sus camas.";
        return RedirectToAction(nameof(Index), new { busqueda = modelo.Codigo });
    }

    /// <summary>Datos de la habitación y, debajo, sus camas.</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Editar(int id, CancellationToken cancellationToken)
    {
        var detalle = await habitaciones.ObtenerAsync(id, cancellationToken);
        if (detalle is null)
        {
            return NotFound();
        }

        return View(new EditarHabitacionViewModel
        {
            Id = detalle.Id,
            Codigo = detalle.Codigo,
            TipoHabitacionId = detalle.TipoHabitacionId,
            // Incluye el tipo actual de la habitación aunque esté dado de baja, para que la lista lo siga mostrando.
            Tipos = await tipos.ListarActivosAsync([detalle.TipoHabitacionId], cancellationToken),
            Detalle = detalle,
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Editar(EditarHabitacionViewModel modelo)
    {
        // El detalle (y sus camas) se vuelve a leer del servidor: es lo que se dibuja debajo del formulario.
        modelo.Detalle = await habitaciones.ObtenerAsync(modelo.Id);
        if (modelo.Detalle is null)
        {
            return NotFound();
        }

        modelo.Tipos = await tipos.ListarActivosAsync([modelo.Detalle.TipoHabitacionId]);

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await habitaciones.ActualizarAsync(modelo.Id, new DatosHabitacion(modelo.Codigo, modelo.TipoHabitacionId));
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = "Habitación actualizada.";
        return VolverALaHabitacion(modelo.Id);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> CambiarEstado(int id, bool activa)
    {
        var resultado = await habitaciones.CambiarEstadoAsync(id, activa, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activa ? "Habitación activada." : "Habitación dada de baja. Sus camas quedaron fuera de servicio.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        // Texto y no bool: un bool se escribiría "True" en la dirección y aquí, como en los enlaces y en la casilla, es "true".
        return RedirectToAction(nameof(Index), new { incluirInactivas = "true" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> AgregarCama(int id, string? codigo)
    {
        var resultado = await habitaciones.AgregarCamaAsync(id, codigo ?? string.Empty);

        if (resultado.Exito)
        {
            TempData["Mensaje"] = "Cama agregada.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return VolverALaHabitacion(id);
    }

    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> EditarCama(int id, CancellationToken cancellationToken)
    {
        var cama = await habitaciones.ObtenerCamaAsync(id, cancellationToken);
        if (cama is null)
        {
            return NotFound();
        }

        return View(new EditarCamaViewModel
        {
            Id = cama.Id,
            HabitacionId = cama.HabitacionId,
            HabitacionCodigo = cama.HabitacionCodigo,
            Codigo = cama.Codigo,
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> EditarCama(EditarCamaViewModel modelo)
    {
        var cama = await habitaciones.ObtenerCamaAsync(modelo.Id);
        if (cama is null)
        {
            return NotFound();
        }

        // La habitación se muestra tal como está en el servidor, no como llegó del navegador.
        modelo.HabitacionId = cama.HabitacionId;
        modelo.HabitacionCodigo = cama.HabitacionCodigo;

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await habitaciones.RenombrarCamaAsync(modelo.Id, modelo.Codigo);
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = "Cama actualizada.";
        return VolverALaHabitacion(cama.HabitacionId);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> CambiarEstadoCama(int id, bool activa)
    {
        var cama = await habitaciones.ObtenerCamaAsync(id);
        if (cama is null)
        {
            return NotFound();
        }

        var resultado = await habitaciones.CambiarEstadoDeCamaAsync(id, activa, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activa ? "La cama volvió a estar en servicio." : "La cama quedó fuera de servicio.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return VolverALaHabitacion(cama.HabitacionId);
    }
}
