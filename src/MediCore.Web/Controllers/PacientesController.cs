using MediCore.Web.Authorization;
using MediCore.Web.Services.Pacientes;
using MediCore.Web.ViewModels.Pacientes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Pacientes (RF-04). Administrador, Recepción, Médico y Enfermería los consultan; solo Recepción los registra, edita y da de baja.
/// Cada acción declara su propio [Authorize] (ver EspecialidadesController).
/// </summary>
public class PacientesController(IPacienteService pacientes) : Controller
{
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaPacientes)]
    public async Task<IActionResult> Index(
        string? busqueda, bool incluirInactivos = false, int pagina = 1, CancellationToken cancellationToken = default)
    {
        var resultados = await pacientes.ListarAsync(busqueda, incluirInactivos, pagina, cancellationToken);

        return View(new ListaPacientesViewModel
        {
            Resultados = resultados,
            Busqueda = busqueda,
            IncluirInactivos = incluirInactivos,
            // Si la lista ya incluye a los dados de baja no hay nada que avisar.
            DadosDeBajaOcultos = incluirInactivos ? 0 : await pacientes.ContarDadosDeBajaAsync(busqueda, cancellationToken),
        });
    }

    [HttpGet]
    [Authorize(Roles = Roles.Recepcion)]
    public IActionResult Create() => View(new PacienteFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Create(PacienteFormViewModel modelo)
    {
        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await pacientes.CrearAsync(ADatos(modelo), User.ObtenerIdUsuario());
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = $"Paciente registrado: {modelo.Nombre.Trim()} {modelo.Apellidos.Trim()}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Edit(int id)
    {
        var paciente = await pacientes.ObtenerAsync(id);
        if (paciente is null)
        {
            return NotFound();
        }

        return View(new PacienteFormViewModel
        {
            Id = paciente.Id,
            Nombre = paciente.Nombre,
            Apellidos = paciente.Apellidos,
            FechaNacimiento = paciente.FechaNacimiento,
            Telefono = paciente.Telefono,
            Correo = paciente.Correo,
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Edit(PacienteFormViewModel modelo)
    {
        if (await pacientes.ObtenerAsync(modelo.Id) is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await pacientes.ActualizarAsync(modelo.Id, ADatos(modelo));
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] = $"Cambios guardados: {modelo.Nombre.Trim()} {modelo.Apellidos.Trim()}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> CambiarEstado(int id, bool activo)
    {
        var resultado = await pacientes.CambiarEstadoAsync(id, activo, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activo ? "Paciente reactivado." : "Paciente dado de baja.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index));
    }

    // Después de ModelState.IsValid la fecha nunca es nula ([Required]); el servicio revisa el resto de las reglas.
    private static DatosPaciente ADatos(PacienteFormViewModel modelo) =>
        new(modelo.Nombre, modelo.Apellidos, modelo.FechaNacimiento!.Value, modelo.Telefono, modelo.Correo);
}
