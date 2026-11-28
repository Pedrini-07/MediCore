using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;

namespace MediCore.Web.ViewModels.Inventario;

/// <summary>Sirve para crear (Id = 0) y para editar un medicamento: su nombre (con la presentación) y su stock mínimo.</summary>
public class MedicamentoFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Ingresa el nombre del medicamento.")]
    [StringLength(MedicamentoConfiguration.LongitudMaximaNombre, ErrorMessage = "El nombre es demasiado largo.")]
    [Display(Name = "Nombre y presentación")]
    public string Nombre { get; set; } = string.Empty;

    /// <summary>Acepta nulo a propósito: así [Required] detecta el campo vacío (un int sin "?" siempre valdría 0 y pasaría sin avisar).</summary>
    [Required(ErrorMessage = "Ingresa el stock mínimo (puede ser 0).")]
    [Range(0, MedicamentoConfiguration.UnidadesMaximas, ErrorMessage = "El stock mínimo debe ser un número entero entre 0 y 1,000,000.")]
    [Display(Name = "Stock mínimo (unidades)")]
    public int? StockMinimo { get; set; }
}
