using MediCore.Web.Authorization;
using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Medicos;
using MediCore.Web.ViewModels.Medicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Médicos (RF-05) y sus horarios semanales (RF-07). Administrador, Recepción y Médico consultan; solo el Administrador modifica.
/// Cada acción declara su propio [Authorize] porque en este controlador conviven dos niveles de permiso (ver T-23).
/// </summary>
public class MedicosController(
    IMedicoService medicos,
    IHorarioMedicoService horarios,
    IEspecialidadService especialidades) : Controller
{
    // ---------------------------------------------------------------------------------------
    // Médicos
    // ---------------------------------------------------------------------------------------

    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaPersonalMedico)]
    public async Task<IActionResult> Index(
        string? busqueda, bool incluirInactivos = false, int pagina = 1, CancellationToken cancellationToken = default)
    {
        var resultados = await medicos.ListarAsync(busqueda, incluirInactivos, pagina, cancellationToken);

        return View(new ListaMedicosViewModel
        {
            Resultados = resultados,
            Busqueda = busqueda,
            IncluirInactivos = incluirInactivos,
            // Si la lista ya incluye a los dados de baja no hay nada que avisar.
            DadosDeBajaOcultos = incluirInactivos ? 0 : await medicos.ContarDadosDeBajaAsync(cancellationToken),
        });
    }

    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var modelo = new CrearMedicoViewModel();
        await CargarOpcionesAsync(modelo, cancellationToken);
        return View(modelo);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Create(CrearMedicoViewModel modelo, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var resultado = await medicos.CrearAsync(
                new NuevoMedico(modelo.UsuarioId!, modelo.EspecialidadIds),
                User.ObtenerIdUsuario());

            if (resultado.Exito)
            {
                TempData["Mensaje"] = "Médico registrado. Ahora puedes definir su horario semanal.";
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError(string.Empty, resultado.Error!);
        }

        await CargarOpcionesAsync(modelo, cancellationToken);
        return View(modelo);
    }

    [HttpGet]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var medico = await medicos.ObtenerAsync(id, cancellationToken);
        if (medico is null)
        {
            return NotFound();
        }

        var modelo = new EditarMedicoViewModel
        {
            Id = medico.Id,
            EspecialidadIds = medico.Especialidades.Select(e => e.Id).ToList(),
        };
        await CargarDatosDeEdicionAsync(modelo, medico, cancellationToken);
        return View(modelo);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> Edit(EditarMedicoViewModel modelo, CancellationToken cancellationToken)
    {
        var medico = await medicos.ObtenerAsync(modelo.Id, cancellationToken);
        if (medico is null)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var resultado = await medicos.CambiarEspecialidadesAsync(
                new EdicionMedico(modelo.Id, modelo.EspecialidadIds),
                User.ObtenerIdUsuario());

            if (resultado.Exito)
            {
                TempData["Mensaje"] = $"Cambios guardados: {medico.Nombre}.";
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError(string.Empty, resultado.Error!);
        }

        await CargarDatosDeEdicionAsync(modelo, medico, cancellationToken);
        return View(modelo);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> CambiarEstado(int id, bool activo)
    {
        var resultado = await medicos.CambiarEstadoAsync(id, activo, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activo ? "Médico reactivado." : "Médico dado de baja.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------------------------------
    // Horario semanal. El parámetro "id" de Horarios es el id del MÉDICO.
    // ---------------------------------------------------------------------------------------

    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaPersonalMedico)]
    public async Task<IActionResult> Horarios(int id, CancellationToken cancellationToken)
    {
        var medico = await medicos.ObtenerAsync(id, cancellationToken);
        if (medico is null)
        {
            return NotFound();
        }

        return View(new HorariosMedicoViewModel
        {
            Medico = medico,
            Bloques = await horarios.ListarAsync(id, cancellationToken),
            PuedeModificar = User.IsInRole(Roles.Administrador),
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> AgregarHorario(NuevoBloqueViewModel modelo)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? "Revisa los datos del horario.";
        }
        else if (!OpcionesDeHorario.TryParseHora(modelo.HoraInicio, out var inicio)
                 || !OpcionesDeHorario.TryParseHora(modelo.HoraFin, out var fin))
        {
            TempData["Error"] = "Las horas no tienen un formato válido.";
        }
        else
        {
            var resultado = await horarios.AgregarAsync(modelo.MedicoId, modelo.Dia!.Value, inicio, fin);

            if (resultado.Exito)
            {
                TempData["Mensaje"] = "Bloque de horario agregado.";
            }
            else
            {
                TempData["Error"] = resultado.Error;
            }
        }

        return RedirectToAction(nameof(Horarios), new { id = modelo.MedicoId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Administrador)]
    public async Task<IActionResult> EliminarHorario(int medicoId, int bloqueId)
    {
        var resultado = await horarios.EliminarAsync(medicoId, bloqueId);

        if (resultado.Exito)
        {
            TempData["Mensaje"] = "Bloque de horario eliminado.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        return RedirectToAction(nameof(Horarios), new { id = medicoId });
    }

    // ---------------------------------------------------------------------------------------

    private async Task CargarOpcionesAsync(CrearMedicoViewModel modelo, CancellationToken cancellationToken)
    {
        modelo.UsuariosDisponibles = await medicos.ListarUsuariosDisponiblesAsync(cancellationToken);
        modelo.Especialidades = await especialidades.ListarActivasAsync(cancellationToken: cancellationToken);
    }

    private async Task CargarDatosDeEdicionAsync(
        EditarMedicoViewModel modelo, MedicoResumen medico, CancellationToken cancellationToken)
    {
        // Estos datos no se confían al navegador: se vuelven a tomar del servidor.
        modelo.Nombre = medico.Nombre;
        modelo.Correo = medico.Correo;
        // Las activas, más las que el médico ya tiene aunque estén desactivadas (para que se las pueda quitar).
        modelo.Especialidades = await especialidades.ListarActivasAsync(
            medico.Especialidades.Select(e => e.Id).ToList(), cancellationToken);
    }
}
