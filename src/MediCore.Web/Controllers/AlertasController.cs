using MediCore.Web.Authorization;
using MediCore.Web.Services.Alertas;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Pantalla de alertas de inventario (CU-10, RF-27): existencias bajas y lotes próximos a caducar. La ven Farmacia y el Administrador
/// (matriz de permisos, sección 3 de decisiones.md). Solo consulta: surtir o dar entrada se hace desde Farmacia.
/// Cada acción declara su propio [Authorize] (ver EspecialidadesController).
/// </summary>
public class AlertasController(IAlertaInventarioService alertas) : Controller
{
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaInventario)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await alertas.ObtenerAsync(cancellationToken));
}
