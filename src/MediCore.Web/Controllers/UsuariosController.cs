using MediCore.Web.Authorization;
using MediCore.Web.Services.Usuarios;
using MediCore.Web.ViewModels.Usuarios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>Usuarios y roles (RF-02, RF-03). Todo el controlador es solo para el Administrador.</summary>
[Authorize(Roles = Roles.Administrador)]
public class UsuariosController(IUsuarioService usuarios, IRolService roles) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? busqueda, int pagina = 1, CancellationToken cancellationToken = default)
    {
        var resultados = await usuarios.ListarAsync(busqueda, pagina, cancellationToken);

        return View(new ListaUsuariosViewModel
        {
            Resultados = resultados,
            Busqueda = busqueda,
            UsuarioActualId = User.ObtenerIdUsuario(),
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View(new CrearUsuarioViewModel { RolesDisponibles = await roles.ListarNombresAsync(cancellationToken) });

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CrearUsuarioViewModel modelo)
    {
        // Los roles de la lista no vienen del navegador: se leen de nuevo cada vez que se dibuja el formulario.
        modelo.RolesDisponibles = await roles.ListarNombresAsync();

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await usuarios.CrearAsync(
            new NuevoUsuario(modelo.NombreCompleto, modelo.Correo, modelo.Rol, modelo.Contrasena),
            User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = $"Usuario creado: {modelo.Correo.Trim()}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string? id)
    {
        var usuario = await usuarios.ObtenerAsync(id);
        if (usuario is null)
        {
            return NotFound();
        }

        return View(new EditarUsuarioViewModel
        {
            Id = usuario.Id,
            Correo = usuario.Correo,
            NombreCompleto = usuario.NombreCompleto,
            Rol = usuario.Rol,
            EsUsuarioActual = usuario.Id == User.ObtenerIdUsuario(),
            RolesDisponibles = await roles.ListarNombresAsync(),
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditarUsuarioViewModel modelo)
    {
        var actual = await usuarios.ObtenerAsync(modelo.Id);
        if (actual is null)
        {
            return NotFound();
        }

        // Estos dos datos no se confían al navegador: se vuelven a tomar del servidor.
        modelo.Correo = actual.Correo;
        modelo.EsUsuarioActual = actual.Id == User.ObtenerIdUsuario();
        modelo.RolesDisponibles = await roles.ListarNombresAsync();

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await usuarios.EditarAsync(
            new EdicionUsuario(modelo.Id, modelo.NombreCompleto, modelo.Rol),
            User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = $"Cambios guardados: {actual.Correo}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarEstado(string? id, bool activo)
    {
        var resultado = await usuarios.CambiarEstadoAsync(id, activo, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activo ? "Usuario activado." : "Usuario desactivado.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index));
    }
}
