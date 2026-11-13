using MediCore.Web.Authorization;
using MediCore.Web.Services.Hospitalizaciones;
using MediCore.Web.Services.Pacientes;
using MediCore.Web.ViewModels.Hospitalizaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Hospitalización: tablero de camas con su ocupación (RF-21), ingreso de un paciente en una cama libre (RF-18, RF-19, CU-07) y egreso
/// (RF-20, CU-08). Administrador y Enfermería usan todo; los demás roles no entran (sección 3 de decisiones.md).
/// Cada acción declara su propio [Authorize] (ver EspecialidadesController).
/// </summary>
public class HospitalizacionController(IHospitalizacionService hospitalizacion, IPacienteService pacientes) : Controller
{
    /// <summary>El tablero de camas, camas libres, ocupadas y fuera de servicio, con el porcentaje de ocupación.</summary>
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.GestionHospitalizacion)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        return View(await hospitalizacion.ObtenerTableroAsync(cancellationToken));
    }

    /// <summary>La cama ya se eligió en el tablero; aquí se busca y elige al paciente.</summary>
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.GestionHospitalizacion)]
    public async Task<IActionResult> Ingresar(int camaId, string? busqueda, int pagina = 1, CancellationToken cancellationToken = default)
    {
        var cama = await hospitalizacion.ObtenerCamaParaIngresarAsync(camaId, cancellationToken);
        if (cama is null)
        {
            return NotFound();
        }

        if (!cama.SePuedeIngresar)
        {
            TempData["Error"] = cama.MotivoNoDisponible;
            return RedirectToAction(nameof(Index));
        }

        return View(new IngresarViewModel
        {
            Cama = cama,
            Busqueda = busqueda,
            Pacientes = await pacientes.ListarAsync(busqueda, incluirInactivos: false, pagina, cancellationToken),
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = GruposDeRoles.GestionHospitalizacion)]
    public async Task<IActionResult> Ingresar(int camaId, int pacienteId)
    {
        var cama = await hospitalizacion.ObtenerCamaParaIngresarAsync(camaId);
        if (cama is null)
        {
            return NotFound();
        }

        var resultado = await hospitalizacion.IngresarAsync(new NuevoIngreso(pacienteId, camaId), User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            TempData["Error"] = resultado.Error;

            // Si la cama ya no sirve (alguien la ocupó o la sacó de servicio), no tiene caso elegir otro paciente: se vuelve al tablero.
            var actual = await hospitalizacion.ObtenerCamaParaIngresarAsync(camaId);
            return actual is { SePuedeIngresar: true }
                ? RedirectToAction(nameof(Ingresar), new { camaId })
                : RedirectToAction(nameof(Index));
        }

        var paciente = await pacientes.ObtenerAsync(pacienteId);
        TempData["Mensaje"] = $"Ingreso registrado: {paciente?.NombreCompleto} en la cama {cama.Nombre}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Pantalla de confirmación: se muestran los datos de la hospitalización antes de registrar el egreso.</summary>
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.GestionHospitalizacion)]
    public async Task<IActionResult> Egresar(int id, CancellationToken cancellationToken)
    {
        var detalle = await hospitalizacion.ObtenerAsync(id, cancellationToken);
        if (detalle is null)
        {
            return NotFound();
        }

        if (!detalle.Activa)
        {
            TempData["Error"] = $"{detalle.Paciente} ya no está hospitalizado: su egreso ya estaba registrado.";
            return RedirectToAction(nameof(Index));
        }

        return View(detalle);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = GruposDeRoles.GestionHospitalizacion)]
    public async Task<IActionResult> Egresar(int id)
    {
        var detalle = await hospitalizacion.ObtenerAsync(id);
        if (detalle is null)
        {
            return NotFound();
        }

        var resultado = await hospitalizacion.EgresarAsync(id, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = $"Egreso registrado: {detalle.Paciente}. La cama {detalle.CamaNombre} quedó libre.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index));
    }
}
