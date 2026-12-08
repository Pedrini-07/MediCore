using MediCore.Web.Authorization;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Inventario;
using MediCore.Web.ViewModels.Inventario;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Catálogo de medicamentos y sus existencias (RF-22, RF-25). Farmacia lo gestiona; el Administrador solo consulta (sección 3 de decisiones.md).
/// Cada acción declara su propio [Authorize] (ver EspecialidadesController).
/// </summary>
public class MedicamentosController(IMedicamentoService medicamentos, IAvisadorDeInventario avisador) : Controller
{
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaInventario)]
    public async Task<IActionResult> Index(
        string? busqueda, bool incluirInactivos = false, int pagina = 1, CancellationToken cancellationToken = default)
    {
        return View(new ListaMedicamentosViewModel
        {
            Resultados = await medicamentos.ListarAsync(busqueda, incluirInactivos, pagina, cancellationToken),
            Busqueda = busqueda,
            IncluirInactivos = incluirInactivos,
        });
    }

    /// <summary>El medicamento con sus lotes, el lote sugerido para surtir y el historial de movimientos.</summary>
    [HttpGet]
    [Authorize(Roles = GruposDeRoles.ConsultaInventario)]
    public async Task<IActionResult> Detalle(
        int id, int pagina = 1, bool incluirAgotados = false, CancellationToken cancellationToken = default)
    {
        var detalle = await medicamentos.ObtenerAsync(id, pagina, incluirAgotados, cancellationToken);
        if (detalle is null)
        {
            return NotFound();
        }

        return View(detalle);
    }

    [HttpGet]
    [Authorize(Roles = Roles.Farmacia)]
    public IActionResult Crear() => View(new MedicamentoFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> Crear(MedicamentoFormViewModel modelo)
    {
        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await medicamentos.CrearAsync(new DatosMedicamento(modelo.Nombre, modelo.StockMinimo!.Value));
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        // El medicamento nuevo no tiene lotes: se vuelve a la lista filtrada por su nombre, donde está el botón para abrirlo y registrarle el primero.
        TempData["Mensaje"] = "Medicamento creado. Ábrelo con «Ver» para registrarle su primer lote.";
        return RedirectToAction(nameof(Index), new { busqueda = modelo.Nombre });
    }

    [HttpGet]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> Editar(int id, CancellationToken cancellationToken)
    {
        var detalle = await medicamentos.ObtenerAsync(id, 1, false, cancellationToken);
        if (detalle is null)
        {
            return NotFound();
        }

        return View(new MedicamentoFormViewModel { Id = detalle.Id, Nombre = detalle.Nombre, StockMinimo = detalle.StockMinimo });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> Editar(MedicamentoFormViewModel modelo)
    {
        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await medicamentos.ActualizarAsync(modelo.Id, new DatosMedicamento(modelo.Nombre, modelo.StockMinimo!.Value));
        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        // Subir el stock mínimo puede dejar al medicamento en alerta de inmediato: el aviso sale ahora, no en la siguiente revisión del reloj (T-50).
        // Crear o reactivar un medicamento NO avisa a propósito: nace sin lotes y la siguiente acción esperada es registrarle el primero.
        await avisador.RevisarAhoraAsync();

        TempData["Mensaje"] = "Medicamento actualizado.";
        return RedirectToAction(nameof(Detalle), new { id = modelo.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> CambiarEstado(int id, bool activo)
    {
        var resultado = await medicamentos.CambiarEstadoAsync(id, activo, User.ObtenerIdUsuario());

        if (resultado.Exito)
        {
            TempData["Mensaje"] = activo ? "Medicamento activado." : "Medicamento dado de baja.";
        }
        else
        {
            TempData["Error"] = resultado.Error;
        }

        // Texto y no bool: un bool se escribiría "True" en la dirección y aquí, como en los enlaces y en la casilla, es "true".
        return RedirectToAction(nameof(Index), new { incluirInactivos = "true" });
    }
}
