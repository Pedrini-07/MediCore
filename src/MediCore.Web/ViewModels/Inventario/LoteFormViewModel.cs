using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;

namespace MediCore.Web.ViewModels.Inventario;

/// <summary>Formulario para dar de alta un lote. El nombre del medicamento solo se muestra: el servidor lo vuelve a leer, no confía en el formulario.</summary>
public class LoteFormViewModel
{
    public int MedicamentoId { get; set; }

    public string MedicamentoNombre { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa el número de lote.")]
    [StringLength(LoteConfiguration.LongitudMaximaNumero, ErrorMessage = "El número de lote es demasiado largo.")]
    [Display(Name = "Número de lote")]
    public string NumeroLote { get; set; } = string.Empty;

    /// <summary>Acepta nulo a propósito: así [Required] puede detectar el campo vacío.</summary>
    [Required(ErrorMessage = "Ingresa la fecha de caducidad.")]
    [Display(Name = "Fecha de caducidad")]
    public DateOnly? FechaCaducidad { get; set; }

    [Required(ErrorMessage = "Ingresa las unidades que llegaron.")]
    [Range(1, MedicamentoConfiguration.UnidadesMaximas, ErrorMessage = "Las unidades deben ser un número entero entre 1 y 1,000,000.")]
    [Display(Name = "Unidades que llegaron")]
    public int? Unidades { get; set; }
}
