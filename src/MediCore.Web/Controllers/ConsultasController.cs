using System.Globalization;
using MediCore.Web.Authorization;
using MediCore.Web.Services.Consultas;
using MediCore.Web.ViewModels.Consultas;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Consultas médicas: registrar la consulta de una cita con sus diagnósticos (RF-14, RF-15, CU-06) y consultarlas (RF-16).
/// Solo el rol Médico entra, y cada médico ve únicamente las consultas de SUS citas: la restricción por médico la aplica ConsultaService
/// al consultar la base de datos, no esta clase. Cada acción declara su propio [Authorize] (ver EspecialidadesController).
/// </summary>
public class ConsultasController(IConsultaService consultas) : Controller
{
    /// <summary>De regreso a la agenda del médico, en el día de la cita: ahí se ve cómo quedó.</summary>
    private RedirectToActionResult VolverALaAgenda(CitaParaConsulta cita) =>
        RedirectToAction(
            nameof(CitasController.Index),
            "Citas",
            new { fecha = cita.Inicio.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });

    /// <summary>Mis consultas, de la más reciente a la más antigua, con búsqueda por paciente.</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Medico)]
    public async Task<IActionResult> Index(string? busqueda, int pagina = 1, CancellationToken cancellationToken = default)
    {
        return View(new ListaConsultasViewModel
        {
            Busqueda = busqueda,
            Resultados = await consultas.ListarAsync(User.ObtenerIdUsuario(), busqueda, pagina, cancellationToken),
        });
    }

    /// <summary>El formulario para registrar la consulta de una cita (id = el de la cita).</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Medico)]
    public async Task<IActionResult> Registrar(int id, CancellationToken cancellationToken)
    {
        var cita = await consultas.ObtenerParaRegistrarAsync(id, User.ObtenerIdUsuario(), cancellationToken);
        if (cita is null)
        {
            // No existe o es de otro médico: es lo mismo desde afuera.
            return NotFound();
        }

        if (!cita.SePuedeRegistrar)
        {
            TempData["Error"] = cita.MotivoNoRegistrable;
            return VolverALaAgenda(cita);
        }

        return View(new RegistrarConsultaViewModel { Cita = cita });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Medico)]
    public async Task<IActionResult> Registrar(int id, RegistrarConsultaViewModel modelo)
    {
        var usuarioId = User.ObtenerIdUsuario();

        // La cita se vuelve a leer del servidor en cada envío: es lo que se muestra y lo que decide si todavía se puede registrar.
        var cita = await consultas.ObtenerParaRegistrarAsync(id, usuarioId);
        if (cita is null)
        {
            return NotFound();
        }

        if (!cita.SePuedeRegistrar)
        {
            TempData["Error"] = cita.MotivoNoRegistrable;
            return VolverALaAgenda(cita);
        }

        modelo.Cita = cita;

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await consultas.RegistrarAsync(new NuevaConsulta(id, modelo.Notas, modelo.Diagnosticos), usuarioId);

        if (!resultado.Exito)
        {
            // Si la cita ya no se puede atender (otra pestaña o persona la cambió a la vez), no tiene caso seguir con el formulario.
            var actual = await consultas.ObtenerParaRegistrarAsync(id, usuarioId);
            if (actual is { SePuedeRegistrar: false })
            {
                TempData["Error"] = resultado.Error;
                return VolverALaAgenda(actual);
            }

            // Si no, fue algo del formulario (por ejemplo, ningún diagnóstico): se conserva lo escrito y se explica.
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        TempData["Mensaje"] =
            $"Consulta registrada: {cita.Paciente}, cita del {cita.Inicio.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}. " +
            "La cita quedó como atendida.";

        return VolverALaAgenda(cita);
    }

    /// <summary>Una consulta con sus notas y diagnósticos. Solo si es de una cita de este médico (RF-16).</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Medico)]
    public async Task<IActionResult> Ver(int id, CancellationToken cancellationToken)
    {
        var consulta = await consultas.ObtenerAsync(id, User.ObtenerIdUsuario(), cancellationToken);

        return consulta is null ? NotFound() : View(consulta);
    }
}
