using MediCore.Web.Authorization;
using MediCore.Web.Services.Dashboard;
using MediCore.Web.ViewModels.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Dashboard de indicadores (RF-31, RF-32, CU-11): citas del periodo, ocupación de camas y existencias críticas. Lo ven la Dirección y
/// el Administrador (matriz de permisos, sección 3 de decisiones.md). Es solo consulta: no cambia nada. El controlador solo traduce lo
/// que llega en la dirección a un periodo; los números los calcula DashboardService.
/// </summary>
public class DashboardController(IDashboardService dashboard, TimeProvider reloj) : Controller
{
    private const string AvisoDeFechaInvalida =
        "Alguna de las fechas no es válida, así que se muestra el mes en curso. Elige las fechas con el calendario o usa los atajos.";

    private const string AvisoDePeriodoAlReves =
        "La fecha \"Desde\" es posterior a \"Hasta\", así que se muestra el mes en curso. Revisa el periodo.";

    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaDashboard)]
    public async Task<IActionResult> Index(DateOnly? desde, DateOnly? hasta, CancellationToken cancellationToken)
    {
        var hoy = DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);

        // "desde" y "hasta" vacíos significan "todas las citas"; la ausencia de ambos (primera visita) significa "este mes".
        // Por eso no basta con mirar si los valores son nulos: hay que saber si la dirección los trae.
        var seEnvioElFiltro = Request.Query.ContainsKey("desde") || Request.Query.ContainsKey("hasta");
        var periodo = PeriodosDeCitas.Resolver(desde, hasta, seEnvioElFiltro, hoy);

        string? aviso = null;
        if (!ModelState.IsValid)
        {
            aviso = AvisoDeFechaInvalida;
        }
        else if (!periodo.EsValido)
        {
            aviso = AvisoDePeriodoAlReves;
        }

        if (aviso is not null)
        {
            periodo = PeriodosDeCitas.EsteMes(hoy);
        }

        return View(new DashboardViewModel
        {
            Resumen = await dashboard.ObtenerAsync(periodo, cancellationToken),
            AvisoDePeriodo = aviso,
            PuedeVerAlertas = User.EstaEnAlgunRol(GruposDeRoles.ConsultaInventario),
        });
    }
}
