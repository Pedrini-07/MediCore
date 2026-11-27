using System.Globalization;
using MediCore.Web.Authorization;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Medicos;
using MediCore.Web.Services.Pacientes;
using MediCore.Web.ViewModels.Citas;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Agenda: calendario de citas por médico y día (RF-12), programación (RF-08, RF-09), cancelación y reprogramación (RF-11).
/// Administrador, Recepción y Médico ven el calendario (el médico, solo el suyo); solo Recepción programa, cancela y reprograma.
/// Cada acción declara su propio [Authorize] (ver EspecialidadesController).
/// </summary>
public class CitasController(
    ICitaService citas,
    IMedicoService medicos,
    IPacienteService pacientes,
    TimeProvider reloj) : Controller
{
    private DateOnly Hoy() => DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);

    private static string Dia(DateTime fecha) => fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Texto(DateTime fecha) => fecha.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>De regreso al calendario del médico de la cita, en el día que se indica.</summary>
    private RedirectToActionResult VolverALaAgenda(int medicoId, DateTime dia) =>
        RedirectToAction(nameof(Index), new { medicoId, fecha = Dia(dia) });

    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaAgenda)]
    public async Task<IActionResult> Index(int? medicoId, DateOnly? fecha, CancellationToken cancellationToken)
    {
        var hoy = Hoy();
        var dia = fecha ?? hoy;
        var esMedico = User.IsInRole(Roles.Medico);

        IReadOnlyList<MedicoResumen> opciones = [];
        MedicoResumen? medico;

        if (esMedico)
        {
            // Un médico solo ve SU agenda, sin importar qué médico pida la dirección (sección 3 de decisiones.md).
            medico = await medicos.ObtenerPorUsuarioAsync(User.ObtenerIdUsuario(), cancellationToken);

            if (medico is null)
            {
                return View(new CalendarioViewModel { Fecha = dia, Hoy = hoy, SinPerfilDeMedico = true });
            }
        }
        else
        {
            opciones = await medicos.ListarActivosAsync(cancellationToken);
            medico = opciones.FirstOrDefault(m => m.Id == medicoId) ?? opciones.FirstOrDefault();
        }

        return View(new CalendarioViewModel
        {
            Medicos = opciones,
            Medico = medico,
            Fecha = dia,
            Hoy = hoy,
            Huecos = medico is null ? [] : await citas.ObtenerAgendaAsync(medico.Id, dia, cancellationToken),
            PuedeProgramar = User.IsInRole(Roles.Recepcion),
            PuedeAtender = esMedico,
            PuedeElegirMedico = !esMedico,
        });
    }

    /// <summary>Segundo paso: el calendario ya trajo médico y hora; aquí se busca y elige al paciente.</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Programar(
        int medicoId, DateTime? inicio, string? busqueda, int pagina = 1, CancellationToken cancellationToken = default)
    {
        if (inicio is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var medico = await medicos.ObtenerAsync(medicoId, cancellationToken);
        if (medico is null)
        {
            return NotFound();
        }

        return View(new ProgramarCitaViewModel
        {
            Medico = medico,
            Inicio = inicio.Value,
            Busqueda = busqueda,
            Pacientes = await pacientes.ListarAsync(busqueda, incluirInactivos: false, pagina, cancellationToken),
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Programar(int medicoId, DateTime inicio, int pacienteId)
    {
        var resultado = await citas.ProgramarAsync(new NuevaCita(pacienteId, medicoId, inicio), User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            // Se vuelve al mismo paso con el aviso, para elegir otro paciente o regresar al calendario por otra hora.
            TempData["Error"] = resultado.Error;
            return RedirectToAction(nameof(Programar), new { medicoId, inicio = inicio.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) });
        }

        var paciente = await pacientes.ObtenerAsync(pacienteId);
        var medico = await medicos.ObtenerAsync(medicoId);
        TempData["Mensaje"] =
            $"Cita programada: {paciente?.NombreCompleto} con {medico?.Nombre}, " +
            $"{inicio.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}.";

        return RedirectToAction(
            nameof(Index),
            new { medicoId, fecha = inicio.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
    }

    /// <summary>Pantalla de confirmación: se muestran los datos de la cita antes de cancelarla.</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Cancelar(int id, CancellationToken cancellationToken)
    {
        var cita = await citas.ObtenerAsync(id, cancellationToken);
        if (cita is null)
        {
            return NotFound();
        }

        if (cita.MotivoNoModificable is not null)
        {
            TempData["Error"] = cita.MotivoNoModificable;
            return VolverALaAgenda(cita.MedicoId, cita.Inicio);
        }

        return View(cita);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Cancelar(int id, string? version)
    {
        var cita = await citas.ObtenerAsync(id);
        if (cita is null)
        {
            return NotFound();
        }

        var resultado = await citas.CancelarAsync(id, version ?? string.Empty, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] =
                $"Cita cancelada: {cita.Paciente} con {cita.Medico}, {Texto(cita.Inicio)}. " +
                "Se avisó al médico y el horario quedó libre.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        // Tanto si salió bien como si no, se vuelve al calendario: ahí se ve cómo quedó la cita.
        return VolverALaAgenda(cita.MedicoId, cita.Inicio);
    }

    /// <summary>Elegir el nuevo día y hora: el calendario del mismo médico, con la cita actual marcada.</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Reprogramar(int id, DateOnly? fecha, CancellationToken cancellationToken)
    {
        var cita = await citas.ObtenerAsync(id, cancellationToken);
        if (cita is null)
        {
            return NotFound();
        }

        if (cita.MotivoNoModificable is not null)
        {
            TempData["Error"] = cita.MotivoNoModificable;
            return VolverALaAgenda(cita.MedicoId, cita.Inicio);
        }

        var medico = await medicos.ObtenerAsync(cita.MedicoId, cancellationToken);
        var dia = fecha ?? DateOnly.FromDateTime(cita.Inicio);

        return View(new ReprogramarCitaViewModel
        {
            Cita = cita,
            Fecha = dia,
            Hoy = Hoy(),
            Huecos = await citas.ObtenerAgendaAsync(cita.MedicoId, dia, cancellationToken),
            MedicoDisponible = medico?.Disponible == true,
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Recepcion)]
    public async Task<IActionResult> Reprogramar(int id, DateTime nuevoInicio, string? version)
    {
        var cita = await citas.ObtenerAsync(id);
        if (cita is null)
        {
            return NotFound();
        }

        var resultado = await citas.ReprogramarAsync(id, nuevoInicio, version ?? string.Empty, User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            // Se vuelve a elegir horario, en el mismo día que se intentó, con el aviso de qué pasó.
            TempData["Error"] = resultado.Error;
            return RedirectToAction(nameof(Reprogramar), new { id, fecha = Dia(nuevoInicio) });
        }

        TempData["Mensaje"] =
            $"Cita reprogramada: {cita.Paciente} con {cita.Medico}, de {Texto(cita.Inicio)} a {Texto(nuevoInicio)}. " +
            "Se avisó al médico.";

        return VolverALaAgenda(cita.MedicoId, nuevoInicio);
    }
}
