using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Services.Inventario;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MediCore.Web.ViewModels.Inventario;

/// <summary>Formulario para registrar una entrada, una salida o un ajuste sobre un lote.</summary>
public class MovimientoFormViewModel
{
    public int LoteId { get; set; }

    /// <summary>El lote que se muestra arriba del formulario. Lo lee el servidor; nunca viene del navegador.</summary>
    [BindNever]
    public DetalleDeLote? Lote { get; set; }

    /// <summary>Acepta nulo a propósito: así [Required] puede detectar que no se eligió ninguna operación.</summary>
    [Required(ErrorMessage = "Elige la operación.")]
    [Display(Name = "Operación")]
    public OperacionDeInventario? Operacion { get; set; }

    [Required(ErrorMessage = "Ingresa cuántas unidades.")]
    [Range(1, MedicamentoConfiguration.UnidadesMaximas, ErrorMessage = "Las unidades deben ser un número entero entre 1 y 1,000,000.")]
    [Display(Name = "Unidades")]
    public int? Unidades { get; set; }

    [StringLength(MovimientoInventarioConfiguration.LongitudMaximaObservacion, ErrorMessage = "La observación es demasiado larga.")]
    [Display(Name = "Observación o motivo")]
    public string? Observacion { get; set; }

    /// <summary>Las operaciones para el &lt;select&gt;: el valor es el nombre ("AjusteAumenta"), el texto es el que se lee.</summary>
    public IEnumerable<SelectListItem> OpcionesDeOperacion() =>
        TextosDeInventario.Operaciones.Select(o => new SelectListItem(TextosDeInventario.Nombre(o), o.ToString()));
}
