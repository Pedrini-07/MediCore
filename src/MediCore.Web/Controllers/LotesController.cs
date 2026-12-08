using MediCore.Web.Authorization;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Inventario;
using MediCore.Web.ViewModels.Inventario;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

/// <summary>
/// Alta de lotes y registro de movimientos de inventario (RF-23, RF-24; CU-09). Solo Farmacia: el Administrador consulta los lotes y su historial
/// en el detalle del medicamento, pero no los modifica (sección 3 de decisiones.md).
/// </summary>
public class LotesController(IMedicamentoService medicamentos, IInventarioService inventario, IAvisadorDeInventario avisador) : Controller
{
    /// <summary>De regreso al detalle del medicamento, donde se ven sus lotes y el historial.</summary>
    private RedirectToActionResult VolverAlMedicamento(int medicamentoId) =>
        RedirectToAction("Detalle", "Medicamentos", new { id = medicamentoId });

    [HttpGet]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> Crear(int medicamentoId, CancellationToken cancellationToken)
    {
        var medicamento = await medicamentos.ObtenerAsync(medicamentoId, 1, false, cancellationToken);
        if (medicamento is null)
        {
            return NotFound();
        }

        if (!medicamento.Activo)
        {
            TempData["Error"] = $"{medicamento.Nombre} está dado de baja. Reactívalo para poder registrarle lotes.";
            return VolverAlMedicamento(medicamentoId);
        }

        return View(new LoteFormViewModel { MedicamentoId = medicamento.Id, MedicamentoNombre = medicamento.Nombre });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> Crear(LoteFormViewModel modelo)
    {
        // El nombre se muestra tal como está en el servidor, no como llegó del navegador.
        var medicamento = await medicamentos.ObtenerAsync(modelo.MedicamentoId, 1, false);
        if (medicamento is null)
        {
            return NotFound();
        }

        modelo.MedicamentoNombre = medicamento.Nombre;

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var resultado = await inventario.RegistrarLoteAsync(
            new DatosDeLote(modelo.MedicamentoId, modelo.NumeroLote, modelo.FechaCaducidad, modelo.Unidades!.Value),
            User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        // Un lote nuevo cambia el stock y puede caducar pronto: el aviso sale ahora, no en la siguiente revisión del reloj (T-50).
        await avisador.RevisarAhoraAsync();

        TempData["Mensaje"] = "Lote registrado con su entrada inicial.";
        return VolverAlMedicamento(modelo.MedicamentoId);
    }

    /// <summary>Formulario de movimiento sobre un lote. Con <paramref name="operacion"/> llega ya elegida (por ejemplo, desde el botón «Surtir»).</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> Movimiento(int id, OperacionDeInventario? operacion, CancellationToken cancellationToken)
    {
        var lote = await inventario.ObtenerLoteAsync(id, cancellationToken);
        if (lote is null)
        {
            return NotFound();
        }

        if (!lote.MedicamentoActivo)
        {
            TempData["Error"] = $"{lote.MedicamentoNombre} está dado de baja. Reactívalo para poder registrar movimientos.";
            return VolverAlMedicamento(lote.MedicamentoId);
        }

        // Una operación que no existe en la lista (un número cualquiera en la dirección) simplemente no se preselecciona.
        var preseleccion = operacion is { } valor && Enum.IsDefined(valor) ? valor : (OperacionDeInventario?)null;

        return View(new MovimientoFormViewModel { LoteId = lote.Id, Lote = lote, Operacion = preseleccion });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = Roles.Farmacia)]
    public async Task<IActionResult> Movimiento(MovimientoFormViewModel modelo)
    {
        // El lote que se dibuja arriba del formulario se vuelve a leer del servidor.
        modelo.Lote = await inventario.ObtenerLoteAsync(modelo.LoteId);
        if (modelo.Lote is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var operacion = modelo.Operacion!.Value;
        var resultado = await inventario.RegistrarMovimientoAsync(
            modelo.LoteId, operacion, modelo.Unidades!.Value, modelo.Observacion, User.ObtenerIdUsuario());

        if (!resultado.Exito)
        {
            ModelState.AddModelError(string.Empty, resultado.Error!);
            return View(modelo);
        }

        // Una salida puede dejar el stock en el mínimo (o en cero): el aviso sale ahora, no en la siguiente revisión del reloj (T-50).
        await avisador.RevisarAhoraAsync();

        TempData["Mensaje"] = operacion switch
        {
            OperacionDeInventario.Entrada => "Entrada registrada.",
            OperacionDeInventario.Salida => "Salida registrada.",
            _ => "Ajuste registrado.",
        };

        return VolverAlMedicamento(modelo.Lote.MedicamentoId);
    }
}
